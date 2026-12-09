namespace NekoOrganize.Core.Library;

/// <summary>미리보기에 보일 쪽을 고름 (창은 고른 쪽의 그림만 읽어 보임)</summary>
/// <remarks>짝이 된 쪽만 보이면 "치울 작품에만 있는 쪽"이 안 보임 → 칸의 절반까지는 그 쪽들에 줌</remarks>
public static class PreviewPicker
{
    /// <summary>계획의 한 줄에서 보일 쪽을 고름</summary>
    /// <param name="item">계획의 줄</param>
    /// <param name="count">보일 칸 수</param>
    /// <returns>(이 작품의 쪽 번호, 짝이 된 Keeper의 쪽 번호. 짝이 없으면 -1), 쪽 차례대로</returns>
    public static IReadOnlyList<(int X, int Y)> Pick(PlanItem item, int count)
    {
        int pages = item.Book.Pages.Count;
        // 견준 작품이 없으면 (묶음에서 가장 우선인 작품) 앞쪽 몇 장만
        if (item.Keeper == null || item.Match is not { Pairs.Count: > 0 } match)
            return [.. Enumerable.Range(0, Math.Min(count, pages)).Select(i => (i, -1))];

        var paired = match.Pairs.Select(p => p.X).ToHashSet();
        var alone = Enumerable.Range(0, pages).Where(i => !paired.Contains(i)).Select(i => (X: i, Y: -1)).ToList();
        var lonely = Spread(alone, Math.Min(alone.Count, count / 2));
        var pairs = Spread(match.Pairs, count - lonely.Count);
        return [.. lonely.Concat(pairs).OrderBy(p => p.X)];
    }

    /// <summary>목록에서 n개를 고르게 뽑음 (처음과 끝을 넣고 사이를 같은 간격으로)</summary>
    private static List<(int X, int Y)> Spread(IReadOnlyList<(int X, int Y)> items, int n)
    {
        n = Math.Min(n, items.Count);
        var picked = new List<(int X, int Y)>(Math.Max(n, 0));
        for (int k = 0; k < n; k++) picked.Add(items[n == 1 ? 0 : k * (items.Count - 1) / (n - 1)]);
        return picked;
    }
}
