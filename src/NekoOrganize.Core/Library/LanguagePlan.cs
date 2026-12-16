using NekoOrganize.Core.Engine;
using IoPath = System.IO.Path;

namespace NekoOrganize.Core.Library;

/// <summary>언어로 나누기에서 작품 하나의 할 일</summary>
public enum LanguageAction
{
    /// <summary>이미 맞는 자리에 있음</summary>
    Stay,
    /// <summary>한국어 → 번역 폴더로</summary>
    ToTranslated,
    /// <summary>다른 언어 → 미번역\&lt;언어&gt; 폴더로</summary>
    ToLanguageFolder,
    /// <summary>언어를 못 정함 — 사용자가 보고 고름 (옮기지 않음)</summary>
    Review,
    /// <summary>NekoManga 결과가 얽힌 작품 — 읽지도 옮기지도 않음</summary>
    Held,
}

/// <summary>미번역 아래 언어별 폴더의 이름 (디스크의 이름 — 번역하지 않음)</summary>
public sealed record LanguageNames(string Japanese, string Chinese, string English)
{
    public static LanguageNames Default { get; } = new("일본어", "중국어", "영어");   // loc:none

    /// <summary>설정의 언어 폴더 이름 (앞뒤 빈칸은 뗌)</summary>
    public static LanguageNames From(AppSettings s) => new(s.LanguageJapaneseName.Trim(), s.LanguageChineseName.Trim(), s.LanguageEnglishName.Trim());

    /// <summary>이 이름들을 쓸 수 있는지 (설정 창이 저장하기 전에, 러너가 시작하기 전에 봄)</summary>
    /// <param name="tags">이름 낱말 규칙 — 언어 폴더 이름에 번역·무검열 낱말이 들면 그 아래 작품의 분류가 바뀜</param>
    /// <returns>문제가 없으면 null, 있으면 까닭 — 빈 이름 · 폴더 이름으로 못 쓰는 글자 · 같은 이름 둘 · 이 앱의 폴더 이름 · 이름 낱말이 든 이름</returns>
    public string? Problem(NameTags tags)
    {
        var all = new[] { Japanese, Chinese, English };
        if (all.Any(n => n.Length == 0)) return Loc.T("언어 폴더 이름은 비울 수 없다냥");
        if (all.FirstOrDefault(n => n.IndexOfAny(IoPath.GetInvalidFileNameChars()) >= 0 || n.EndsWith('.') || n != n.Trim()) is { } bad)
            return Loc.F($"'{bad}' — 폴더 이름으로 쓸 수 없는 글자가 있다냥");
        if (all.Distinct(StringComparer.OrdinalIgnoreCase).Count() < all.Length) return Loc.T("언어 폴더 이름이 서로 같으면 안 된다냥");
        if (all.FirstOrDefault(ArtistNames.IsSpecial) is { } special)
            return Loc.F($"'{special}' — 이 앱이 쓰는 폴더 이름이라 언어 폴더 이름으로 쓸 수 없다냥");
        foreach (var name in all)
            if (tags.Uncensored.Concat(tags.Translated).FirstOrDefault(w => name.Contains(w, StringComparison.OrdinalIgnoreCase)) is { } word)
                return Loc.F($"'{name}' — 이름 낱말 '{word}'이 들어 있어 그 폴더의 작품이 다른 분류로 읽힌다냥");
        return null;
    }

    /// <summary>그 언어의 폴더 이름 (한국어·모름은 폴더가 없음 → null)</summary>
    public string? NameOf(BookLanguage language) => language switch
    {
        BookLanguage.Japanese => Japanese,
        BookLanguage.Chinese => Chinese,
        BookLanguage.English => English,
        _ => null,
    };

    /// <summary>미번역 폴더 기준 상대 경로가 일본어가 아닌 언어 폴더(중국어·영어) 아래인지</summary>
    public bool IsOtherLanguage(string relativePath)
    {
        var first = relativePath.Split(IoPath.DirectorySeparatorChar, IoPath.AltDirectorySeparatorChar)[0];
        return new[] { Chinese, English }.Contains(first, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>이 앱이 만드는 언어 폴더의 이름인지</summary>
    public bool IsLanguageFolder(string name) =>
        new[] { Japanese, Chinese, English }.Contains(name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>언어로 나누기의 한 줄</summary>
/// <param name="Book">작품</param>
/// <param name="Artist">작가 폴더의 전체 경로</param>
/// <param name="Letters">읽은 글자 수 (뽑은 쪽들의 합)</param>
/// <param name="PagesRead">읽은 쪽 수</param>
/// <param name="PagesFailed">읽으려다 못 읽은 쪽 수</param>
/// <param name="Verdict">언어 판정</param>
/// <param name="Action">할 일</param>
/// <param name="Target">옮겨 갈 자리 (옮기지 않으면 null)</param>
public sealed record LanguageItem(Book Book, string Artist, LetterCounts Letters, int PagesRead, int PagesFailed, LanguageVerdict Verdict, LanguageAction Action, string? Target)
{
    /// <summary>옮기는 줄인지</summary>
    public bool Moves => Action is LanguageAction.ToTranslated or LanguageAction.ToLanguageFolder;
}

/// <summary>언어로 나누기의 찾기 결과</summary>
/// <param name="Items">작품마다 한 줄 (경로 순)</param>
/// <param name="Basis">이 계획을 만든 바탕 (BasisOf의 글). 모르면 빈 글</param>
public sealed record LanguagePlan(IReadOnlyList<LanguageItem> Items, string Basis = "")
{
    /// <summary>계획의 바탕(모음 폴더, 판 폴더 이름, 언어 폴더 이름, 이름 낱말)을 한 글로 적음</summary>
    public static string BasisOf(AppSettings s) => BasisOf(ArtistLibrary.ParseRoots(s.ArtistRoots), s);

    /// <summary>계획의 바탕을 한 글로 적음 — 모음 폴더는 실제로 훑은 것</summary>
    /// <returns>바탕이 같으면 같은 글</returns>
    public static string BasisOf(IEnumerable<string> scanned, AppSettings s)
    {
        var roots = ArtistLibrary.ParseRoots(ArtistLibrary.FormatRoots(scanned)).Select(r => r.ToUpperInvariant()).Order(StringComparer.Ordinal);
        static string Words(string text) => string.Join(",", NameTags.Split(text));
        var names = LanguageNames.From(s);
        string tags = s.UseNameTags ? $"{Words(s.TagsUncensored)}|{Words(s.TagsTranslated)}|{Words(s.TagsIgnore)}" : "-";   // loc:none
        return $"language\n{string.Join("\n", roots)}\n#{Words(s.ArtistRawNames)}|{Words(s.ArtistTranslatedNames)}|{Words(s.ArtistUncensoredNames)}#{names.Japanese}|{names.Chinese}|{names.English}#{tags}";   // loc:none
    }

    /// <summary>이 계획이 지금 설정과 같은 바탕에서 나왔는지 (아니면 옛 설정으로 정한 계획 → 정리하면 안 됨)</summary>
    public bool IsCurrentFor(AppSettings s) => Basis.Length > 0 && Basis == BasisOf(s);

    /// <summary>옮기는 줄</summary>
    public IEnumerable<LanguageItem> Moves => Items.Where(i => i.Moves);
}

/// <summary>읽은 언어로 작품이 갈 자리를 정함 (순수 — 파일을 안 봄)</summary>
public static class LanguagePlanner
{
    /// <summary>작품 하나의 할 일과 갈 자리</summary>
    /// <param name="book">작품 (Root = 든 판 폴더)</param>
    /// <param name="inRaw">미번역 판 폴더에 든 작품인지 (아니면 번역 판 폴더)</param>
    /// <param name="verdict">언어 판정</param>
    /// <param name="rawDir">이 작가의 미번역 폴더</param>
    /// <param name="translatedDir">이 작가의 번역 폴더</param>
    /// <param name="names">언어 폴더 이름</param>
    /// <returns>할 일과 자리 (그대로·확인 필요면 자리는 null)</returns>
    public static (LanguageAction Action, string? Target) Decide(Book book, bool inRaw, LanguageVerdict verdict, string rawDir, string translatedDir, LanguageNames names)
    {
        // 확실하지 않으면 옮기지 않음
        if (!verdict.Sure || verdict.Language == BookLanguage.Unknown) return (LanguageAction.Review, null);
        var relative = IoPath.GetRelativePath(book.Root, book.Path);
        // 판 폴더 자신이 작품이면 옮길 이름이 없음
        if (relative == ".") return (LanguageAction.Review, null);
        // 미번역 아래의 언어 폴더는 떼고 다시 붙임 (겹겹이 쌓이지 않게)
        var parts = relative.Split(IoPath.DirectorySeparatorChar);
        if (inRaw && parts.Length > 1 && names.IsLanguageFolder(parts[0])) relative = IoPath.Combine(parts[1..]);
        bool korean = verdict.Language == BookLanguage.Korean;
        var target = korean ? IoPath.Combine(translatedDir, relative) : IoPath.Combine(rawDir, names.NameOf(verdict.Language)!, relative);
        if (string.Equals(target, book.Path, StringComparison.OrdinalIgnoreCase)) return (LanguageAction.Stay, null);
        return (korean ? LanguageAction.ToTranslated : LanguageAction.ToLanguageFolder, target);
    }
}

/// <summary>작품에서 글을 읽을 쪽을 고름</summary>
public static class PagePicker
{
    /// <summary>표지·후기 쪽(앞뒤 10%)을 피해 고르게 퍼진 쪽 번호</summary>
    /// <param name="pageCount">작품의 쪽 수</param>
    /// <param name="want">읽을 쪽 수</param>
    /// <returns>쪽 번호 (0부터, 차례대로). 쪽이 want 이하면 전부</returns>
    public static IReadOnlyList<int> Spread(int pageCount, int want)
    {
        if (pageCount <= want) return [.. Enumerable.Range(0, pageCount)];
        // 앞뒤를 빼되, 뺀 뒤에도 want쪽은 남게
        int skip = Math.Min(Math.Max(1, pageCount / 10), (pageCount - want) / 2);
        int first = skip, last = pageCount - 1 - skip;
        return [.. Enumerable.Range(0, want).Select(i => first + (int)Math.Round((double)i * (last - first) / (want - 1))).Distinct()];
    }

    /// <summary>뽑은 쪽을 읽는 차례: 서로 먼 쪽부터 (앞의 두 쪽만 읽고 멈춰도 한쪽에 몰리지 않게)</summary>
    /// <param name="count">뽑은 쪽 수</param>
    /// <returns>0..count-1을 한 번씩 (0, 가운데, 1/4, 3/4 … 차례)</returns>
    public static IReadOnlyList<int> ReadOrder(int count)
    {
        int bits = 0;
        while ((1 << bits) < count) bits++;
        // 번호의 비트를 뒤집은 값의 차례 = 절반씩 갈라 가는 차례
        int Reversed(int i) => Enumerable.Range(0, bits).Aggregate(0, (acc, b) => acc | (((i >> b) & 1) << (bits - 1 - b)));
        return [.. Enumerable.Range(0, count).OrderBy(Reversed)];
    }
}
