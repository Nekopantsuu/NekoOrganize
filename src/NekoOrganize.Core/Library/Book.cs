using IoPath = System.IO.Path;

namespace NekoOrganize.Core.Library;

/// <summary>작품의 쪽 파일 하나</summary>
/// <param name="Name">파일 이름 (폴더 없이)</param>
/// <param name="Length">바이트 길이</param>
/// <param name="WriteTicks">마지막 수정 시각 (UTC 틱). 길이와 함께 '찾았을 때 그대로인가'를 가림</param>
public sealed record BookPage(string Name, long Length, long WriteTicks);

/// <summary>작품 하나 (그림 파일이 바로 아래에 든 폴더)</summary>
/// <param name="Path">작품 폴더의 전체 경로</param>
/// <param name="Root">이 작품을 맡은 라이브러리 폴더</param>
/// <param name="Class">매긴 분류</param>
/// <param name="UncensoredTag">이름의 이 낱말 때문에 무검열이 됨 (아니면 null)</param>
/// <param name="TranslatedTag">이름의 이 낱말 때문에 번역이 됨 (아니면 null)</param>
/// <param name="Pages">쪽 파일들 (자연 정렬)</param>
public sealed record Book(string Path, string Root, BookClass Class, string? UncensoredTag, string? TranslatedTag, IReadOnlyList<BookPage> Pages)
{
    /// <summary>작품 폴더의 이름 (드라이브 뿌리면 경로 그대로)</summary>
    public string Name => IoPath.GetFileName(Path) is { Length: > 0 } name ? name : Path;

    /// <summary>쪽 파일의 바이트 합</summary>
    public long Bytes => Pages.Sum(p => p.Length);

    /// <summary>라이브러리 폴더 기준 상대 경로 (보관 폴더 안에서 쓸 자리)</summary>
    /// <remarks>작품이 라이브러리 폴더 자신이면 폴더 이름. 드라이브 뿌리라 이름이 없으면 경로의 글자·숫자만 (E:\ → E)</remarks>
    public string RelativePath
    {
        get
        {
            if (!string.Equals(Path, Root, StringComparison.OrdinalIgnoreCase)) return IoPath.GetRelativePath(Root, Path);
            if (IoPath.GetFileName(IoPath.TrimEndingDirectorySeparator(Path)) is { Length: > 0 } name) return name;
            var letters = new string([.. Path.Where(char.IsLetterOrDigit)]);
            return letters.Length > 0 ? letters : "root";   // loc:none
        }
    }

    /// <summary>읽을 수 없는 형식의 쪽이 있는지 (있으면 판정하지 않음)</summary>
    public bool HasUnreadablePages => Pages.Any(p => !ImgIo.IsImageFile(p.Name));

    /// <summary>쪽 파일의 전체 경로</summary>
    public string PagePath(int index) => IoPath.Combine(Path, Pages[index].Name);
}

/// <summary>훑다가 만난 문제 (없는 폴더·못 읽은 폴더). 작업은 계속 가고 화면에 알림</summary>
/// <param name="Guess">판 폴더 없이 모음 폴더에 놓인 작품이면 그 작품이 들어갈 만한 작가 폴더 (짐작 — 읽기만 함)</param>
public sealed record ScanProblem(string Path, string Message, ArtistGuess? Guess = null);
