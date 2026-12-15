namespace NekoOrganize.Core.Library;

/// <summary>라이브러리 폴더에서 작품(그림 파일이 바로 든 폴더)을 찾고 분류를 매김</summary>
/// <remarks>
/// 보관 폴더(_nekoorg)·휴지통과 점으로 시작하는 폴더(사이드카)는 안 들어감 (치운 작품·지운 사본·마스크 그림이 작품이 되면 안 됨).
/// 라이브러리 폴더가 겹치면 더 깊은 폴더가 그 아래를 맡음 (한 작품이 두 번 잡히지 않게).
/// 같은 폴더가 다른 이름의 경로로 또 잡히면 하나만 남김 (FolderIdentity).
/// </remarks>
public static class BookScanner
{
    /// <summary>보관 폴더의 이름 (라이브러리 폴더 바로 아래에 생김)</summary>
    public const string HoldFolderName = "_nekoorg";
    /// <summary>치운 것·지운 것이 든 폴더 (보관 폴더, Windows와 NAS의 휴지통·스냅숏). 훑지 않고, 라이브러리로 넣어도 안 받음</summary>
    /// <remarks>NAS의 휴지통은 공유 폴더에서 보통 폴더로 보임 → 이름으로 가림. 여기 든 사본이 "남길 작품"이 되면 살아 있는 사본이 치워짐</remarks>
    private static readonly HashSet<string> TrashFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        HoldFolderName, "$RECYCLE.BIN", "RECYCLER", "System Volume Information", "#recycle", "@Recycle", "#snapshot", "@Recently-Snapshot", "lost+found",
    };
    /// <summary>프로그램이 만든 찌꺼기 폴더 (맥 압축의 자원 포크, Synology의 미리보기). 작품이 아니고, 작품 폴더와 같이 옮겨도 됨</summary>
    private static readonly HashSet<string> LitterFolders = new(StringComparer.OrdinalIgnoreCase) { "__MACOSX", "@eaDir" };
    /// <summary>Windows가 폴더마다 만드는 찌꺼기 파일 (작품 폴더와 같이 옮겨도 됨)</summary>
    private static readonly HashSet<string> LitterFiles = new(StringComparer.OrdinalIgnoreCase) { "Thumbs.db", "ehthumbs.db", "desktop.ini" };
    /// <summary>Windows가 지키는 폴더의 속성 (휴지통·System Volume Information)</summary>
    private const FileAttributes Protected = FileAttributes.Hidden | FileAttributes.System;

    /// <summary>라이브러리 폴더들을 훑어 작품을 모음</summary>
    /// <param name="folders">라이브러리 폴더와 분류</param>
    /// <param name="tags">이름 낱말 규칙</param>
    /// <param name="problems">없는 폴더·못 읽은 폴더를 여기에 더함 (훑기는 계속 감)</param>
    /// <param name="found">작품을 찾을 때마다 지금까지 찾은 수를 알림</param>
    /// <param name="resultFolders">주면 NekoManga 결과 폴더(…_neko)를 작품으로 잡지 않고 그 경로를 여기에 더함 (안 들어감). null이면 결과 폴더도 보통 폴더</param>
    /// <returns>작품 목록 (경로 순)</returns>
    public static IReadOnlyList<Book> Scan(IReadOnlyList<LibraryFolder> folders, NameTags tags, ICollection<ScanProblem> problems,
        Action<int>? found = null, CancellationToken ct = default, ICollection<string>? resultFolders = null)
    {
        // 같은 폴더가 두 번 오면 첫 줄만 (전체 경로로 견줌)
        var roots = new List<LibraryFolder>();
        foreach (var folder in folders)
        {
            if (TidyRoot(folder.Path, problems) is not { } full) continue;   // 잘못된 경로·보관 폴더·휴지통 (문제는 이미 더함)
            if (!roots.Any(r => string.Equals(r.Path, full, StringComparison.OrdinalIgnoreCase))) roots.Add(folder with { Path = full });
        }
        var rootPaths = new HashSet<string>(roots.Select(r => r.Path), StringComparer.OrdinalIgnoreCase);

        var books = new List<Book>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root.Path)) { problems.Add(new ScanProblem(root.Path, Loc.T("폴더가 없다냥"))); continue; }
            var pending = new Stack<(string Dir, string[] Segments)>();
            pending.Push((root.Path, []));
            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var (dir, segments) = pending.Pop();
                List<BookPage> pages;
                List<string> children;
                try
                {
                    pages = PagesOf(new DirectoryInfo(dir));
                    children = [.. new DirectoryInfo(dir).EnumerateDirectories().Where(d => Enters(d) && !rootPaths.Contains(d.FullName)).Select(d => d.Name)];
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // 폴더 하나를 못 읽어도 나머지는 계속 훑음
                    problems.Add(new ScanProblem(dir, Loc.F($"폴더를 읽지 못했다냥 — {ex.Message}")));
                    continue;
                }
                if (pages.Count > 0)
                {
                    var c = tags.Classify(root.Class, segments);
                    books.Add(new Book(dir, root.Path, c.Class, c.UncensoredTag, c.TranslatedTag, pages));
                    found?.Invoke(books.Count);
                }
                foreach (var name in children)
                {
                    // 결과 폴더를 따로 받으면 작품으로 잡지도 들어가지도 않음
                    if (resultFolders != null && NekoResults.IsResultFolder(name)) { resultFolders.Add(Path.Combine(dir, name)); continue; }
                    pending.Push((Path.Combine(dir, name), [.. segments, name]));
                }
            }
        }
        books.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));

        return DropTwins(books, problems, ct, FolderIdentity.Of);
    }

    /// <summary>같은 폴더가 다른 이름의 경로(정션·네트워크 드라이브와 UNC)로 또 잡힌 작품을 걸러 냄 (경로 순으로 앞선 것만 남김)</summary>
    /// <param name="books">작품 목록 (경로 순)</param>
    /// <param name="identityOf">폴더의 정체를 얻는 함수 (시험은 네트워크 경로의 정체를 지어 넣음)</param>
    /// <remarks>둘 다 두면 그림이 100% 같아 하나가 "중복"이 되고, 치우면 하나뿐인 사본이 옮겨짐. 걸러 낸 것은 라이브러리 폴더마다 한 줄로 알림</remarks>
    internal static List<Book> DropTwins(IReadOnlyList<Book> books, ICollection<ScanProblem> problems, CancellationToken ct, Func<string, FolderIdentity.Id?> identityOf)
    {
        var byPath = new Dictionary<string, Book>(StringComparer.OrdinalIgnoreCase);
        var byNumber = new Dictionary<(uint, ulong), List<(FolderIdentity.Id Id, Book Book)>>();
        var dropped = new SortedDictionary<(string Root, string Other), int>();
        var unique = new List<Book>(books.Count);
        foreach (var book in books)
        {
            ct.ThrowIfCancellationRequested();
            var id = identityOf(book.Path);
            if (id != null && Twin(id, book) is { } twin)
            {
                dropped[(book.Root, twin.Root)] = dropped.GetValueOrDefault((book.Root, twin.Root)) + 1;
                continue;
            }
            unique.Add(book);
            if (id == null) continue;
            if (id.FinalPath != null) byPath[id.FinalPath] = book;
            if (id.Index != 0)
            {
                if (!byNumber.TryGetValue((id.Volume, id.Index), out var list)) byNumber[(id.Volume, id.Index)] = list = [];
                list.Add((id, book));
            }
        }
        foreach (var ((root, other), count) in dropped)
            problems.Add(new ScanProblem(root, Loc.F($"이 폴더의 작품 {count}편은 다른 라이브러리 폴더({other})의 것과 같은 폴더라 한 번만 봤다냥")));
        return unique;

        // 앞서 본 작품 가운데 같은 폴더인 것
        Book? Twin(FolderIdentity.Id id, Book book)
        {
            if (id.FinalPath != null && byPath.TryGetValue(id.FinalPath, out var samePath)) return samePath;
            if (id.Index == 0 || !byNumber.TryGetValue((id.Volume, id.Index), out var list)) return null;
            // 번호만 같은 것은 쪽 목록까지 같아야 믿음 (서버가 다른데 번호가 우연히 같을 수 있음)
            foreach (var (otherId, other) in list)
                if (FolderIdentity.Same(id, otherId) && other.Pages.SequenceEqual(book.Pages)) return other;
            return null;
        }
    }

    /// <summary>폴더 바로 아래의 쪽 파일 목록 (자연 정렬)</summary>
    /// <returns>쪽 목록. 폴더가 없으면 빈 목록</returns>
    /// <remarks>옮기기 직전에 '찾았을 때 그대로인가'를 다시 볼 때도 씀</remarks>
    public static IReadOnlyList<BookPage> ListPages(string folder)
    {
        var dir = new DirectoryInfo(folder);
        return dir.Exists ? PagesOf(dir) : [];
    }

    /// <summary>훑지 않는 폴더 이름인지 (점으로 시작하는 폴더, 보관 폴더·휴지통, 프로그램이 만든 찌꺼기 폴더)</summary>
    public static bool IsSkippedFolder(string name) =>
        name.StartsWith('.')
        || TrashFolders.Contains(name)
        || LitterFolders.Contains(name);

    /// <summary>경로의 조각에 보관 폴더·휴지통의 이름이 든 경로인지 (그 안은 라이브러리로 쓸 수 없음)</summary>
    /// <param name="fullPath">전체 경로</param>
    internal static bool IsInsideTrash(string fullPath) => fullPath.Split(Path.DirectorySeparatorChar).Any(TrashFolders.Contains);

    /// <summary>라이브러리·모음 폴더로 받은 경로를 다듬고 받을 수 있는지 봄 (기존 방식과 작가 폴더 방식이 같이 씀)</summary>
    /// <param name="path">받은 경로</param>
    /// <param name="problems">못 받는 까닭을 여기에 더함</param>
    /// <returns>전체 경로 (끝 구분자 없이). 경로가 잘못됐거나 보관 폴더·휴지통(또는 그 안)이면 null</returns>
    internal static string? TidyRoot(string path, ICollection<ScanProblem> problems)
    {
        string full;
        try { full = LibraryFolder.Normalize(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            problems.Add(new ScanProblem(path, Loc.F($"경로를 읽지 못했다냥 — {ex.Message}")));
            return null;
        }
        // 보관 폴더·휴지통(또는 그 안)은 안 받음 (치운 사본이 남길 작품이 되면 안 됨)
        if (IsInsideTrash(full))
        {
            problems.Add(new ScanProblem(full, Loc.T("보관 폴더나 휴지통 안은 라이브러리로 쓸 수 없어 훑지 않았다냥")));
            return null;
        }
        return full;
    }

    /// <summary>작품 폴더에 쪽 파일과 사이드카·찌꺼기 말고 다른 것이 들어 있는지 (있으면 폴더째 옮기지 않고 쪽 파일만 옮김)</summary>
    /// <returns>다른 작품·딸린 파일(영상·글·압축)·보관 폴더가 하나라도 있으면 true. 못 읽거나 들여다보지 않는 폴더가 있어도 true (모르면 폴더째 옮기지 않음)</returns>
    /// <remarks>
    /// 그림이 중복이라고 딸린 파일까지 남길 작품에 있다는 증거는 없음 → 그런 폴더는 쪽만 옮기고 나머지는 제자리에 둠.
    /// 같이 옮겨도 되는 것: 점으로 시작하는 폴더·파일(사이드카), 찌꺼기 폴더·파일, 빈 폴더, 이어 붙인 폴더(이름표일 뿐)
    /// </remarks>
    public static bool HasOtherContent(string folder)
    {
        try
        {
            var top = new DirectoryInfo(folder);
            // 바로 아래의 파일: 쪽 파일은 이 작품의 것
            if (top.EnumerateFiles().Any(f => !ImgIo.IsPageFile(f.Name) && !IsLitterFile(f.Name))) return true;
            var pending = new Stack<DirectoryInfo>([top]);
            while (pending.Count > 0)
            {
                foreach (var dir in pending.Pop().EnumerateDirectories())
                {
                    if (dir.Name.StartsWith('.') || LitterFolders.Contains(dir.Name) || dir.LinkTarget != null) continue;   // 같이 옮겨도 되는 것
                    if (TrashFolders.Contains(dir.Name) || (dir.Attributes & Protected) == Protected) return true;         // 들여다보지 않는 폴더 → 모름
                    if (dir.EnumerateFiles().Any(f => !IsLitterFile(f.Name))) return true;
                    pending.Push(dir);
                }
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return true; }
    }

    /// <summary>작품 폴더와 같이 옮겨도 되는 찌꺼기 파일인지 (점으로 시작하는 파일, Windows의 미리보기·폴더 설정 파일)</summary>
    internal static bool IsLitterFile(string name) => name.StartsWith('.') || LitterFiles.Contains(name);

    /// <summary>들어가 볼 하위 폴더인지 (건너뛰는 이름·Windows가 지키는 폴더·이어 붙인 폴더가 아닌 것)</summary>
    internal static bool Enters(DirectoryInfo d) =>
        !IsSkippedFolder(d.Name)
        && (d.Attributes & Protected) != Protected       // 숨김+시스템만 뺌 (시스템 속성만 붙은 폴더는 아이콘을 바꾼 사용자 폴더)
        && d.LinkTarget == null;                         // 정션·심볼릭 링크는 안 따라감 (같은 작품이 두 경로로 잡힘)

    /// <summary>폴더 바로 아래의 쪽 파일을 자연 정렬로 모음</summary>
    private static List<BookPage> PagesOf(DirectoryInfo dir)
    {
        var pages = dir.EnumerateFiles().Where(f => ImgIo.IsPageFile(f.Name))
            .Select(f => new BookPage(f.Name, f.Length, f.LastWriteTimeUtc.Ticks)).ToList();
        pages.Sort((a, b) => NaturalSort.Compare(a.Name, b.Name));
        return pages;
    }
}
