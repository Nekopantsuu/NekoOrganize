using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>계획에서 작품을 어떻게 할지</summary>
public enum PlanAction
{
    /// <summary>남김</summary>
    Keep,
    /// <summary>치움 (보관 폴더로 옮김)</summary>
    Remove,
}

/// <summary>작품을 판정하지 않은 까닭</summary>
public enum SkipReason
{
    /// <summary>읽지 못한 쪽이 있음 (못 읽는 형식·깨진 파일)</summary>
    UnreadablePages,
    /// <summary>그림 쪽이 너무 적음 (같은 작품이라는 증거가 모자람)</summary>
    TooFewPages,
}

/// <summary>작품과 그 쪽 지문</summary>
/// <param name="Book">작품</param>
/// <param name="Pages">쪽 지문 (쪽 차례, 못 읽은 쪽은 null)</param>
public sealed record BookPrint(Book Book, IReadOnlyList<PageHash?> Pages)
{
    /// <summary>모든 쪽을 읽었는지</summary>
    public bool Readable => Pages.All(p => p != null);

    /// <summary>그림 쪽(빈 쪽이 아닌 쪽) 수</summary>
    public int PicturePages => Pages.Count(p => p is { IsBlank: false });

    /// <summary>쪽 넓이(가로×세로)의 중앙값. 같은 분류에서 더 큰 그림을 남길 때 씀</summary>
    public long MedianArea
    {
        get
        {
            var areas = Pages.Where(p => p != null).Select(p => (long)p!.Width * p.Height).Order().ToList();
            return areas.Count == 0 ? 0 : areas[areas.Count / 2];
        }
    }
}

/// <summary>계획의 한 줄: 작품 하나를 남길지 치울지와 그 근거</summary>
/// <param name="Book">작품</param>
/// <param name="Action">남김/치움</param>
/// <param name="Keeper">치움이면 이 작품의 쪽을 담고 있는 남는 작품. 남김이면 가장 많이 겹친 남는 작품(그 작품에 없는 쪽이 있어 남김), 없으면 null</param>
/// <param name="Match">Keeper에 맞댄 결과 (Keeper가 있을 때)</param>
public sealed record PlanItem(Book Book, PlanAction Action, Book? Keeper, PairMatch? Match)
{
    /// <summary>Keeper에 짝이 없는 쪽 수 (치움이면 이 작품에만 있는 쪽 — 같이 옮겨짐)</summary>
    public int OnlyHere => Match == null ? 0 : Book.Pages.Count - Match.Matched;

    /// <summary>치움이지만 이 작품에만 있는 쪽이 여럿이라 사용자가 보고 골라야 하는지</summary>
    public bool NeedsReview => Action == PlanAction.Remove && OnlyHere > DedupePlanner.ReviewAbove;
}

/// <summary>같은 그림을 가진 작품 묶음 (우선순위 차례)</summary>
public sealed record DedupeGroup(IReadOnlyList<PlanItem> Items);

/// <summary>판정하지 않은 작품</summary>
public sealed record SkippedBook(Book Book, SkipReason Reason);

/// <summary>찾기의 결과: 묶음들과 건너뛴 작품</summary>
/// <param name="Groups">같은 그림을 가진 작품 묶음 (첫 작품의 경로 순)</param>
/// <param name="Skipped">판정하지 않은 작품 (경로 순)</param>
/// <param name="BookCount">훑은 작품 수</param>
/// <param name="Basis">이 계획을 만든 바탕 (BasisOf의 글). 모르면 빈 글</param>
public sealed record DedupePlan(IReadOnlyList<DedupeGroup> Groups, IReadOnlyList<SkippedBook> Skipped, int BookCount, string Basis = "")
{
    /// <summary>계획의 바탕이 되는 입력(라이브러리 폴더와 분류, 이름 낱말, 같은 쪽 비율)을 한 글로 적음</summary>
    /// <param name="folders">훑은 라이브러리 폴더</param>
    /// <param name="settings">찾을 때의 설정</param>
    /// <returns>바탕이 같으면 같은 글 (폴더의 차례·경로의 대소문자·낱말 사이의 빈칸은 무시)</returns>
    public static string BasisOf(IEnumerable<LibraryFolder> folders, AppSettings settings)
    {
        var lines = folders.Select(f => $"{BookClasses.Code(f.Class)}|{LibraryFolder.Normalize(f.Path).ToUpperInvariant()}").Order(StringComparer.Ordinal);
        string Words(string text) => string.Join(",", NameTags.Split(text));
        string tags = settings.UseNameTags ? $"{Words(settings.TagsUncensored)}|{Words(settings.TagsTranslated)}|{Words(settings.TagsIgnore)}" : "-";   // loc:none
        return string.Join("\n", lines) + $"\n#{tags}#{settings.MinSharedPercent}";
    }

    /// <summary>설정의 라이브러리 폴더로 만든 계획의 바탕</summary>
    public static string BasisOf(AppSettings settings) => BasisOf(LibraryFolder.Parse(settings.LibraryFolders), settings);

    /// <summary>이 계획이 지금 설정과 같은 바탕에서 나왔는지 (아니면 옛 분류·옛 낱말로 정한 계획 → 정리하면 안 됨)</summary>
    public bool IsCurrentFor(AppSettings settings) => Basis.Length > 0 && Basis == BasisOf(settings);

    /// <summary>치우기로 한 줄들</summary>
    public IEnumerable<PlanItem> Removals => Groups.SelectMany(g => g.Items).Where(i => i.Action == PlanAction.Remove);
}
