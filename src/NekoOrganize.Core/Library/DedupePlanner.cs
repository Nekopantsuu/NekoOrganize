using System.Collections.Concurrent;
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>쪽 지문으로 같은 그림을 가진 작품을 묶고 남길 것·치울 것을 정함</summary>
/// <remarks>
/// 규칙: 묶음을 우선순위 차례로 세우고 앞에서부터 봄 → 이미 남기기로 한 작품 가운데 이 작품의 쪽을 담은 것이 있으면 치움, 없으면 남김.
/// 그래서 치우는 작품은 늘 "분류가 같거나 더 높은, 남는 작품" 안에 제 쪽이 들어 있음.
/// 묶음 안의 쌍은 전부 직접 맞댐 (A=B, B=C라고 A=C로 넘겨짚지 않음)
/// </remarks>
public static class DedupePlanner
{
    /// <summary>묶음이 이보다 크면 색인이 고른 쌍만 맞댐 (모든 쌍을 맞대면 너무 오래 걸림)</summary>
    public const int MaxGroupAllPairs = 50;
    /// <summary>치울 작품에만 있는 쪽이 이보다 많으면 사용자가 보고 고르게 함 (체크를 풀어 둠)</summary>
    public const int ReviewAbove = 3;

    /// <summary>계획을 만듦</summary>
    /// <param name="prints">작품과 쪽 지문</param>
    /// <param name="minSharedPercent">치울 작품의 쪽 가운데 남길 작품에 있어야 하는 비율 (%)</param>
    /// <param name="compared">맞댄 쌍 수를 알림 (끝난 수, 전체)</param>
    /// <param name="related">진단용: 맞대 볼 때마다 (X, Y, X를 Y에 맞댄 결과)를 알림. 여러 스레드에서 불림</param>
    /// <returns>계획 (입력의 차례와 무관하게 같은 결과)</returns>
    public static DedupePlan Plan(IReadOnlyList<BookPrint> prints, int minSharedPercent, CancellationToken ct = default,
        Action<int, int>? compared = null, Action<Book, Book, PairMatch>? related = null)
    {
        var c = Cluster(prints, minSharedPercent, null, ct, compared, related);
        var groups = new List<DedupeGroup>();
        foreach (var group in c.Groups.Where(g => g.Count > 1))
        {
            var members = group.ToList();
            members.Sort((a, b) => Order(c.Books[a], c.Books[b]));
            var kept = new List<int>();
            var items = new List<PlanItem>();
            foreach (int x in members)
            {
                int holder = kept.FirstOrDefault(k => c.Holds(x, k), -1);
                if (holder >= 0)
                {
                    items.Add(new PlanItem(c.Books[x].Book, PlanAction.Remove, c.Books[holder].Book, c.Relations[(x, holder)]));
                    continue;
                }
                // 남김: 가장 많이 겹친 남는 작품을 근거로 적어 둠 ("그 작품에 없는 쪽이 있어 남김")
                int nearest = kept.Where(k => c.Relations.TryGetValue((x, k), out var m) && m.Matched > 0)
                                  .OrderByDescending(k => c.Relations[(x, k)].Matched).FirstOrDefault(-1);
                items.Add(new PlanItem(c.Books[x].Book, PlanAction.Keep, nearest >= 0 ? c.Books[nearest].Book : null, nearest >= 0 ? c.Relations[(x, nearest)] : null));
                kept.Add(x);
            }
            groups.Add(new DedupeGroup(items));
        }
        groups.Sort((a, b) => string.Compare(a.Items[0].Book.Path, b.Items[0].Book.Path, StringComparison.OrdinalIgnoreCase));
        return new DedupePlan(groups, c.Skipped, prints.Count);
    }


    /// <summary>판정할 작품을 고르고 같은 그림을 가진 작품끼리 묶음 (남길 것·치울 것은 안 정함)</summary>
    /// <param name="prints">작품과 쪽 지문</param>
    /// <param name="minSharedPercent">치울 작품의 쪽 가운데 남길 작품에 있어야 하는 비율 (%)</param>
    /// <param name="links">그림과 상관없이 같은 묶음으로 이을 작품 쌍 (둘 다 판정 대상일 때만, 서로 맞대 둠)</param>
    /// <param name="compared">맞댄 쌍 수를 알림 (끝난 수, 전체)</param>
    /// <param name="related">진단용: 맞대 볼 때마다 (X, Y, X를 Y에 맞댄 결과)를 알림. 여러 스레드에서 불림</param>
    /// <returns>판정 대상 작품(경로 순)·건너뛴 작품·묶음(혼자인 작품도 하나짜리 묶음)·맞댄 결과</returns>
    internal static Clusters Cluster(IReadOnlyList<BookPrint> prints, int minSharedPercent, IReadOnlyCollection<(Book A, Book B)>? links = null,
        CancellationToken ct = default, Action<int, int>? compared = null, Action<Book, Book, PairMatch>? related = null)
    {
        ct.ThrowIfCancellationRequested();
        var skipped = new List<SkippedBook>();
        var books = new List<BookPrint>();
        foreach (var print in prints.OrderBy(p => p.Book.Path, StringComparer.OrdinalIgnoreCase))
        {
            // 못 읽은 쪽이 있거나 그림 쪽이 모자란 작품은 판정에서 뺌
            if (!print.Readable || print.Book.HasUnreadablePages) skipped.Add(new SkippedBook(print.Book, SkipReason.UnreadablePages));
            else if (print.PicturePages < BookMatcher.MinEvidencePages) skipped.Add(new SkippedBook(print.Book, SkipReason.TooFewPages));
            else books.Add(print);
        }

        var pages = books.Select(b => (IReadOnlyList<PageHash>)[.. b.Pages.Select(p => p!)]).ToList();
        var index = new HashIndex();
        for (int b = 0; b < books.Count; b++)
            foreach (var page in pages[b]) index.Add(b, page);
        var candidates = index.Candidates(b => books[b].PicturePages);

        // 후보 쌍을 양쪽으로 맞댐 (X를 Y에, Y를 X에)
        var relations = new ConcurrentDictionary<(int X, int Y), PairMatch>();
        int done = 0;
        Parallel.ForEach(candidates, new ParallelOptions { CancellationToken = ct }, pair =>
        {
            Relate(pair.A, pair.B);
            compared?.Invoke(Interlocked.Increment(ref done), candidates.Count);
        });

        // 한쪽이 다른 쪽에 들어 있는 쌍끼리 이어 묶음을 만듦
        var parent = Enumerable.Range(0, books.Count).ToArray();
        foreach (var (a, b) in candidates)
            if (Holds(a, b) || Holds(b, a)) parent[Find(a)] = Find(b);
        // 이을 쌍은 그림과 상관없이 같은 묶음 (둘 다 판정 대상일 때만)
        foreach (var (a, b) in links ?? [])
        {
            int x = IndexOf(a), y = IndexOf(b);
            if (x < 0 || y < 0 || x == y) continue;
            if (!relations.ContainsKey((x, y))) Relate(x, y);
            parent[Find(x)] = Find(y);
        }

        var groups = new List<IReadOnlyList<int>>();
        foreach (var members in Enumerable.Range(0, books.Count).GroupBy(Find).Select(g => g.ToList()))
        {
            ct.ThrowIfCancellationRequested();
            // 묶음 안에서는 색인이 안 고른 쌍도 직접 맞댐
            if (members.Count > 1 && members.Count <= MaxGroupAllPairs)
                for (int i = 0; i < members.Count; i++)
                    for (int j = i + 1; j < members.Count; j++)
                        if (!relations.ContainsKey((members[i], members[j]))) Relate(members[i], members[j]);
            groups.Add(members);
        }
        return new Clusters(books, skipped, groups, relations, minSharedPercent);

        // a·b를 양쪽으로 맞대 적어 둠
        void Relate(int a, int b)
        {
            var forth = relations[(a, b)] = BookMatcher.Align(pages[a], pages[b]);
            var back = relations[(b, a)] = BookMatcher.Align(pages[b], pages[a]);
            related?.Invoke(books[a].Book, books[b].Book, forth);
            related?.Invoke(books[b].Book, books[a].Book, back);
        }

        // x의 쪽이 y 안에 들어 있는지 (맞댄 적 없으면 아님)
        bool Holds(int x, int y) =>
            relations.TryGetValue((x, y), out var m) && BookMatcher.Contains(m, pages[x].Count, books[x].PicturePages, minSharedPercent);

        // 판정 대상 가운데 그 작품의 번호 (경로로 견줌, 없으면 -1)
        int IndexOf(Book book) => books.FindIndex(p => string.Equals(p.Book.Path, book.Path, StringComparison.OrdinalIgnoreCase));

        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
    }

    /// <summary>묶음 안의 차례: 분류 우선순위 → 쪽수 많은 순 → 쪽 넓이 큰 순 → 용량 큰 순 → 경로 순</summary>
    /// <returns>a가 앞이면 음수</returns>
    internal static int Order(BookPrint a, BookPrint b)
    {
        int bySize = OrderWithoutPath(a, b);
        return bySize != 0 ? bySize : string.Compare(a.Book.Path, b.Book.Path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>묶음 안의 차례에서 경로를 뺀 것: 분류 우선순위 → 쪽수 많은 순 → 쪽 넓이 큰 순 → 용량 큰 순</summary>
    /// <returns>a가 앞이면 음수, 다 같으면 0</returns>
    internal static int OrderWithoutPath(BookPrint a, BookPrint b)
    {
        int byClass = a.Book.Class.CompareTo(b.Book.Class);
        if (byClass != 0) return byClass;
        int byPages = b.Pages.Count.CompareTo(a.Pages.Count);
        if (byPages != 0) return byPages;
        int byArea = b.MedianArea.CompareTo(a.MedianArea);
        if (byArea != 0) return byArea;
        return b.Book.Bytes.CompareTo(a.Book.Bytes);
    }
}


/// <summary>묶기의 결과: 판정 대상 작품·건너뛴 작품·묶음·맞댄 결과</summary>
/// <param name="Books">판정 대상 작품 (경로 순 — 묶음·맞댄 결과의 번호가 이 차례)</param>
/// <param name="Skipped">판정하지 않은 작품</param>
/// <param name="Groups">묶음 (판정 대상 작품마다 정확히 한 묶음, 혼자인 작품도 하나짜리 묶음)</param>
/// <param name="Relations">맞댄 결과 ((X, Y) = X를 Y에 맞댄 것)</param>
/// <param name="MinSharedPercent">포함 판정의 비율 (%)</param>
internal sealed record Clusters(IReadOnlyList<BookPrint> Books, IReadOnlyList<SkippedBook> Skipped, IReadOnlyList<IReadOnlyList<int>> Groups,
    IReadOnlyDictionary<(int X, int Y), PairMatch> Relations, int MinSharedPercent)
{
    /// <summary>x의 쪽이 y 안에 들어 있는지 (맞댄 적 없으면 아님)</summary>
    public bool Holds(int x, int y) =>
        Relations.TryGetValue((x, y), out var m) && BookMatcher.Contains(m, Books[x].Pages.Count, Books[x].PicturePages, MinSharedPercent);
}
