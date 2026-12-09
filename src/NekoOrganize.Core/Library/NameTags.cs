namespace NekoOrganize.Core.Library;

/// <summary>작품에 매긴 분류와 그 근거</summary>
/// <param name="Class">매긴 분류</param>
/// <param name="UncensoredTag">이름의 이 낱말 때문에 무검열이 됨 (폴더 분류가 이미 무검열이면 null)</param>
/// <param name="TranslatedTag">이름의 이 낱말 때문에 번역이 됨 (폴더 분류가 이미 번역이면 null)</param>
public sealed record BookClassification(BookClass Class, string? UncensoredTag, string? TranslatedTag);

/// <summary>폴더 이름의 낱말로 분류를 덧붙이는 규칙 (라이브러리 폴더의 분류가 기본, 낱말은 성질을 켜기만 함)</summary>
/// <param name="Uncensored">무검열 낱말</param>
/// <param name="Translated">번역 낱말</param>
/// <param name="Ignore">이름에서 먼저 지우는 낱말 ("미번역"의 "번역"에 안 걸리게)</param>
public sealed record NameTags(IReadOnlyList<string> Uncensored, IReadOnlyList<string> Translated, IReadOnlyList<string> Ignore)
{
    /// <summary>낱말을 안 보는 규칙 (폴더 분류만 씀)</summary>
    public static readonly NameTags None = new([], [], []);

    /// <summary>설정에서 규칙을 만듦</summary>
    /// <returns>낱말 규칙. 이름 낱말을 꺼 두었으면 None</returns>
    public static NameTags From(AppSettings s) =>
        s.UseNameTags ? new(Split(s.TagsUncensored), Split(s.TagsTranslated), Split(s.TagsIgnore)) : None;

    /// <summary>지운 낱말의 자리에 넣는 글자 (양옆이 붙어 새 낱말이 되지 않게)</summary>
    private const char Gap = '\u0001';

    /// <summary>쉼표로 가른 낱말 글을 목록으로 읽음</summary>
    /// <returns>낱말 목록 (앞뒤 빈칸을 떼고, 빈 낱말·대소문자만 다른 중복은 버림)</returns>
    public static IReadOnlyList<string> Split(string? text)
    {
        var words = new List<string>();
        foreach (var part in (text ?? "").Split(','))
        {
            var word = part.Trim();
            // 빈 낱말은 어떤 이름에나 걸리니 버림
            if (word.Length > 0 && !words.Contains(word, StringComparer.OrdinalIgnoreCase)) words.Add(word);
        }
        return words;
    }

    /// <summary>폴더 분류에 이름 낱말을 덧붙여 작품의 분류를 정함</summary>
    /// <param name="baseClass">라이브러리 폴더의 분류</param>
    /// <param name="segments">라이브러리 폴더 아래의 경로 조각 (하위 폴더 이름 ~ 작품 폴더 이름)</param>
    /// <returns>분류와 근거 낱말</returns>
    public BookClassification Classify(BookClass baseClass, IEnumerable<string> segments)
    {
        bool uncensored = BookClasses.IsUncensored(baseClass), translated = BookClasses.IsTranslated(baseClass);
        if ((uncensored || Uncensored.Count == 0) && (translated || Translated.Count == 0)) return new(baseClass, null, null);   // 더 켤 것이 없음
        var names = segments.Select(Strip).ToList();
        var uncensoredTag = uncensored ? null : FirstFound(Uncensored, names);
        var translatedTag = translated ? null : FirstFound(Translated, names);
        return new(BookClasses.Of(uncensored || uncensoredTag != null, translated || translatedTag != null), uncensoredTag, translatedTag);
    }

    /// <summary>이름에서 무시할 낱말을 지움 (대소문자 무시, 지운 자리는 Gap)</summary>
    private string Strip(string name)
    {
        foreach (var word in Ignore)
            name = name.Replace(word, Gap.ToString(), StringComparison.OrdinalIgnoreCase);
        return name;
    }

    /// <summary>이름들에 든 첫 낱말을 찾음 (목록의 차례대로)</summary>
    /// <returns>걸린 낱말. 없으면 null</returns>
    private static string? FirstFound(IReadOnlyList<string> words, List<string> names) =>
        words.FirstOrDefault(w => names.Any(n => n.Contains(w, StringComparison.OrdinalIgnoreCase)));
}
