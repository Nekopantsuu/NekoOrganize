// 작가 폴더 계획: 작가마다 같은 작품을 묶고 완료로 갈 판·중복·학습으로 갈 판·기다릴 판을 정함
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>작가 폴더 방식의 계획을 만듦</summary>
public static class ArtistPlanner
{
    /// <summary>계획을 만듦 (작가 폴더마다 따로 묶음 — 다른 작가끼리는 맞대지 않음)</summary>
    /// <param name="shelf">작품·역할과 쪽 지문</param>
    /// <param name="minSharedPercent">떠날 판의 쪽 가운데 남는 판에 있어야 하는 비율 (%)</param>
    /// <param name="collectTraining">무검열·검열 짝을 학습으로 모을지 (끄면 중복으로)</param>
    /// <param name="compared">맞댄 쌍 수를 알림 (작가마다 끝난 수, 전체)</param>
    /// <param name="related">진단용: 맞대 볼 때마다 (X, Y, X를 Y에 맞댄 결과)를 알림</param>
    /// <returns>계획 (묶음은 첫 줄의 경로 순)</returns>
    public static ArtistPlan Plan(IReadOnlyList<(ShelfItem Item, BookPrint Print)> shelf, int minSharedPercent, bool collectTraining, CancellationToken ct = default,
        Action<int, int>? compared = null, Action<Book, Book, PairMatch>? related = null)
    {
        var groups = new List<ArtistGroup>();
        var skipped = new List<SkippedBook>();
        foreach (var artist in shelf.GroupBy(s => s.Item.Artist, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var members = artist.ToList();
            // 번역 중인 결과의 원본은 결과가 묶음에 못 들어도(쪽이 모자라 판정에서 빠짐) 옮기지 않음
            var translating = members.Where(m => m.Item is { Kind: ShelfKind.Result, Result: { State: NekoState.InProgress, SourcePath: not null } })
                .Select(m => m.Item.Result!.SourcePath!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            members = [.. members.Select(m => m.Item.Kind != ShelfKind.Result && !m.Item.Busy && translating.Contains(m.Item.Book.Path) ? (m.Item with { Busy = true }, m.Print) : m)];
            var byPrint = new Dictionary<BookPrint, ShelfItem>(ReferenceEqualityComparer.Instance);
            foreach (var m in members) byPrint[m.Print] = m.Item;
            // 결과와 그 원본은 그림과 상관없이 한 작품
            var links = members.Where(m => m.Item.Result?.SourcePath != null)
                .Select(m => (Result: m.Item, Source: members.FirstOrDefault(s => s.Item.Kind != ShelfKind.Result && string.Equals(s.Item.Book.Path, m.Item.Result!.SourcePath, StringComparison.OrdinalIgnoreCase)).Item))
                .Where(l => l.Source != null).Select(l => (l.Result.Book, l.Source!.Book)).ToList();
            var c = DedupePlanner.Cluster([.. members.Select(m => m.Print)], minSharedPercent, links, ct, compared, related);
            skipped.AddRange(c.Skipped);
            foreach (var group in c.Groups)
            {
                var inGroup = group.Select(i => (Item: byPrint[c.Books[i]], Print: c.Books[i])).ToList();
                var items = Decide(inGroup, (x, y) => c.Holds(group[x], group[y]), (x, y) => c.Relations.TryGetValue((group[x], group[y]), out var m) ? m : null, collectTraining);
                groups.Add(new ArtistGroup(artist.Key, items, PairsOf(items, inGroup, (x, y) => c.Relations.TryGetValue((group[x], group[y]), out var m) ? m : null)));
            }
        }
        groups.Sort((a, b) => string.Compare(a.Items[0].Item.Book.Path, b.Items[0].Item.Book.Path, StringComparison.OrdinalIgnoreCase));
        return new ArtistPlan(groups, skipped, shelf.Count);
    }

    /// <summary>판의 차례 칸: 0 무검열 번역 · 1 번역 · 2 미번역 (작을수록 남음)</summary>
    internal static int Tier(ShelfItem item) => item.Book.Class switch
    {
        BookClass.UncensoredTranslated => 0,
        BookClass.Translated => 1,
        _ => 2,
    };

    /// <summary>묶음 안의 차례: 판 칸 → (무검열 번역 칸에서만) NekoManga 판 먼저 → 판을 모르는 완료 작품 다음 → 일본어가 아닌 언어의 미번역 판 다음 → 쪽수·넓이·용량 → 이미 완료에 있는 판 먼저 → 경로</summary>
    /// <returns>a가 앞이면 음수</returns>
    internal static int Order((ShelfItem Item, BookPrint Print) a, (ShelfItem Item, BookPrint Print) b)
    {
        int byTier = Tier(a.Item).CompareTo(Tier(b.Item));
        if (byTier != 0) return byTier;
        // NekoManga 판 먼저는 무검열 번역 칸에서만 (그 밖의 칸은 쪽수·넓이·용량 차례)
        int byNeko = Tier(a.Item) == 0 ? b.Item.Neko.CompareTo(a.Item.Neko) : 0;
        if (byNeko != 0) return byNeko;
        int byUnknown = UnknownDone(b.Item).CompareTo(UnknownDone(a.Item));
        if (byUnknown != 0) return byUnknown;
        // 같은 칸이면 일본어(또는 언어를 모르는) 판이 다른 언어의 판보다 앞 (번역 = 한국어는 칸이 이미 앞)
        int byLanguage = a.Item.OtherLanguage.CompareTo(b.Item.OtherLanguage);
        if (byLanguage != 0) return byLanguage;
        int bySize = DedupePlanner.OrderWithoutPath(a.Print, b.Print);
        if (bySize != 0) return bySize;
        // 같은 판이면 완료의 것을 남김 (자리만 바꾸지 않게)
        int byDone = (b.Item.Kind == ShelfKind.Done).CompareTo(a.Item.Kind == ShelfKind.Done);
        return byDone != 0 ? byDone : string.Compare(a.Item.Book.Path, b.Item.Book.Path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>한 묶음의 줄들을 정함</summary>
    /// <param name="members">묶음의 작품과 지문 (번호가 holds·relation의 번호)</param>
    /// <param name="holds">x의 쪽이 y 안에 들어 있는지</param>
    /// <param name="relation">x를 y에 맞댄 결과 (맞댄 적 없으면 null)</param>
    /// <param name="collectTraining">무검열·검열 짝을 학습으로 모을지</param>
    /// <returns>줄 (후보의 차례 → 기다림 → 번역 중 → 옮기지 않는 판)</returns>
    internal static IReadOnlyList<ArtistPlanItem> Decide(IReadOnlyList<(ShelfItem Item, BookPrint Print)> members, Func<int, int, bool> holds, Func<int, int, PairMatch?> relation, bool collectTraining)
    {
        var all = Enumerable.Range(0, members.Count).ToList();
        var inProgress = all.Where(i => members[i].Item is { Kind: ShelfKind.Result, Result.State: NekoState.InProgress }).ToList();
        // 옮기지 않는 판: 안에 결과가 든 완료 작품, 번역 중인 결과의 원본
        var busy = all.Where(i => members[i].Item.Busy
            || members[i].Item.Kind != ShelfKind.Result && inProgress.Any(p => string.Equals(members[p].Item.Result!.SourcePath, members[i].Item.Book.Path, StringComparison.OrdinalIgnoreCase))).ToHashSet();
        var candidates = all.Where(i => !busy.Contains(i) && (members[i].Item.Kind is ShelfKind.Done or ShelfKind.Copy
                                        || members[i].Item is { Kind: ShelfKind.Result, Result.State: not NekoState.InProgress })).ToList();
        var waiting = all.Where(i => members[i].Item.Kind == ShelfKind.Waiting).ToList();
        candidates.Sort((a, b) => Order(members[a], members[b]));

        // 학습 자격: 기다리는 무검열 판과 검열판이 같이 있는 묶음 (검열판이 지난 실행에 먼저 학습으로 갔어도 — 짝이 실행 사이에 갈리지 않게)
        bool training = collectTraining && waiting.Count > 0 && (all.Any(i => Censored(members[i].Item)) || waiting.Any(w => members[w].Item.Paired));
        var items = new List<ArtistPlanItem>();
        var kept = new List<int>();
        foreach (int x in candidates)
        {
            var item = members[x].Item;
            int holder = kept.FirstOrDefault(k => holds(x, k), -1);
            // 지문으로 안 맞아도 남는 끝난 결과의 원본이면 그 결과와 함께 떠남 (둘 다 완료로 가면 같은 이름이라 매번 실패)
            int source = holder < 0 ? kept.FirstOrDefault(k => SourceOf(members[k].Item, item), -1) : -1;
            if (holder >= 0 || source >= 0)
            {
                // 떠남: 판을 모르는 완료 작품이 떠나거나, 그것 또는 원본 없는 결과 때문에 떠나면 사용자가 보고 고름
                var by = members[holder >= 0 ? holder : source].Item;
                items.Add(new ArtistPlanItem(item, LeaveTo(item), by.Book, relation(x, holder >= 0 ? holder : source),
                    Review: UnknownDone(item) || UnknownDone(by) || by.Result?.State == NekoState.NoSource, Linked: source >= 0));
                continue;
            }
            kept.Add(x);
            items.Add(item.Kind == ShelfKind.Done
                ? new ArtistPlanItem(item, ArtistAction.StayDone, null, null)
                : new ArtistPlanItem(item, ArtistAction.ToDone, null, null, Review: item.Result?.State == NekoState.NoSource));
        }

        // 기다림: 남는 끝난 무검열 번역 NekoManga 판이 제 번역(owner가 가리킴)이거나 이 판의 쪽을 담고 있을 때만 놓아 줌
        // (같은 묶음의 다른 화의 번역으로는 안 놓음, 원본 없는 결과·검열판의 결과로도 안 놓음, 제 번역이 도는 원본은 안 놓음)
        var nekos = kept.Where(k => members[k].Item.Book.Class == BookClass.UncensoredTranslated
            && members[k].Item is { Kind: ShelfKind.Result, Result.State: NekoState.Finished } or { Kind: ShelfKind.Done, Neko: true }).ToList();
        foreach (int w in waiting)
        {
            int neko = busy.Contains(w) ? -1 : nekos.FirstOrDefault(k => SourceOf(members[k].Item, members[w].Item), -1);
            if (neko < 0 && !busy.Contains(w)) neko = nekos.FirstOrDefault(k => holds(w, k), -1);
            items.Add(neko >= 0
                ? new ArtistPlanItem(members[w].Item, LeaveTo(members[w].Item), members[neko].Item.Book, relation(w, neko), Linked: SourceOf(members[neko].Item, members[w].Item))
                : new ArtistPlanItem(members[w].Item, ArtistAction.Wait, null, null));
        }
        foreach (int p in inProgress) items.Add(new ArtistPlanItem(members[p].Item, ArtistAction.InProgress, null, null));
        foreach (int b in all.Where(i => busy.Contains(i) && members[i].Item.Kind != ShelfKind.Waiting))
            items.Add(new ArtistPlanItem(members[b].Item, ArtistAction.InProgress, null, null));
        return items;

        // 떠나는 판이 갈 곳: 학습 묶음의 검열판·무검열판은 학습, 그 밖은 중복
        ArtistAction LeaveTo(ShelfItem item) =>
            training && (Censored(item) || item.Kind == ShelfKind.Waiting) ? ArtistAction.ToTraining : ArtistAction.ToDuplicate;
    }

    /// <summary>학습 묶음의 검열판 × 기다리는 무검열판 짝 (맞댄 결과가 있고 짝 쪽이 있는 것만)</summary>
    /// <param name="items">Decide의 줄</param>
    /// <param name="members">묶음의 작품 (relation의 번호)</param>
    /// <param name="relation">x를 y에 맞댄 결과</param>
    /// <returns>짝 (Items 번호)</returns>
    private static IReadOnlyList<ArtistPair> PairsOf(IReadOnlyList<ArtistPlanItem> items, IReadOnlyList<(ShelfItem Item, BookPrint Print)> members, Func<int, int, PairMatch?> relation)
    {
        if (!items.Any(i => i.Action == ArtistAction.ToTraining)) return [];
        int MemberOf(ArtistPlanItem i) => Enumerable.Range(0, members.Count).First(m => ReferenceEquals(members[m].Item, i.Item));
        var pairs = new List<ArtistPair>();
        for (int c = 0; c < items.Count; c++)
        {
            if (!Censored(items[c].Item)) continue;
            for (int u = 0; u < items.Count; u++)
                if (items[u].Item.Kind == ShelfKind.Waiting && relation(MemberOf(items[c]), MemberOf(items[u])) is { Matched: > 0 } match)
                    pairs.Add(new ArtistPair(c, u, match, DistancesOf(match, members[MemberOf(items[c])].Print, members[MemberOf(items[u])].Print)));
        }
        return pairs;
    }

    /// <summary>짝 지은 쪽마다의 지문 거리 (소수 넷째 자리, 못 읽은 쪽은 null)</summary>
    private static IReadOnlyList<double?> DistancesOf(PairMatch match, BookPrint censored, BookPrint uncensored) =>
        [.. match.Pairs.Select(p => censored.Pages[p.X] is { } a && uncensored.Pages[p.Y] is { } b ? Math.Round(PageHash.Distance(a, b), 4) : (double?)null)];

    /// <summary>검열판인지 (받은 판·완료 작품 가운데 판이 무검열이 아닌 것)</summary>
    private static bool Censored(ShelfItem item) =>
        item.Kind is ShelfKind.Copy or ShelfKind.Done && !BookClasses.IsUncensored(item.Book.Class);

    /// <summary>item이 끝난 NekoManga 결과 result의 원본인지 (owner가 가리키는 폴더)</summary>
    private static bool SourceOf(ShelfItem result, ShelfItem item) =>
        result is { Kind: ShelfKind.Result, Result: { State: NekoState.Finished, SourcePath: { } source } }
        && string.Equals(source, item.Book.Path, StringComparison.OrdinalIgnoreCase);

    /// <summary>판을 모르는 완료 작품인지</summary>
    private static bool UnknownDone(ShelfItem item) => item is { Kind: ShelfKind.Done, ClassKnown: false };
}
