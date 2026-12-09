using System.Text.Json;

namespace NekoOrganize.Core.Library;

/// <summary>보관 폴더로 옮긴 작품 한 건의 기록 (보관 폴더의 moved.json)</summary>
/// <param name="From">원래 자리</param>
/// <param name="To">옮긴 자리</param>
/// <param name="Keeper">근거가 된 남는 작품의 자리</param>
/// <param name="Pages">옮긴 쪽 수</param>
/// <param name="Mode">"Folder"(폴더째) | "Files"(쪽 파일만)</param>
/// <param name="MovedAt">옮긴 시각 (ISO 8601)</param>
public sealed record MoveRecord(string From, string To, string Keeper, int Pages, string Mode, string MovedAt);

/// <summary>치울 작품을 보관 폴더(라이브러리 폴더 안의 _nekoorg\실행 시각)로 옮김</summary>
/// <remarks>
/// 지우지 않고 옮김 (같은 드라이브라 이름 바꾸기로 끝나고, 원래의 상대 경로를 그대로 둬 되돌리기 쉬움).
/// 작품 폴더에 쪽 말고 다른 것(다른 작품·딸린 파일·남길 작품·다른 라이브러리 폴더)이 있으면 쪽 파일만 옮김 (그것들이 딸려 가면 안 됨)
/// </remarks>
public static class HoldFolder
{
    /// <summary>기록 파일의 이름</summary>
    public const string RecordFile = "moved.json";
    /// <summary>탐색기가 다루는 경로 길이의 한도 (이 이상이면 열지도 옮기지도 못함)</summary>
    public const int MaxExplorerPath = 260;
    /// <summary>기록의 Mode: 폴더째 옮김</summary>
    public const string ModeFolder = "Folder";
    /// <summary>기록의 Mode: 쪽 파일만 옮김</summary>
    public const string ModeFiles = "Files";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>라이브러리 폴더의 보관 폴더 (실행마다의 폴더가 이 안에 생김)</summary>
    public static string RootOf(string libraryFolder) => Path.Combine(libraryFolder, BookScanner.HoldFolderName);

    /// <summary>이번 실행의 보관 폴더 경로 (폴더를 만들지는 않음)</summary>
    /// <param name="root">라이브러리 폴더</param>
    /// <param name="now">실행 시각</param>
    /// <returns>&lt;root&gt;\_nekoorg\&lt;yyyyMMdd-HHmmss&gt;</returns>
    public static string RunDir(string root, DateTime now) =>
        Path.Combine(RootOf(root), now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>작품이 옮겨 갈 자리 (라이브러리 폴더 기준 상대 경로를 그대로 둠)</summary>
    public static string TargetFor(Book book, string runDir) => Path.Combine(runDir, book.RelativePath);

    /// <summary>작품의 쪽이 찾았을 때 그대로인지 (이름·크기·수정 시각)</summary>
    /// <returns>그대로면 true. 쪽이 늘거나 줄거나 다시 쓰였거나 폴더가 없으면 false</returns>
    public static bool Unchanged(Book book)
    {
        try { return BookScanner.ListPages(book.Path).SequenceEqual(book.Pages); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    /// <summary>작품을 보관 폴더로 옮김</summary>
    /// <param name="book">치울 작품</param>
    /// <param name="keeper">근거가 된 남는 작품 (기록에 적음)</param>
    /// <param name="runDir">이번 실행의 보관 폴더 (book의 라이브러리 폴더 안)</param>
    /// <param name="now">옮긴 시각</param>
    /// <param name="keepInPlace">옮겨지면 안 되는 폴더들 (다른 라이브러리 폴더). 작품 폴더 안에 있으면 쪽 파일만 옮김</param>
    /// <returns>옮긴 기록 (moved.json에는 아직 안 적음 → AppendRecord)</returns>
    /// <remarks>못 옮기면 던짐 (자리가 이미 있음·경로가 너무 길어짐·파일이 잠김). 쪽 파일을 옮기다 실패하면 옮긴 것을 제자리로 되돌린 뒤 던짐</remarks>
    public static MoveRecord Move(Book book, Book keeper, string runDir, DateTime now, IEnumerable<string>? keepInPlace = null) =>
        Move(book, keeper, runDir, now, keepInPlace, File.Move);

    /// <summary>방금 옮긴 것을 제자리로 되돌림 (옮기고 보니 남길 작품이 같이 사라졌을 때)</summary>
    /// <param name="record">Move가 돌려준 기록</param>
    /// <param name="book">옮긴 작품</param>
    /// <returns>다 되돌렸으면 true</returns>
    public static bool Undo(MoveRecord record, Book book)
    {
        try
        {
            if (record.Mode == ModeFolder)
            {
                Directory.Move(record.To, record.From);
                return true;
            }
            bool all = true;
            foreach (var page in book.Pages)
                try { File.Move(Path.Combine(record.To, page.Name), Path.Combine(record.From, page.Name)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; }
            if (all && !Directory.EnumerateFileSystemEntries(record.To).Any()) Directory.Delete(record.To);
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>작품을 보관 폴더로 옮김 (파일을 옮기는 일은 moveFile이 함 — 시험이 실패를 지어 넣음)</summary>
    internal static MoveRecord Move(Book book, Book keeper, string runDir, DateTime now, IEnumerable<string>? keepInPlace, Action<string, string> moveFile)
    {
        var target = TargetFor(book, runDir);
        // 그 자리에 파일이 이미 있으면 못 옮김. 폴더만 있으면 이번 실행이 안쪽 작품을 먼저 옮겨 생긴 자리 → 그 안에 쪽 파일을 넣음
        bool spotExists = Directory.Exists(target);
        if (File.Exists(target) || (spotExists && Directory.EnumerateFiles(target).Any()))
            throw new IOException(Loc.T("보관 폴더에 같은 자리가 이미 있다냥"));
        // 옮기면 쪽의 경로가 탐색기의 한도를 넘게 되는 작품은 안 옮김 (열지도 되돌리지도 못하게 됨). 원래부터 넘던 작품은 그대로 옮김
        int longest = 1 + book.Pages.Select(p => p.Name.Length).DefaultIfEmpty(0).Max();
        if (target.Length + longest >= MaxExplorerPath && book.Path.Length + longest < MaxExplorerPath)
            throw new IOException(Loc.F($"옮기면 경로가 {MaxExplorerPath}자를 넘어 탐색기로 못 연다냥 — 폴더 이름을 줄이고 다시 찾아 줘냥"));

        // 폴더째 옮기면 안 되는 경우: 옮길 자리가 이미 있음, 라이브러리 폴더 자신이 작품, 옮길 자리·남길 작품·다른 라이브러리 폴더가 작품 폴더 안에 있음,
        // 작품 폴더에 쪽 말고 다른 것(다른 작품·딸린 파일)이 있음
        bool filesOnly = spotExists
                         || string.Equals(book.Path, book.Root, StringComparison.OrdinalIgnoreCase)
                         || IsUnder(target, book.Path)
                         || (keepInPlace ?? []).Append(keeper.Path).Any(p => IsUnder(p, book.Path))
                         || BookScanner.HasOtherContent(book.Path);
        if (!filesOnly)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(book.Path, target);
            return new MoveRecord(book.Path, target, keeper.Path, book.Pages.Count, ModeFolder, now.ToString("o"));
        }

        Directory.CreateDirectory(target);
        var moved = new List<string>();
        try
        {
            foreach (var page in book.Pages)
            {
                moveFile(Path.Combine(book.Path, page.Name), Path.Combine(target, page.Name));
                moved.Add(page.Name);
            }
        }
        catch (Exception ex)
        {
            // 옮긴 쪽을 제자리로 되돌림. 못 돌아온 쪽이 있으면 작품이 두 곳에 갈려 남음 → 어디에 남았는지 알림
            int stranded = 0;
            for (int i = moved.Count - 1; i >= 0; i--)
                try { moveFile(Path.Combine(target, moved[i]), Path.Combine(book.Path, moved[i])); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException) { stranded++; }
            if (stranded > 0)
                throw new IOException(Loc.F($"옮기다 멈췄는데 {stranded}쪽을 되돌리지 못했다냥 — {target} 에 남아 있다냥 ({ex.Message})"), ex);
            try { if (!spotExists && !Directory.EnumerateFileSystemEntries(target).Any()) Directory.Delete(target); } catch { }
            throw;
        }
        return new MoveRecord(book.Path, target, keeper.Path, book.Pages.Count, ModeFiles, now.ToString("o"));
    }

    /// <summary>옮긴 기록 한 건을 이번 실행의 moved.json에 덧붙임 (임시 파일 뒤 교체)</summary>
    /// <remarks>있던 기록 파일이 깨졌으면 덮지 않고 .broken-&lt;시각&gt;으로 옮겨 둔 뒤 새로 시작함. 못 쓰면 던짐</remarks>
    public static void AppendRecord(string runDir, MoveRecord record)
    {
        var path = Path.Combine(runDir, RecordFile);
        var records = TryRead(path);
        if (records == null)
        {
            File.Move(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}"), overwrite: true);
            records = [];
        }
        records.Add(record);
        ImgIo.WriteAllTextAtomic(path, JsonSerializer.Serialize(records, JsonOpts));
    }

    /// <summary>이번 실행의 옮긴 기록을 읽음</summary>
    /// <returns>기록 목록. 파일이 없거나 못 읽으면 빈 목록</returns>
    public static IReadOnlyList<MoveRecord> ReadRecords(string runDir) =>
        TryRead(Path.Combine(runDir, RecordFile)) ?? [];

    /// <summary>기록 파일을 읽음</summary>
    /// <returns>기록 목록 (파일이 없으면 빈 목록). 있는데 못 읽으면 null</returns>
    private static List<MoveRecord>? TryRead(string path)
    {
        if (!File.Exists(path)) return [];
        try { return JsonSerializer.Deserialize<List<MoveRecord>>(File.ReadAllText(path), JsonOpts); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>path가 folder 안(아래)에 있는지</summary>
    private static bool IsUnder(string path, string folder)
    {
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(parent, StringComparison.OrdinalIgnoreCase);
    }
}
