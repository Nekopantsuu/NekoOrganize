// 작가 폴더 방식의 계획: 묶음마다 작품을 완료·중복·학습으로 옮길지, 그대로 둘지
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>작가 폴더 방식에서 작품을 어떻게 할지</summary>
public enum ArtistAction
{
    /// <summary>완료 폴더로 옮김 (그 작품의 가장 좋은 판)</summary>
    ToDone,
    /// <summary>이미 완료 폴더에 있어 그대로 둠</summary>
    StayDone,
    /// <summary>중복 폴더로 옮김</summary>
    ToDuplicate,
    /// <summary>학습 폴더로 옮김 (무검열·검열 짝)</summary>
    ToTraining,
    /// <summary>번역을 기다림 (그대로 둠)</summary>
    Wait,
    /// <summary>NekoManga 번역이 덜 끝남 (그대로 둠)</summary>
    InProgress,
}

/// <summary>계획의 한 줄</summary>
/// <param name="Item">작품과 역할</param>
/// <param name="Action">할 일</param>
/// <param name="Keeper">떠나면 그 근거가 된 남는 판 (이 작품의 쪽을 담은 판, 또는 원본을 놓아 주는 NekoManga 판)</param>
/// <param name="Match">Keeper에 맞댄 결과 (Keeper가 있을 때)</param>
/// <param name="Review">쪽 수와 상관없이 사용자가 보고 골라야 하는지 (원본 없는 결과·판을 모르는 완료 작품)</param>
/// <param name="Linked">남는 끝난 NekoManga 결과의 원본이라 떠남 (owner가 근거 — 지문 맞춤이 없어도 확인 필요가 아님)</param>
public sealed record ArtistPlanItem(ShelfItem Item, ArtistAction Action, Book? Keeper, PairMatch? Match, bool Review = false, bool Linked = false)
{
    /// <summary>옮기는 줄인지</summary>
    public bool Moves => Action is ArtistAction.ToDone or ArtistAction.ToDuplicate or ArtistAction.ToTraining;

    /// <summary>제자리를 떠나 중복·학습으로 가는 줄인지</summary>
    public bool Leaves => Action is ArtistAction.ToDuplicate or ArtistAction.ToTraining;

    /// <summary>Keeper에 짝이 없는 쪽 수 (떠나면 이 작품에만 있는 쪽 — 같이 옮겨짐)</summary>
    public int OnlyHere => Match == null ? 0 : Item.Book.Pages.Count - Match.Matched;

    /// <summary>사용자가 보고 골라야 하는지 (체크를 풀어 둠) — 떠나는데 맞댄 근거가 없거나 이 판에만 있는 쪽이 여럿일 때도. owner로 이어진 원본은 owner가 근거라 둘 다 안 봄</summary>
    public bool NeedsReview => Review || (Leaves && !Linked && (Match == null || OnlyHere > DedupePlanner.ReviewAbove));

    /// <summary>기존 방식의 줄로 (미리보기·까닭 글에 씀)</summary>
    public PlanItem AsPlanItem() => new(Item.Book, Leaves ? PlanAction.Remove : PlanAction.Keep, Keeper, Match);
}

/// <summary>학습 묶음의 검열판·무검열판 짝 (묶음의 Items 번호)</summary>
/// <param name="Distances">짝 지은 쪽마다의 지문 거리 (Match.Pairs 차례, 못 읽은 쪽은 null)</param>
public sealed record ArtistPair(int Censored, int Uncensored, PairMatch Match, IReadOnlyList<double?>? Distances = null);

/// <summary>작가 폴더 안의 같은 작품 묶음</summary>
/// <param name="Artist">작가 폴더의 경로</param>
/// <param name="Items">줄 (남김·떠남 후보의 차례 → 기다림 → 번역 중)</param>
/// <param name="Pairs">학습 묶음이면 검열판 × 무검열판의 맞댄 짝</param>
public sealed record ArtistGroup(string Artist, IReadOnlyList<ArtistPlanItem> Items, IReadOnlyList<ArtistPair> Pairs)
{
    /// <summary>학습으로 가는 줄이 있는지</summary>
    public bool Training => Items.Any(i => i.Action == ArtistAction.ToTraining);
}

/// <summary>작가 폴더 방식의 찾기 결과</summary>
/// <param name="Groups">묶음 (첫 줄의 경로 순)</param>
/// <param name="Skipped">판정하지 않은 작품</param>
/// <param name="BookCount">훑은 작품 수</param>
/// <param name="Basis">이 계획을 만든 바탕 (BasisOf의 글). 모르면 빈 글</param>
public sealed record ArtistPlan(IReadOnlyList<ArtistGroup> Groups, IReadOnlyList<SkippedBook> Skipped, int BookCount, string Basis = "")
{
    /// <summary>계획의 바탕(모음 폴더, 판 폴더 이름, 이름 낱말, 같은 쪽 비율, 학습 모으기, 언어 폴더 이름)을 한 글로 적음</summary>
    /// <returns>바탕이 같으면 같은 글 (모음 폴더의 차례·대소문자·끝 슬래시, 낱말 사이의 빈칸은 무시)</returns>
    public static string BasisOf(AppSettings s) => BasisOf(ArtistLibrary.ParseRoots(s.ArtistRoots), s);

    /// <summary>계획의 바탕을 한 글로 적음 — 모음 폴더는 실제로 훑은 것</summary>
    /// <param name="scanned">훑은 모음 폴더들</param>
    /// <param name="s">그 밖의 바탕(판 폴더 이름·이름 낱말·비율·학습 모으기)을 읽을 설정</param>
    /// <returns>바탕이 같으면 같은 글</returns>
    public static string BasisOf(IEnumerable<string> scanned, AppSettings s)
    {
        var roots = ArtistLibrary.ParseRoots(ArtistLibrary.FormatRoots(scanned)).Select(r => r.ToUpperInvariant()).Order(StringComparer.Ordinal);
        static string Words(string text) => string.Join(",", NameTags.Split(text));
        string tags = s.UseNameTags ? $"{Words(s.TagsUncensored)}|{Words(s.TagsTranslated)}|{Words(s.TagsIgnore)}" : "-";   // loc:none
        return $"artist\n{string.Join("\n", roots)}\n#{Words(s.ArtistRawNames)}|{Words(s.ArtistTranslatedNames)}|{Words(s.ArtistUncensoredNames)}#{tags}#{s.MinSharedPercent}#{s.CollectTrainingPairs}#{(s.UseLanguageSort ? $"{s.LanguageJapaneseName.Trim()}|{s.LanguageChineseName.Trim()}|{s.LanguageEnglishName.Trim()}" : "-")}";   // loc:none
    }

    /// <summary>이 계획이 지금 설정과 같은 바탕에서 나왔는지 (아니면 옛 설정으로 정한 계획 → 정리하면 안 됨)</summary>
    public bool IsCurrentFor(AppSettings s) => Basis.Length > 0 && Basis == BasisOf(s);

    /// <summary>옮기는 줄들</summary>
    public IEnumerable<ArtistPlanItem> Moves => Groups.SelectMany(g => g.Items).Where(i => i.Moves);

    /// <summary>그대로 두는 기다림·번역 중 줄의 수 (확인 창과 요약이 같이 씀)</summary>
    public int Waiting => Groups.SelectMany(g => g.Items).Count(i => i.Action is ArtistAction.Wait or ArtistAction.InProgress);

    /// <summary>목록에 보일 묶음마다의 작가 이름표와 작가마다 1부터 매긴 번호</summary>
    /// <returns>Groups 차례. 이름표는 작가 폴더 이름 — 드라이브 뿌리면 경로, 다른 모음 폴더에 같은 이름의 작가가 있으면 경로</returns>
    public IReadOnlyList<(string Artist, int Number)> Listing()
    {
        var artists = Groups.Select(g => g.Artist).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        static string NameOf(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;
        string Label(string path) => artists.Count(a => string.Equals(NameOf(a), NameOf(path), StringComparison.OrdinalIgnoreCase)) > 1 ? path : NameOf(path);
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        return [.. Groups.Select(g => (Label(g.Artist), numbers[g.Artist] = numbers.GetValueOrDefault(g.Artist) + 1))];
    }
}
