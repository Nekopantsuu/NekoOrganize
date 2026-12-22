namespace NekoOrganize.Core.Library;

/// <summary>계획의 바탕 글(BasisOf)을 짓는 조각들 — 계획마다 같은 꼴로 적어야 "설정이 같은가"를 글 비교로 가를 수 있음</summary>
/// <remarks>조각의 꼴을 바꾸면 이미 만든 계획이 모두 옛것이 됨 (앱을 다시 켜면 다시 찾을 뿐이라 해는 없음)</remarks>
internal static class PlanBasis
{
    /// <summary>쉼표로 가른 낱말 글을 다듬어 다시 이음 (낱말 사이의 빈칸·빈 낱말·대소문자만 다른 중복은 무시)</summary>
    internal static string Words(string text) => string.Join(",", NameTags.Split(text));

    /// <summary>모음 폴더들을 차례·대소문자·끝 슬래시와 상관없이 한 글로 (한 줄에 하나)</summary>
    /// <param name="scanned">실제로 훑은 모음 폴더들</param>
    internal static string Roots(IEnumerable<string> scanned) =>
        string.Join("\n", ArtistLibrary.ParseRoots(ArtistLibrary.FormatRoots(scanned)).Select(r => r.ToUpperInvariant()).Order(StringComparer.Ordinal));

    /// <summary>이름 낱말 규칙 (끄면 "-")</summary>
    internal static string Tags(AppSettings s) =>
        s.UseNameTags ? $"{Words(s.TagsUncensored)}|{Words(s.TagsTranslated)}|{Words(s.TagsIgnore)}" : "-";   // loc:none

    /// <summary>작가 폴더 방식의 판 폴더 이름 셋 (미번역|번역|무검열)</summary>
    internal static string ClassNames(AppSettings s) =>
        $"{Words(s.ArtistRawNames)}|{Words(s.ArtistTranslatedNames)}|{Words(s.ArtistUncensoredNames)}";   // loc:none
}
