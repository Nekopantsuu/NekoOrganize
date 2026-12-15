using System.Globalization;
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>화면에 보일 설명 글을 지음 (용량, 분류의 근거, 남김·치움의 까닭, 찾기 요약). 지금 화면 언어로</summary>
/// <remarks>창은 이 글을 그대로 보여 줌. 보여 줄 때마다 불러야 언어가 바뀐 뒤에도 맞음</remarks>
public static class Describe
{
    /// <summary>바이트 수를 읽기 좋은 글로 (소수점은 지역 설정과 무관하게 점)</summary>
    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.0} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):0.00} GB"),
    };

    /// <summary>긴 경로를 뿌리와 끝쪽 조각만 남겨 줄임 (가운데는 …)</summary>
    /// <param name="path">폴더 경로</param>
    /// <param name="max">넘지 않으려는 글자 수 (마지막 조각은 넘어도 늘 남김)</param>
    /// <returns>줄인 경로. 짧거나 줄여도 짧아지지 않으면 그대로</returns>
    public static string ShortPath(string path, int max = 34)
    {
        if (path.Length <= max) return path;
        var root = Path.GetPathRoot(path) ?? "";
        if (root.Length > 0 && !root.EndsWith('\\')) root += '\\';
        var segments = path.Length > root.Length ? path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries) : [];
        if (segments.Length < 2) return path;   // 줄일 조각이 없음
        string head = root + "…\\", tail = segments[^1];
        for (int i = segments.Length - 2; i >= 0; i--)
        {
            var longer = segments[i] + '\\' + tail;
            if (head.Length + longer.Length > max) break;
            tail = longer;
        }
        var shortened = head + tail;
        return shortened.Length < path.Length ? shortened : path;
    }

    /// <summary>작품의 분류가 어디서 왔는지 (폴더 지정인지, 이름의 어느 낱말 때문인지)</summary>
    public static string ClassReason(Book book)
    {
        if (book.UncensoredTag == null && book.TranslatedTag == null) return Loc.T("폴더에 지정한 분류다냥");
        // 이름 낱말이 켠 성질을 빼면 폴더에 지정한 분류
        var folderClass = BookClasses.Of(BookClasses.IsUncensored(book.Class) && book.UncensoredTag == null,
                                         BookClasses.IsTranslated(book.Class) && book.TranslatedTag == null);
        var words = string.Join("·", new[] { book.UncensoredTag, book.TranslatedTag }.Where(w => w != null).Select(w => $"'{w}'"));
        return Loc.F($"폴더 분류는 {BookClasses.Name(folderClass)}인데, 이름에 {words} 낱말이 있어 {BookClasses.Name(book.Class)}로 봤다냥");
    }

    /// <summary>계획의 한 줄이 왜 남김/치움인지</summary>
    public static string Reason(PlanItem item)
    {
        int pages = item.Book.Pages.Count;
        if (item.Keeper == null || item.Match == null) return Loc.T("이 묶음에서 가장 우선인 작품이다냥");
        string keeper = item.Keeper.Name;
        if (item.Action == PlanAction.Remove)
            return item.OnlyHere == 0
                ? Loc.F($"쪽 {pages}장이 전부 '{keeper}'에 있다냥")
                : Loc.F($"쪽 {pages}장 가운데 {item.Match.Matched}장이 '{keeper}'에 있다냥 · 이 작품에만 있는 {item.OnlyHere}장도 같이 옮겨진다냥");
        // 남김: 쪽이 모자라서인지, 쪽은 다 짝이 됐는데 증거·대비가 모자라서인지
        return item.OnlyHere == 0
            ? Loc.F($"쪽은 '{keeper}'의 것과 다 짝이 되지만 같은 작품이라는 증거가 모자라 남긴다냥")
            : Loc.F($"쪽 {pages}장 가운데 {item.Match.Matched}장만 '{keeper}'에 있어서 남긴다냥");
    }

    /// <summary>작품을 판정하지 않은 까닭</summary>
    public static string Skip(SkipReason reason) => reason switch
    {
        SkipReason.UnreadablePages => Loc.T("읽지 못한 쪽이 있어 판정하지 않았다냥 (깨진 그림이거나 AVIF·HEIC·JXL)"),
        _ => Loc.F($"그림 쪽이 {BookMatcher.MinEvidencePages}장보다 적어 판정하지 않았다냥"),
    };

    /// <summary>찾기 결과의 한 줄 요약</summary>
    public static string Summary(DedupePlan plan)
    {
        var removals = plan.Removals.ToList();
        var found = plan.Groups.Count == 0 ? Loc.F($"작품 {plan.BookCount}편을 봤는데 겹치는 작품이 없다냥 ♪")
            : removals.Count == 0 ? Loc.F($"작품 {plan.BookCount}편 가운데 묶음 {plan.Groups.Count}개 · 치울 작품은 없다냥")
            : Loc.F($"작품 {plan.BookCount}편 가운데 묶음 {plan.Groups.Count}개 · 치울 작품 {removals.Count}편 ({Bytes(removals.Sum(r => r.Book.Bytes))})");
        int review = removals.Count(r => r.NeedsReview);
        if (review > 0) found += Loc.F($" · 그 가운데 {review}편은 이 작품에만 있는 쪽이 많아 체크를 풀어 두었다냥");
        return plan.Skipped.Count > 0 ? found + Loc.F($" · 건너뛴 작품 {plan.Skipped.Count}편") : found;
    }


    /// <summary>작가 폴더 방식의 할 일 이름 (목록의 칸)</summary>
    public static string Action(ArtistAction action) => action switch
    {
        ArtistAction.ToDone => Loc.T("완료로"),
        ArtistAction.StayDone => Loc.T("그대로"),
        ArtistAction.ToDuplicate => Loc.T("중복으로"),
        ArtistAction.ToTraining => Loc.T("학습으로"),
        ArtistAction.Wait => Loc.T("기다림"),
        _ => Loc.T("번역 중"),
    };

    /// <summary>작가 폴더 방식의 한 줄이 왜 그 할 일인지</summary>
    public static string Reason(ArtistPlanItem item)
    {
        var shelf = item.Item;
        switch (item.Action)
        {
            case ArtistAction.ToDone:
                if (shelf.Kind != ShelfKind.Result) return Loc.T("이 작품에서 가장 좋은 판이라 완료에 모은다냥");
                return shelf.Result?.State == NekoState.NoSource
                    ? Loc.T("원본을 못 찾은 NekoManga 번역이다냥 — 다 번역됐는지 보고 골라 줘냥")
                    : Loc.T("NekoManga 번역이 끝나 완료에 모은다냥");
            case ArtistAction.StayDone:
                return Loc.T("이미 완료에 있는 가장 좋은 판이다냥");
            case ArtistAction.Wait:
                return Loc.T("NekoManga 번역을 기다리는 무검열 판이다냥");
            case ArtistAction.InProgress:
                // 번역 중인 결과 · 안에 결과가 든 완료 작품 · 번역 중인 결과의 원본
                return shelf.Kind == ShelfKind.Result ? Loc.T("NekoManga 번역이 아직 덜 끝났다냥")
                    : shelf.Busy ? Loc.T("안에 NekoManga 결과가 든 완료 작품이라 그대로 둔다냥")
                    : Loc.T("번역 중인 NekoManga 결과의 원본이라 그대로 둔다냥");
        }
        // 떠남: 원본은 NekoManga 판이 끝나서, 판을 모르는 완료 작품은 사용자가 보고, 그 밖은 쪽이 남는 판에 있어서
        if (shelf.Kind == ShelfKind.Waiting)
            return item.Action == ArtistAction.ToTraining
                ? Loc.T("NekoManga 번역이 끝나 무검열 원본은 학습 자료로 간다냥")
                : Loc.T("NekoManga 번역이 끝나 무검열 원본은 중복으로 간다냥");
        // owner로 이어진 원본 (지문 맞춤 없이 결과와 함께 떠남)
        if (item.Linked)
            return item.Action == ArtistAction.ToTraining
                ? Loc.T("이 판을 NekoManga로 번역한 결과가 끝나서 원본은 학습 자료로 간다냥")
                : Loc.T("이 판을 NekoManga로 번역한 결과가 끝나서 원본은 중복으로 간다냥");
        if (shelf is { Kind: ShelfKind.Done, ClassKnown: false } && item.Keeper != null)
            return Loc.F($"판을 모르는 완료 작품인데 '{item.Keeper.Name}'에 밀려난다냥 — 보고 골라 줘냥");
        var reason = Reason(item.AsPlanItem());
        return item.Action == ArtistAction.ToTraining ? reason + Loc.T(" · 무검열판과 짝이 되는 검열판이라 학습 자료로 간다냥") : reason;
    }

    /// <summary>작가 폴더 방식의 찾기 결과 한 줄 요약</summary>
    public static string Summary(ArtistPlan plan)
    {
        var items = plan.Groups.SelectMany(g => g.Items).ToList();
        int artists = plan.Groups.Select(g => g.Artist).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int Count(params ArtistAction[] actions) => items.Count(i => actions.Contains(i.Action));
        var found = Loc.F($"작가 {artists}명 · 완료로 {Count(ArtistAction.ToDone)}편 · 중복으로 {Count(ArtistAction.ToDuplicate)}편 · 학습으로 {Count(ArtistAction.ToTraining)}편 · 기다림 {plan.Waiting}편");
        int review = items.Count(i => i.Moves && i.NeedsReview);
        if (review > 0) found += Loc.F($" · 그 가운데 {review}편은 보고 골라야 해서 체크를 풀어 두었다냥");
        return plan.Skipped.Count > 0 ? found + Loc.F($" · 건너뛴 작품 {plan.Skipped.Count}편") : found;
    }
}
