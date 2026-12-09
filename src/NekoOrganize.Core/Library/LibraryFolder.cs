namespace NekoOrganize.Core.Library;

/// <summary>사용자가 넣은 라이브러리 폴더 하나와 그 분류 (설정 LibraryFolders의 한 줄 "분류코드|경로")</summary>
/// <param name="Class">이 폴더 아래 작품의 기본 분류</param>
/// <param name="Path">폴더 경로 (끝의 역슬래시 없이, 드라이브 뿌리는 그대로)</param>
public sealed record LibraryFolder(BookClass Class, string Path)
{
    /// <summary>설정 글을 폴더 목록으로 읽음</summary>
    /// <param name="text">한 줄에 하나 "분류코드|경로"</param>
    /// <returns>폴더 목록 (적힌 차례). 모르는 코드·빈 경로 줄은 버리고, 같은 폴더는 첫 줄만 남김</returns>
    /// <remarks>못 믿을 줄을 아무 분류로나 받으면 그 폴더의 작품이 엉뚱한 우선순위로 견줘짐 → 버림 (그 폴더는 안 훑음)</remarks>
    public static IReadOnlyList<LibraryFolder> Parse(string? text)
    {
        var folders = new List<LibraryFolder>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? "").Split('\n'))
        {
            int bar = line.IndexOf('|');
            if (bar <= 0) continue;   // 가름 글자가 없거나 코드가 빔
            if (!BookClasses.TryParse(line[..bar], out var c)) continue;
            var path = Normalize(line[(bar + 1)..]);
            if (path.Length == 0 || !seen.Add(path)) continue;
            folders.Add(new LibraryFolder(c, path));
        }
        return folders;
    }

    /// <summary>폴더 목록을 설정 글로 적음</summary>
    /// <returns>한 줄에 하나 "분류코드|경로" (줄 사이는 \n)</returns>
    public static string Format(IEnumerable<LibraryFolder> folders) =>
        string.Join("\n", folders.Select(f => $"{BookClasses.Code(f.Class)}|{f.Path}"));

    /// <summary>경로 글을 다듬음 (빈칸·줄 끝 글자 떼기, / → \, 끝의 역슬래시 떼기)</summary>
    /// <returns>다듬은 경로. 드라이브 뿌리(E:\)는 그대로</returns>
    public static string Normalize(string path)
    {
        var p = path.Trim().Replace('/', '\\');
        return p.Length == 0 ? "" : System.IO.Path.TrimEndingDirectorySeparator(p);
    }
}
