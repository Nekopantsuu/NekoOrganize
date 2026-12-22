// 완료 표지 아이콘(시험 중)의 훑기: 작가 폴더 하나에서 표지 판정에 쓸 사실을 모음 (읽기만 함)
using IoPath = System.IO.Path;
using static NekoOrganize.Core.Library.FolderPaths;

namespace NekoOrganize.Core.Library;

/// <summary>작가 폴더에서 완료 작품과 앱의 표지가 달린 폴더를 찾아 사실을 모음</summary>
internal static class CoverScanner
{
    /// <summary>작가 폴더 안의 기록 폴더 이름 (걷은 기록과 걷은 파일이 있음 — 점 폴더라 훑지 않음)</summary>
    internal const string RecordFolder = ".nekoorg";   // loc:none

    private const FileAttributes Protected = FileAttributes.Hidden | FileAttributes.System;

    /// <summary>작가 폴더 하나를 훑음</summary>
    /// <param name="artist">작가 폴더와 그 판 폴더들</param>
    /// <param name="walkMarkers">true면 작가 폴더 전체에서 앱의 표지가 달린 폴더도 찾음 (false면 완료 작품만)</param>
    /// <param name="problems">못 읽은 폴더·기록을 여기에 더함</param>
    /// <param name="artists">찾은 작가 폴더 전부 (겹친 모음 폴더 때문에 이 작가 안에 다른 작가가 들어 있으면 그쪽 줄로만 보이게)</param>
    /// <returns>모은 사실 (폴더마다 하나, 경로 순)</returns>
    internal static CoverFacts Scan(ArtistFolder artist, bool walkMarkers, ICollection<ScanProblem> problems, CancellationToken ct, IReadOnlySet<string>? artists = null)
    {
        // 결과가 어느 판 폴더에 있든 완료의 작품을 원본으로 가리킬 수 있어 판 폴더도 훑음
        var results = new List<string>();
        var classBooks = BookScanner.Scan(artist.ClassFolders, NameTags.None, problems, null, ct, results);
        IReadOnlyList<Book> done = Directory.Exists(artist.DonePath)
            ? BookScanner.Scan([new LibraryFolder(BookClass.UncensoredTranslated, artist.DonePath)], NameTags.None, problems, null, ct, results)
            : [];
        results.AddRange(classBooks.Concat(done).Select(b => b.Path).Where(p => NekoResults.HasOwners(p) == true));   // _neko를 뗀 결과
        var (sources, holdAll) = SourcesOf(results, problems, ct);

        var folders = new Dictionary<string, CoverFolder>(StringComparer.OrdinalIgnoreCase);
        foreach (var book in done)
        {
            ct.ThrowIfCancellationRequested();
            CoverDisk disk;
            try { disk = FolderIcon.Inspect(book.Path); }
            catch (Exception ex) when (IsReadFailure(ex)) { disk = new CoverDisk(true, false, null, false, true, false, null, FileAttributes.Directory, []); }   // 못 본 폴더는 못 읽음 줄로 보임
            folders[book.Path] = FactsOf(book.Path, book.Pages, disk);
        }
        if (walkMarkers) Walk(artist.Path, artists, problems, ct, folders.ContainsKey, (path, pages, disk) => folders[path] = FactsOf(path, pages, disk));

        var (removed, readable) = RemovedOf(IoPath.Combine(artist.Path, RecordFolder), problems);
        return new CoverFacts(artist.Path, [.. folders.Values.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)], removed, readable);

        CoverFolder FactsOf(string path, IReadOnlyList<BookPage> pages, CoverDisk disk)
        {
            bool isRoot = string.Equals(path, artist.DonePath, StringComparison.OrdinalIgnoreCase);
            bool tied = holdAll || sources.Contains(path) || NekoResults.HasOwners(path) == null || InResult(path) || NekoResults.NewResultInside(path, []);
            return new CoverFolder(path, pages, InDone: isRoot || IsUnder(path, artist.DonePath), isRoot,
                IsLeaf: !done.Any(b => IsUnder(b.Path, path)), disk.Folder.HasFlag(FileAttributes.Hidden), BookScanner.HasOtherContent(path), tied, disk);
        }

        // 결과 폴더(…_neko) 자신이거나 그 안인지 — NekoManga가 아직 쓰는 자리
        bool InResult(string path) => IoPath.GetRelativePath(artist.Path, path).Split(IoPath.DirectorySeparatorChar).Any(NekoResults.IsResultFolder);
    }

    /// <summary>결과들이 원본으로 가리키는 폴더를 모음</summary>
    /// <returns>원본 폴더들과, 원본을 다 알 수 없는 결과가 있는지 (있으면 이 작가의 폴더는 아무것도 안 건드림)</returns>
    private static (HashSet<string> Sources, bool HoldAll) SourcesOf(IEnumerable<string> results, ICollection<ScanProblem> problems, CancellationToken ct)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool holdAll = false;
        foreach (var result in results)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                sources.UnionWith(NekoResults.SourceFolders(result, out bool complete));
                if (complete) continue;
                holdAll = true;
                problems.Add(new ScanProblem(result, Loc.T("번역 결과의 기록을 다 읽지 못해 어느 작품의 것인지 모른다냥 — 이 작가의 작품은 그대로 둔다냥")));
            }
            catch (Exception ex) when (IsReadFailure(ex))
            {
                holdAll = true;
                problems.Add(new ScanProblem(result, Loc.F($"번역 결과 폴더를 읽지 못했다냥 — {ex.Message}")));
            }
        }
        return (sources, holdAll);
    }

    /// <summary>작가 폴더의 모든 하위 폴더에서 앱의 표지가 달린 폴더를 찾음 (완료 밖으로 옮겨진 것·쪽이 없어진 것도)</summary>
    /// <param name="others">안 들어갈 다른 작가 폴더들</param>
    /// <param name="known">이미 본 폴더인지 (다시 안 봄)</param>
    /// <param name="found">찾은 폴더의 경로·쪽·표지 파일</param>
    private static void Walk(string artist, IReadOnlySet<string>? others, ICollection<ScanProblem> problems, CancellationToken ct, Func<string, bool> known,
        Action<string, IReadOnlyList<BookPage>, CoverDisk> found)
    {
        var pending = new Stack<string>([artist]);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            List<DirectoryInfo> children;
            try
            {
                // 이름과 링크로 먼저 거름 (숨김+시스템인 휴지통·정션의 desktop.ini를 열지 않게)
                children = [.. new DirectoryInfo(dir).EnumerateDirectories()
                    .Where(d => !BookScanner.IsSkippedFolder(d.Name) && d.LinkTarget == null && others?.Contains(d.FullName) != true)];
            }
            catch (Exception ex) when (IsReadFailure(ex))
            {
                // 앞의 훑기가 이미 알린 폴더는 또 안 알림
                if (!problems.Any(p => string.Equals(p.Path, dir, StringComparison.OrdinalIgnoreCase)))
                    problems.Add(new ScanProblem(dir, Loc.F($"폴더를 읽지 못했다냥 — {ex.Message}")));
                continue;
            }
            foreach (var child in children)
            {
                if ((child.Attributes & Protected) != Protected) pending.Push(child.FullName);   // 숨김+시스템 폴더는 그 폴더만 보고 안 들어감
                if (!known(child.FullName)) Look(child.FullName);
            }
        }

        void Look(string folder)
        {
            if (!File.Exists(IoPath.Combine(folder, DesktopIni.FileName))) return;   // 표식이 있을 수 없음
            try
            {
                var disk = FolderIcon.Inspect(folder);
                if (disk.Marker != null) found(folder, BookScanner.ListPages(folder), disk);
                else if (!disk.IniReadable) problems.Add(new ScanProblem(folder, Loc.T("표지 파일을 읽지 못했다냥 — 다시 찾아 줘냥")));
            }
            catch (Exception ex) when (IsReadFailure(ex)) { problems.Add(new ScanProblem(folder, Loc.F($"폴더를 읽지 못했다냥 — {ex.Message}"))); }
        }
    }

    /// <summary>전에 걷은 기록을 읽음</summary>
    /// <returns>읽힌 기록들과 다 읽었는지 (못 읽으면 걷은 작품을 모르므로 부르는 쪽이 새 줄의 체크를 풂)</returns>
    private static (IReadOnlyList<CoverRemoval> Removed, bool Readable) RemovedOf(string records, ICollection<ScanProblem> problems)
    {
        var file = IoPath.Combine(records, CoverRecords.FileName);
        try
        {
            var removed = CoverRecords.Read(records, out bool broken);
            if (broken) problems.Add(new ScanProblem(file, Loc.T("표지 기록 파일이 깨져서 다 읽지 못했다냥")));
            return (removed, !broken);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            problems.Add(new ScanProblem(file, Loc.F($"표지 기록을 읽지 못했다냥 — {ex.Message}")));
            return ([], false);
        }
    }

    private static bool IsReadFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
