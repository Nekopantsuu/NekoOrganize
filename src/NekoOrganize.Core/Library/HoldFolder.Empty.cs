namespace NekoOrganize.Core.Library;

/// <summary>보관 폴더들에 든 양</summary>
/// <param name="Folders">있는 보관 폴더 수</param>
/// <param name="Files">그 안의 파일 수</param>
/// <param name="Bytes">그 파일들의 크기 합</param>
public sealed record HoldUsage(int Folders, int Files, long Bytes);

// 보관 폴더 비우기: 사용자가 시켰을 때만 라이브러리 폴더의 _nekoorg를 영구 삭제함 (이 앱에서 지우는 일은 여기뿐)
public static partial class HoldFolder
{
    /// <summary>라이브러리 폴더들의 보관 폴더에 든 양을 셈</summary>
    /// <param name="libraryFolders">라이브러리 폴더들</param>
    /// <returns>보관 폴더 수·파일 수·크기 (정션인 보관 폴더와 그 안의 링크는 안 셈, 못 읽는 곳은 건너뜀)</returns>
    public static HoldUsage Usage(IEnumerable<string> libraryFolders)
    {
        int folders = 0, files = 0;
        long bytes = 0;
        foreach (var root in HoldRoots(libraryFolders))
        {
            folders++;
            try
            {
                foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", Walk))
                {
                    files++;
                    bytes += file.Length;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return new HoldUsage(folders, files, bytes);
    }

    /// <summary>라이브러리 폴더들의 보관 폴더를 통째로 영구 삭제함 (되살릴 수 없음 — 사용자가 확인한 뒤에만 부름)</summary>
    /// <param name="libraryFolders">라이브러리 폴더들 (그 바로 아래의 _nekoorg만 지움)</param>
    /// <returns>지운 파일 수와, 못 지운 것의 경로와 까닭 (못 지운 것이 있어도 나머지는 계속 지움)</returns>
    /// <remarks>안의 정션·링크는 끊기만 하고 따라가지 않음. 보관 폴더 자신이 정션이면 건드리지 않고 못 지운 것으로 알림</remarks>
    public static (int Deleted, IReadOnlyList<string> Failed) Empty(IEnumerable<string> libraryFolders, CancellationToken ct)
    {
        int deleted = 0;
        var failed = new List<string>();
        foreach (var library in libraryFolders)
        {
            var root = RootOf(library);
            try
            {
                if (!Directory.Exists(root)) continue;
                // 보관 폴더가 다른 곳을 가리키는 링크면 무엇이 지워질지 모름
                if (new DirectoryInfo(root).LinkTarget != null || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
                {
                    failed.Add(Loc.F($"{root} — 다른 폴더를 가리키는 링크라 지우지 않았다냥"));
                    continue;
                }
                deleted += DeleteTree(root, failed, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                failed.Add($"{root} — {ex.Message}");   // loc:none
            }
        }
        return (deleted, failed);
    }

    /// <summary>이번 정리가 쓴 보관 폴더(실행마다의 폴더)들을 영구 삭제함 — "치운 작품을 바로 지우기"가 켜져 있을 때 정리 뒤에 부름</summary>
    /// <param name="runDirs">ApplyResult.RunDirs (보관 폴더 바로 아래의 실행 폴더들)</param>
    /// <returns>지운 파일 수와 못 지운 것. 보관 폴더 바로 아래의 진짜 폴더가 아니면 지우지 않고 못 지운 것으로 알림</returns>
    /// <remarks>지운 뒤 보관 폴더가 비었으면 그것도 치움 (다른 실행의 보관분이 있으면 둠)</remarks>
    public static (int Deleted, IReadOnlyList<string> Failed) DeleteRuns(IEnumerable<string> runDirs, CancellationToken ct)
    {
        int deleted = 0;
        var failed = new List<string>();
        foreach (var dir in runDirs)
        {
            try
            {
                var hold = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)));
                // 보관 폴더(_nekoorg) 바로 아래의 진짜 폴더만 지움
                bool isRun = hold != null && string.Equals(Path.GetFileName(hold), BookScanner.HoldFolderName, StringComparison.OrdinalIgnoreCase)
                             && Directory.Exists(dir)
                             && !File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint) && !File.GetAttributes(hold).HasFlag(FileAttributes.ReparsePoint);
                if (!isRun)
                {
                    failed.Add(Loc.F($"{dir} — 보관 폴더의 실행 폴더가 아니라 지우지 않았다냥"));
                    continue;
                }
                deleted += DeleteTree(dir, failed, ct);
                if (!Directory.EnumerateFileSystemEntries(hold!).Any()) Directory.Delete(hold!, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                failed.Add($"{dir} — {ex.Message}");   // loc:none
            }
        }
        return (deleted, failed);
    }

    /// <summary>링크를 따라가지 않고 안쪽을 다 훑는 설정</summary>
    private static readonly EnumerationOptions Walk = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>있는 보관 폴더들 (정션인 것은 뺌)</summary>
    private static IEnumerable<string> HoldRoots(IEnumerable<string> libraryFolders)
    {
        foreach (var library in libraryFolders)
        {
            var root = RootOf(library);
            bool real;
            try { real = Directory.Exists(root) && !File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { real = false; }
            if (real) yield return root;
        }
    }

    /// <summary>폴더 하나를 안쪽부터 지움</summary>
    /// <returns>지운 파일 수 (못 지운 것은 failed에 더하고 그 위 폴더는 남김)</returns>
    private static int DeleteTree(string folder, List<string> failed, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int deleted = 0;
        foreach (var dir in Directory.EnumerateDirectories(folder))
        {
            // 링크는 끊기만 함 (가리키는 곳은 그대로)
            if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) Try(() => Directory.Delete(dir, false), dir);
            else deleted += DeleteTree(dir, failed, ct);
        }
        foreach (var file in Directory.EnumerateFiles(folder))
            if (Try(() =>
                {
                    // 읽기 전용 표시는 떼고 지움
                    var attributes = File.GetAttributes(file);
                    if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                    File.Delete(file);
                }, file)) deleted++;
        // 못 지운 것이 남았으면 폴더는 둠
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Try(() => Directory.Delete(folder, false), folder);
        return deleted;

        bool Try(Action delete, string path)
        {
            try { delete(); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                failed.Add($"{path} — {ex.Message}");   // loc:none
                return false;
            }
        }
    }
}
