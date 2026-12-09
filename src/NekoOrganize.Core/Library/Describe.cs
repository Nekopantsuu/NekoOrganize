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
}
