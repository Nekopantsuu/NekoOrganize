namespace NekoOrganize.Core.Library;

/// <summary>작품의 분류. 숫자가 작을수록 우선 (같은 그림이면 숫자가 작은 쪽을 남김)</summary>
public enum BookClass
{
    /// <summary>무검열 번역완료</summary>
    UncensoredTranslated = 0,
    /// <summary>무검열 (번역 안 됨)</summary>
    Uncensored = 1,
    /// <summary>번역완료 (검열 있음)</summary>
    Translated = 2,
    /// <summary>미번역 (검열 있음)</summary>
    Raw = 3,
}

/// <summary>분류의 성질·이름·설정 코드</summary>
public static class BookClasses
{
    /// <summary>모든 분류 (우선순위 순)</summary>
    public static readonly IReadOnlyList<BookClass> All =
        [BookClass.UncensoredTranslated, BookClass.Uncensored, BookClass.Translated, BookClass.Raw];

    /// <summary>무검열인 분류인지</summary>
    public static bool IsUncensored(BookClass c) => c is BookClass.UncensoredTranslated or BookClass.Uncensored;

    /// <summary>번역된 분류인지</summary>
    public static bool IsTranslated(BookClass c) => c is BookClass.UncensoredTranslated or BookClass.Translated;

    /// <summary>두 성질로 분류를 정함</summary>
    public static BookClass Of(bool uncensored, bool translated) =>
        uncensored ? (translated ? BookClass.UncensoredTranslated : BookClass.Uncensored)
                   : (translated ? BookClass.Translated : BookClass.Raw);

    /// <summary>화면에 보일 분류 이름 (지금 언어로)</summary>
    public static string Name(BookClass c) => c switch
    {
        BookClass.UncensoredTranslated => Loc.T("무검열 번역완료"),
        BookClass.Uncensored => Loc.T("무검열"),
        BookClass.Translated => Loc.T("번역완료"),
        _ => Loc.T("미번역"),
    };

    /// <summary>설정 파일에 적는 코드 (열거 이름)</summary>
    public static string Code(BookClass c) => c.ToString();

    /// <summary>설정 코드를 분류로 읽음 (대소문자 무시)</summary>
    /// <param name="code">코드. 숫자·모르는 이름은 안 받음</param>
    /// <returns>읽혔으면 true</returns>
    public static bool TryParse(string? code, out BookClass c)
    {
        var name = code?.Trim();
        foreach (var known in All)
            if (string.Equals(known.ToString(), name, StringComparison.OrdinalIgnoreCase)) { c = known; return true; }
        c = BookClass.Raw;
        return false;
    }
}
