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

        var groups = new List<DedupeGroup>();
        foreach (var members in Enumerable.Range(0, books.Count).GroupBy(Find).Where(g => g.Count() > 1).Select(g => g.ToList()))
        {
            ct.ThrowIfCancellationRequested();
            // 묶음 안에서는 색인이 안 고른 쌍도 직접 맞댐
            if (members.Count <= MaxGroupAllPairs)
                for (int i = 0; i < members.Count; i++)
                    for (int j = i + 1; j < members.Count; j++)
                        if (!relations.ContainsKey((members[i], members[j]))) Relate(members[i], members[j]);

            members.Sort((a, b) => Order(books[a], books[b]));
            var kept = new List<int>();
            var items = new List<PlanItem>();
            foreach (int x in members)
            {
                int holder = kept.FirstOrDefault(k => Holds(x, k), -1);
                if (holder >= 0)
                {
                    items.Add(new PlanItem(books[x].Book, PlanAction.Remove, books[holder].Book, relations[(x, holder)]));
                    continue;
                }
                // 남김: 가장 많이 겹친 남는 작품을 근거로 적어 둠 ("그 작품에 없는 쪽이 있어 남김")
                int nearest = kept.Where(k => relations.TryGetValue((x, k), out var m) && m.Matched > 0)
                                  .OrderByDescending(k => relations[(x, k)].Matched).FirstOrDefault(-1);
                items.Add(new PlanItem(books[x].Book, PlanAction.Keep, nearest >= 0 ? books[nearest].Book : null, nearest >= 0 ? relations[(x, nearest)] : null));
                kept.Add(x);
            }
            groups.Add(new DedupeGroup(items));
        }
        groups.Sort((a, b) => string.Compare(a.Items[0].Book.Path, b.Items[0].Book.Path, StringComparison.OrdinalIgnoreCase));
        return new DedupePlan(groups, skipped, prints.Count);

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
        int byClass = a.Book.Class.CompareTo(b.Book.Class);
        if (byClass != 0) return byClass;
        int byPages = b.Pages.Count.CompareTo(a.Pages.Count);
        if (byPages != 0) return byPages;
        int byArea = b.MedianArea.CompareTo(a.MedianArea);
        if (byArea != 0) return byArea;
        int byBytes = b.Book.Bytes.CompareTo(a.Book.Bytes);
        return byBytes != 0 ? byBytes : string.Compare(a.Book.Path, b.Book.Path, StringComparison.OrdinalIgnoreCase);
    }
}
