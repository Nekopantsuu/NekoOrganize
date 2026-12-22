// 모음 폴더 → 작가 폴더: 모음 폴더 줄을 다듬고, 판 폴더(미번역·번역·무검열)가 든 폴더를 작가 폴더로 찾음
using IoPath = System.IO.Path;

namespace NekoOrganize.Core.Library;

/// <summary>작가 폴더 하나와 그 안의 판 폴더들</summary>
/// <param name="Path">작가 폴더의 전체 경로</param>
/// <param name="ClassFolders">작가 폴더 바로 아래의 판 폴더들 (이름 차례). 분류는 폴더 이름으로 정함 (ArtistNames.TryClassOf)</param>
public sealed record ArtistFolder(string Path, IReadOnlyList<LibraryFolder> ClassFolders)
{
    /// <summary>작가 폴더의 이름 (드라이브 뿌리면 경로 그대로)</summary>
    public string Name => IoPath.GetFileName(Path) is { Length: > 0 } name ? name : Path;

    /// <summary>가장 좋은 판을 모으는 폴더 (작가 폴더 바로 아래)</summary>
    public string DonePath => IoPath.Combine(Path, ArtistNames.DoneFolder);

    /// <summary>치운 판을 옮기는 폴더 (작가 폴더 바로 아래)</summary>
    public string DuplicatePath => IoPath.Combine(Path, ArtistNames.DuplicateFolder);

    /// <summary>무검열·검열 짝을 모으는 폴더 (작가 폴더 바로 아래)</summary>
    public string TrainingPath => IoPath.Combine(Path, ArtistNames.TrainingFolder);

    /// <summary>이 앱이 만드는 폴더들 (완료·중복·학습 — [보관 폴더] 단추가 엶)</summary>
    public IReadOnlyList<string> SpecialPaths => [DonePath, DuplicatePath, TrainingPath];
}

/// <summary>모음 폴더에 놓인 작품이 들어갈 만한 작가 폴더 (이름 맨 앞의 [작가]로 짐작)</summary>
/// <param name="Name">이름 맨 앞의 [작가] (괄호 안의 글)</param>
/// <param name="Folder">그 [작가]의 작품이 든(또는 그 이름의) 작가 폴더 — 맞는 작가 폴더가 꼭 하나일 때만 짐작함</param>
public sealed record ArtistGuess(string Name, string Folder);

/// <summary>작가 폴더 방식(시험 중)의 규칙 — 모음 폴더 줄 읽기, 모음 폴더 아래의 작가 폴더·판 폴더 찾기</summary>
public static class ArtistLibrary
{
    /// <summary>설정의 모음 폴더 글을 폴더 목록으로 읽음</summary>
    /// <param name="text">한 줄에 폴더 하나 (/ 와 \ 둘 다 됨)</param>
    /// <returns>모음 폴더 목록 (적힌 차례). 줄마다 경로를 다듬고(LibraryFolder.Normalize) 빈 줄은 버리며, 같은 폴더(대소문자 무시)는 첫 줄만 남김</returns>
    public static IReadOnlyList<string> ParseRoots(string? text)
    {
        var roots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? "").Split('\n'))
        {
            var path = LibraryFolder.Normalize(line);
            if (path.Length == 0 || !seen.Add(path)) continue;   // 빈 줄이거나 앞서 적은 폴더
            roots.Add(path);
        }
        return roots;
    }

    /// <summary>모음 폴더 목록을 설정의 글로 (한 줄에 하나 — ParseRoots의 짝)</summary>
    public static string FormatRoots(IEnumerable<string> roots) => string.Join("\n", roots);

    /// <summary>모음 폴더들에서 작가 폴더와 그 판 폴더를 찾음 (아무것도 옮기지 않음. 판 폴더 안은 짐작할 때 [작가] 이름의 폴더가 놓였으면 바로 아래 이름만 읽음)</summary>
    /// <param name="roots">모음 폴더 목록 (ParseRoots의 결과)</param>
    /// <param name="names">판 폴더 이름 규칙</param>
    /// <param name="problems">없는 폴더·못 읽은 폴더·건너뛴 폴더·모르는 폴더를 여기에 차례대로 더함 (찾기는 계속 감)</param>
    /// <param name="guess">true면 건너뛴 폴더에 들어갈 작가 폴더의 짐작을 붙임 (찾기만 — 판 폴더 바로 아래 이름을 더 읽음)</param>
    /// <returns>작가 폴더 목록 (이름 차례, 같으면 경로 차례). 모음 폴더 자신에 판 폴더가 있으면 그 폴더 하나가 작가 폴더, 아니면 바로 아래 폴더 가운데 판 폴더가 하나라도 있는 것</returns>
    /// <remarks>작가 폴더 바로 아래의 판 폴더·특수 폴더(완료·중복·학습)·훑지 않는 폴더·찌꺼기 파일이 아닌 것은 안 건드리고 알림</remarks>
    public static IReadOnlyList<ArtistFolder> Find(IReadOnlyList<string> roots, ArtistNames names, ICollection<ScanProblem> problems, bool guess = false)
    {
        var found = new List<ArtistFolder>();
        var mine = new List<ScanProblem>();   // 이번 찾기의 문제 (차례대로 모으고 짐작을 붙인 뒤 problems에 더함)
        var loose = new List<int>();          // 그 가운데 판 폴더 없는 폴더의 자리
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // 겹친 모음 폴더가 같은 폴더를 두 번 보지 않게
        var seenIds = new List<FolderIdentity.Id>();   // 정션·다른 경로로 같은 폴더가 다시 와도 한 번만
        bool Seen(string path)
        {
            if (!seen.Add(path)) return true;
            if (FolderIdentity.Of(path) is not { } id) return false;   // 정체를 모르면 경로로만 가름
            if (seenIds.Any(s => FolderIdentity.Same(s, id))) return true;
            seenIds.Add(id);
            return false;
        }
        foreach (var root in roots)
        {
            // 경로를 다듬고 보관 폴더·휴지통(또는 그 안)은 안 받음 (치운 작품이 작가 폴더가 되면 안 됨)
            if (BookScanner.TidyRoot(root, mine) is not { } full) continue;
            // 작가의 완료·중복·학습(또는 그 안)도 안 받음 (옮겨 둔 판이 작가 폴더로 읽히면 안 됨)
            if (InsideSpecialFolder(full, names))
            {
                mine.Add(new ScanProblem(full, Loc.F($"작가 폴더의 {ArtistNames.DoneFolder}·{ArtistNames.DuplicateFolder}·{ArtistNames.TrainingFolder} 폴더(또는 그 안)는 모음 폴더로 쓸 수 없어 훑지 않았다냥")));
                continue;
            }
            if (!Directory.Exists(full)) { mine.Add(new ScanProblem(full, Loc.T("폴더가 없다냥"))); continue; }   // 없는 폴더는 알리고 넘어감
            if (Seen(full)) continue;   // 앞서 본 폴더
            if (Look(new DirectoryInfo(full), names, mine) is not { } top) continue;   // 못 읽음 (문제는 이미 더함)
            // 모음 폴더 자신에 판 폴더가 있으면 그 폴더 하나가 작가 폴더
            if (top.Classes.Count > 0) { found.Add(new ArtistFolder(full, top.Classes)); continue; }
            foreach (var dir in top.Subfolders)
            {
                if (Seen(dir.FullName)) continue;   // 앞서 본 폴더
                if (Look(dir, names, mine) is not { } sub) continue;
                // 판 폴더가 있으면 작가 폴더, 없으면 건너뛰고 알림 (들어갈 작가 폴더는 다 찾은 뒤에 짐작)
                if (sub.Classes.Count > 0) found.Add(new ArtistFolder(dir.FullName, sub.Classes));
                else
                {
                    loose.Add(mine.Count);
                    mine.Add(new ScanProblem(dir.FullName, Loc.T("판 폴더(미번역·번역·무검열)가 없어 건너뛰었다냥")));
                }
            }
        }
        if (guess) GuessArtists(mine, loose, found);
        foreach (var problem in mine) problems.Add(problem);
        return [.. found.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Path, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>판 폴더 없는 폴더의 문제에 이름 맨 앞의 [작가]와 맞는 작가 폴더를 짐작해 붙임 (맞는 작가 폴더가 꼭 하나일 때만)</summary>
    /// <param name="problems">이번 찾기의 문제들 (짐작을 붙인 것으로 바꿔 넣음)</param>
    /// <param name="loose">그 가운데 판 폴더 없는 폴더의 문제 자리</param>
    /// <param name="artists">찾은 작가 폴더들</param>
    /// <remarks>작가 폴더의 열쇠는 [작가]가 붙은 폴더가 있을 때만 처음 한 번 지음 (판 폴더 바로 아래 이름만 읽음)</remarks>
    private static void GuessArtists(List<ScanProblem> problems, List<int> loose, IReadOnlyList<ArtistFolder> artists)
    {
        List<(ArtistFolder Artist, HashSet<string> Keys)>? keyed = null;
        foreach (int at in loose)
        {
            var name = SeriesNames.ArtistOf(IoPath.GetFileName(problems[at].Path));
            if (name.Length == 0) continue;   // 맨 앞에 [작가]가 없음
            keyed ??= [.. artists.Select(a => (a, KeysOf(a)))];
            var matches = keyed.Where(k => k.Keys.Contains(name)).Take(2).ToList();
            if (matches.Count == 1) problems[at] = problems[at] with { Guess = new ArtistGuess(name, matches[0].Artist.Path) };
        }
    }

    /// <summary>작가 폴더의 [작가] 열쇠: 작가 폴더 이름 + 판 폴더 바로 아래 폴더 이름의 [작가] (대소문자 무시)</summary>
    /// <remarks>못 읽는 판 폴더는 건너뜀 (짐작이 안 붙을 뿐)</remarks>
    private static HashSet<string> KeysOf(ArtistFolder artist)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { artist.Name.Trim() };
        foreach (var folder in artist.ClassFolders)
        {
            try
            {
                foreach (var dir in new DirectoryInfo(folder.Path).EnumerateDirectories().Where(BookScanner.Enters))
                    if (SeriesNames.ArtistOf(dir.Name) is { Length: > 0 } key) keys.Add(key);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return keys;
    }

    /// <summary>폴더가 작가 폴더의 완료·중복·학습이거나 그 안인지 (특수 이름의 폴더이고 그 부모에 판 폴더가 있음)</summary>
    /// <remarks>판 폴더가 없는 곳의 "완료" 같은 폴더는 그냥 이름이라 false. 못 읽는 부모는 작가 폴더로 안 봄</remarks>
    private static bool InsideSpecialFolder(string path, ArtistNames names)
    {
        var dir = new DirectoryInfo(path);
        while (dir.Parent is { } parent)
        {
            if (ArtistNames.IsSpecial(dir.Name))
            {
                try { if (parent.EnumerateDirectories().Any(d => names.TryClassOf(d.Name, out _))) return true; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
            dir = parent;
        }
        return false;
    }

    /// <summary>폴더 바로 아래를 읽어 들어갈 하위 폴더와 그 가운데 판 폴더를 가름</summary>
    /// <returns>들어갈 하위 폴더(이름 차례)와 판 폴더(이름 차례). 못 읽으면 null (문제를 더함)</returns>
    /// <remarks>판 폴더가 있으면(= 작가 폴더) 판 폴더도 특수 폴더도 아닌 하위 폴더와 찌꺼기 아닌 파일을 "모르는 폴더"·"모르는 파일"로 알림. 없으면 작가 폴더가 아니니 따지지 않음</remarks>
    private static (List<DirectoryInfo> Subfolders, List<LibraryFolder> Classes)? Look(DirectoryInfo dir, ArtistNames names, ICollection<ScanProblem> problems)
    {
        try
        {
            var subfolders = dir.EnumerateDirectories().Where(BookScanner.Enters).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var classes = new List<LibraryFolder>();
            var unknown = new List<string>();
            foreach (var d in subfolders)
            {
                if (names.TryClassOf(d.Name, out var c)) classes.Add(new LibraryFolder(c, d.FullName));
                else if (!ArtistNames.IsSpecial(d.Name)) unknown.Add(d.FullName);   // 이 앱의 폴더도 판 폴더도 아님
            }
            // 작가 폴더(판 폴더가 있는 폴더)면 모르는 폴더·파일을 알림
            if (classes.Count > 0)
            {
                foreach (var path in unknown) problems.Add(new ScanProblem(path, Loc.T("모르는 폴더라 안 건드렸다냥")));
                foreach (var file in dir.EnumerateFiles().Where(f => !BookScanner.IsLitterFile(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                    problems.Add(new ScanProblem(file.FullName, Loc.T("모르는 파일이라 안 건드렸다냥")));
            }
            return (subfolders, classes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            problems.Add(new ScanProblem(dir.FullName, Loc.F($"폴더를 읽지 못했다냥 — {ex.Message}")));
            return null;
        }
    }
}
