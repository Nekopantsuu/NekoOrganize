// 작가 폴더 방식의 폴더 이름: 판 폴더 이름 낱말(설정)과 특수 폴더(완료·중복·학습) 이름
namespace NekoOrganize.Core.Library;

/// <summary>작가 폴더 방식에서 폴더 이름으로 정하는 것 — 판 폴더(미번역·번역·무검열)의 이름 낱말과 이 앱이 만드는 특수 폴더(완료·중복·학습)의 이름</summary>
/// <param name="Raw">미번역 판 폴더의 이름들</param>
/// <param name="Translated">번역 판 폴더의 이름들</param>
/// <param name="Uncensored">무검열 판 폴더의 이름들</param>
public sealed record ArtistNames(IReadOnlyList<string> Raw, IReadOnlyList<string> Translated, IReadOnlyList<string> Uncensored)
{
    /// <summary>가장 좋은 판을 모으는 폴더의 이름 (작가 폴더 바로 아래, 고정)</summary>
    public const string DoneFolder = "완료";   // loc:none
    /// <summary>치운 판을 옮기는 폴더의 이름 (작가 폴더 바로 아래, 고정)</summary>
    public const string DuplicateFolder = "중복";   // loc:none
    /// <summary>무검열·검열 짝을 모으는 폴더의 이름 (작가 폴더 바로 아래, 고정)</summary>
    public const string TrainingFolder = "학습";   // loc:none

    private static readonly string[] Special = [DoneFolder, DuplicateFolder, TrainingFolder];

    /// <summary>설정에서 이름 규칙을 만듦</summary>
    /// <returns>판 폴더 이름 규칙 (쉼표로 가른 낱말 목록 셋)</returns>
    public static ArtistNames From(AppSettings s) =>
        new(NameTags.Split(s.ArtistRawNames), NameTags.Split(s.ArtistTranslatedNames), NameTags.Split(s.ArtistUncensoredNames));

    /// <summary>폴더 이름이 판 폴더인지 보고 그 분류를 얻음</summary>
    /// <param name="folderName">폴더 이름 (경로 없이)</param>
    /// <param name="c">판 폴더의 분류 (Raw·Translated·Uncensored). 아니면 Raw</param>
    /// <returns>앞뒤 빈칸을 뗀 이름 전체가 목록의 낱말과 (대소문자 무시) 같을 때만 true. 낱말이 이름의 일부일 뿐이면 false</returns>
    /// <remarks>특수 폴더의 이름은 설정의 낱말과 겹쳐도 false (이 앱이 만든 폴더를 원본으로 다시 훑지 않게)</remarks>
    public bool TryClassOf(string folderName, out BookClass c)
    {
        var name = folderName.Trim();
        c = BookClass.Raw;
        if (IsSpecial(name)) return false;
        if (Has(Raw, name)) { c = BookClass.Raw; return true; }
        if (Has(Translated, name)) { c = BookClass.Translated; return true; }
        if (Has(Uncensored, name)) { c = BookClass.Uncensored; return true; }
        return false;
    }

    /// <summary>판 폴더 이름 칸 셋을 쓸 수 있는지 (설정 창이 저장하기 전에 봄)</summary>
    /// <returns>문제가 없으면 null, 있으면 까닭 — 빈 칸(그 판을 못 찾음) · 특수 폴더 이름(이 앱의 폴더와 겹침) · 두 칸에 든 같은 낱말(어느 판인지 모름)</returns>
    public static string? Problem(string raw, string translated, string uncensored)
    {
        var fields = new[] { NameTags.Split(raw), NameTags.Split(translated), NameTags.Split(uncensored) };
        if (fields.Any(f => f.Count == 0)) return Loc.T("미번역·번역·무검열 폴더 이름 칸은 비울 수 없다냥");
        if (fields.SelectMany(f => f).FirstOrDefault(IsSpecial) is { } special)
            return Loc.F($"'{special}' — 이 앱이 쓰는 폴더 이름이라 판 폴더 이름으로 쓸 수 없다냥");
        var twice = fields.SelectMany((f, i) => f.Select(w => (Word: w, Field: i)))
            .GroupBy(x => x.Word, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Select(x => x.Field).Distinct().Count() > 1);
        return twice == null ? null : Loc.F($"'{twice.Key}' — 두 칸에 같이 들어 있다냥. 한 칸에만 적어 줘냥");
    }

    /// <summary>이 앱이 만드는 폴더(완료·중복·학습)의 이름인지 (대소문자 무시)</summary>
    public static bool IsSpecial(string folderName) => Special.Contains(folderName, StringComparer.OrdinalIgnoreCase);

    /// <summary>낱말 목록에 이 이름과 같은 것이 있는지 (대소문자 무시)</summary>
    private static bool Has(IReadOnlyList<string> words, string name) =>
        words.Any(w => string.Equals(w, name, StringComparison.OrdinalIgnoreCase));
}
