using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.HashTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>DedupePlanner — 같은 그림을 가진 작품 묶음에서 남길 것·치울 것을 정한다. 지문은 손으로 만든다(그림·파일 없음).
/// 규칙: 치우는 작품은 늘 "분류가 같거나 더 높은, 남는 작품" 안에 제 쪽이 들어 있어야 한다.</summary>
public class DedupePlannerTests
{
    private static BookPrint Print(string name, BookClass c, List<PageHash> pages, long bytesPerPage = 1000) =>
        new(new Book($@"R:\lib\{name}", @"R:\lib", c, null, null, [.. pages.Select((_, i) => new BookPage($"{i + 1:000}.jpg", bytesPerPage, 0))]), [.. pages]);

    private static DedupePlan Plan(params BookPrint[] prints) => DedupePlanner.Plan(prints, 90);

    /// <summary>묶음을 "이름:남김" / "이름:치움→근거" 꼴로 적는다.</summary>
    private static string[] Show(DedupeGroup g) =>
        [.. g.Items.Select(i => i.Action == PlanAction.Keep ? $"{i.Book.Name}:남김" : $"{i.Book.Name}:치움→{i.Keeper!.Name}")];

    public static IEnumerable<object[]> ClassPairs() =>
        from hi in BookClasses.All from lo in BookClasses.All where hi < lo select new object[] { hi, lo };

    [Theory]
    [MemberData(nameof(ClassPairs))]
    public void SamePictures_TheHigherClassStays_TheLowerIsRemoved(BookClass hi, BookClass lo)
    {
        // 무검열 번역완료 > 무검열 > 번역완료 > 미번역 — 여섯 쌍 전부, 넣는 차례와 무관하게
        var better = Print("좋은 판", hi, Pictures(1..13));
        var worse = Print("나쁜 판", lo, [.. Enumerable.Range(1, 12).Select(id => Picture(id, edit: 4))]);

        foreach (var plan in new[] { Plan(better, worse), Plan(worse, better) })
        {
            var group = Assert.Single(plan.Groups);
            Assert.Equal(["좋은 판:남김", "나쁜 판:치움→좋은 판"], Show(group));
            Assert.Equal(12, group.Items[1].Match!.Matched);
            Assert.Equal(["나쁜 판"], plan.Removals.Select(i => i.Book.Name));
            Assert.Equal(2, plan.BookCount);
        }
    }

    [Fact]
    public void HigherClassWithFewerPages_DoesNotRemoveTheFullerBook()
    {
        // 무검열 번역본이 20쪽뿐이고 원본이 26쪽이면 원본의 6쪽은 어디에도 없다 — 둘 다 남긴다
        var partial = Print("무검열 번역 20쪽", BookClass.UncensoredTranslated, Pictures(1..21));
        var full = Print("원본 26쪽", BookClass.Raw, Pictures(1..27));

        var group = Assert.Single(Plan(full, partial).Groups);

        Assert.Equal(["무검열 번역 20쪽:남김", "원본 26쪽:남김"], Show(group));
        var kept = group.Items[1];
        Assert.Equal("무검열 번역 20쪽", kept.Keeper!.Name);   // 왜 남겼는지: 이 작품과 20쪽만 겹친다
        Assert.Equal(20, kept.Match!.Matched);
        Assert.Null(group.Items[0].Keeper);
        Assert.Empty(Plan(full, partial).Removals);
    }

    [Fact]
    public void LowerClassWithAnExtraCreditPage_IsStillRemoved()
    {
        // 번역본에만 있는 식자 크레딧 한 쪽: 27쪽 가운데 26쪽(96%)이 무검열본에 있다
        var uncensored = Print("무검열", BookClass.Uncensored, Pictures(1..27));
        var translated = Print("번역", BookClass.Translated, [Picture(900), .. Pictures(1..27)]);

        var group = Assert.Single(Plan(translated, uncensored).Groups);

        Assert.Equal(["무검열:남김", "번역:치움→무검열"], Show(group));
        Assert.Equal(26, group.Items[1].Match!.Matched);
    }

    [Fact]
    public void ChapterInsideAVolume_IsRemoved_OnlyWhenTheVolumeRanksAtLeastAsHigh()
    {
        var volume = Pictures(1..41);
        var chapter = Pictures(11..21);

        var higherVolume = Assert.Single(Plan(Print("단행본", BookClass.Uncensored, volume), Print("1화", BookClass.Raw, chapter)).Groups);
        var sameClass = Assert.Single(Plan(Print("단행본", BookClass.Raw, volume), Print("1화", BookClass.Raw, chapter)).Groups);
        var higherChapter = Assert.Single(Plan(Print("단행본", BookClass.Raw, volume), Print("1화", BookClass.Uncensored, chapter)).Groups);

        Assert.Equal(["단행본:남김", "1화:치움→단행본"], Show(higherVolume));
        Assert.Equal(["단행본:남김", "1화:치움→단행본"], Show(sameClass));
        Assert.Equal(["1화:남김", "단행본:남김"], Show(higherChapter));   // 단행본의 나머지 30쪽은 1화에 없다
    }

    [Fact]
    public void BlankPages_DoNotStandInForMissingPictures()
    {
        // 그림 다섯 장 가운데 석 장만 겹치고 나머지는 백지끼리 맞는 두 작품: 백지 덕에 28/30이 되어도 치우지 않는다
        var better = Print("좋은 판", BookClass.UncensoredTranslated, [Picture(91), .. Enumerable.Repeat(Blank(), 30), Picture(2), Picture(3), Picture(4), Picture(95)]);
        var worse = Print("나쁜 판", BookClass.Raw, [Picture(1), .. Enumerable.Repeat(Blank(), 25), Picture(2), Picture(3), Picture(4), Picture(5)]);

        var plan = Plan(better, worse);

        Assert.Empty(plan.Removals);
    }

    [Fact]
    public void RemovalMissingSeveralPagesFromItsKeeper_IsMarkedForReview()
    {
        var keeper = Print("남길 판", BookClass.Uncensored, Pictures(1..37));   // 36쪽
        var removal = Print("치울 판", BookClass.Raw, Pictures(1..41));          // 40쪽 가운데 36쪽(90%)이 남길 판에 있다

        var item = Assert.Single(Plan(keeper, removal).Removals);

        Assert.Equal((4, true), (item.OnlyHere, item.NeedsReview));
    }

    [Fact]
    public void SameClass_KeepsTheOneWithMorePages()
    {
        var shorter = Print("a 짧은 판", BookClass.Raw, Pictures(1..13));
        var longer = Print("b 긴 판", BookClass.Raw, Pictures(1..14));

        Assert.Equal(["b 긴 판:남김", "a 짧은 판:치움→b 긴 판"], Show(Assert.Single(Plan(shorter, longer).Groups)));
    }

    [Fact]
    public void SameClassAndPages_KeepsTheBiggerPictures()
    {
        var small = Print("a 작은 판", BookClass.Raw, [.. Pictures(1..13).Select(p => Sized(p, 800, 1130))]);
        var large = Print("b 큰 판", BookClass.Raw, [.. Pictures(1..13).Select(p => Sized(p, 1600, 2260))]);

        Assert.Equal(["b 큰 판:남김", "a 작은 판:치움→b 큰 판"], Show(Assert.Single(Plan(small, large).Groups)));
    }

    [Fact]
    public void SameClassPagesAndSize_KeepsTheBiggerFiles_ThenTheFirstPath()
    {
        var light = Print("a 가벼운 판", BookClass.Raw, Pictures(1..13), bytesPerPage: 1000);
        var heavy = Print("b 무거운 판", BookClass.Raw, Pictures(1..13), bytesPerPage: 3000);
        var twin = Print("c 쌍둥이", BookClass.Raw, Pictures(1..13), bytesPerPage: 3000);

        Assert.Equal(["b 무거운 판:남김", "a 가벼운 판:치움→b 무거운 판"], Show(Assert.Single(Plan(light, heavy).Groups)));
        Assert.Equal(["b 무거운 판:남김", "c 쌍둥이:치움→b 무거운 판"], Show(Assert.Single(Plan(twin, heavy).Groups)));   // 다 같으면 경로가 앞선 쪽
    }

    [Fact]
    public void ThreeVersions_OnlyTheBestStays_AndTheRemovedOnesPointAtIt()
    {
        var best = Print("무검열 번역", BookClass.UncensoredTranslated, Pictures(1..13));
        var middle = Print("무검열", BookClass.Uncensored, Pictures(1..13));
        var raw = Print("원본", BookClass.Raw, Pictures(1..13));

        var group = Assert.Single(Plan(raw, best, middle).Groups);

        // 근거는 늘 남는 작품이다 — 치워질 '무검열'을 근거로 '원본'을 치우지 않는다
        Assert.Equal(["무검열 번역:남김", "무검열:치움→무검열 번역", "원본:치움→무검열 번역"], Show(group));
    }

    [Fact]
    public void NoGuessingThroughAMiddleBook()
    {
        // A~B, B~C지만 A와 C는 문턱을 넘게 다르다: C(원본)는 B(무검열) 안에 있지만 B는 치워진다 — "B가 A에 있으니 C도 A에 있겠지"로 C를 치우지 않는다
        List<PageHash> b = Pictures(1..13);
        List<PageHash> a = [.. Enumerable.Range(1, 12).Select(id => Picture(id, edit: 1, cells: 46, half: 1))];   // 위쪽 절반을 고친 판
        List<PageHash> c = [.. Enumerable.Range(1, 12).Select(id => Picture(id, edit: 2, cells: 46, half: 2))];   // 아래쪽 절반을 고친 판
        Assert.All(Enumerable.Range(0, 12), i => Assert.True(PageHash.Same(a[i], b[i]) && PageHash.Same(b[i], c[i]), $"전제: {i}쪽이 가운데 판과 같다"));
        Assert.All(Enumerable.Range(0, 12), i => Assert.False(PageHash.Same(a[i], c[i]), $"전제: {i}쪽의 두 끝 판은 다르다"));

        var plan = Plan(Print("A 무검열 번역", BookClass.UncensoredTranslated, a), Print("B 무검열", BookClass.Uncensored, b), Print("C 원본", BookClass.Raw, c));

        var group = Assert.Single(plan.Groups);
        Assert.Equal(["A 무검열 번역:남김", "B 무검열:치움→A 무검열 번역", "C 원본:남김"], Show(group));
    }

    [Fact]
    public void PartialOverlapEachWay_IsNotAGroup()
    {
        // 서로 절반씩만 겹치는 두 작품은 어느 쪽도 다른 쪽에 들어 있지 않다
        var plan = Plan(Print("앞 권", BookClass.Raw, Pictures(1..21)), Print("뒤 권", BookClass.UncensoredTranslated, Pictures(11..31)));

        Assert.Empty(plan.Groups);
    }

    [Fact]
    public void UnrelatedBooks_AreNotInThePlan()
    {
        var plan = Plan(Print("a", BookClass.Raw, Pictures(1..13)), Print("b", BookClass.Raw, Pictures(100..112)), Print("c", BookClass.Uncensored, Pictures(200..212)));

        Assert.Empty(plan.Groups);
        Assert.Empty(plan.Skipped);
        Assert.Equal(3, plan.BookCount);
    }

    [Fact]
    public void BookWithAPageThatCouldNotBeRead_IsSkipped_AndJudgesNothing()
    {
        // 못 읽은 쪽이 있으면 그 작품이 무엇을 담았는지 모른다 — 치우지도 않고, 다른 작품을 치우는 근거로도 안 쓴다
        var pages = Pictures(1..13);
        var broken = new BookPrint(Print("못 읽은 판", BookClass.UncensoredTranslated, pages).Book, [.. pages.Take(11), null]);
        var raw = Print("원본", BookClass.Raw, pages);

        var plan = DedupePlanner.Plan([broken, raw], 90);

        Assert.Empty(plan.Groups);
        var skipped = Assert.Single(plan.Skipped);
        Assert.Equal(("못 읽은 판", SkipReason.UnreadablePages), (skipped.Book.Name, skipped.Reason));
    }

    [Fact]
    public void BookWithTooFewPicturePages_IsSkipped()
    {
        // 그림 쪽이 두 장뿐이면 같은 작품이라는 증거가 모자라다
        List<PageHash> thin = [Picture(1), Blank(), Picture(2), Blank()];

        var plan = Plan(Print("얇은 판 1", BookClass.Raw, thin), Print("얇은 판 2", BookClass.Uncensored, thin));

        Assert.Empty(plan.Groups);
        Assert.Equal([SkipReason.TooFewPages, SkipReason.TooFewPages], plan.Skipped.Select(s => s.Reason));
        Assert.Equal(["얇은 판 1", "얇은 판 2"], plan.Skipped.Select(s => s.Book.Name));
    }

    [Fact]
    public void InputOrder_DoesNotChangeThePlan()
    {
        BookPrint[] prints =
        [
            Print("가 무검열 번역", BookClass.UncensoredTranslated, Pictures(1..13)), Print("가 원본", BookClass.Raw, Pictures(1..13)),
            Print("나 번역", BookClass.Translated, Pictures(50..70)), Print("나 무검열", BookClass.Uncensored, Pictures(50..70)), Print("나 원본", BookClass.Raw, Pictures(50..70)),
            Print("다 혼자", BookClass.Raw, Pictures(200..215)),
        ];
        string[] expected = ["가 무검열 번역:남김|가 원본:치움→가 무검열 번역", "나 무검열:남김|나 번역:치움→나 무검열|나 원본:치움→나 무검열"];

        var rnd = new Random(3);
        for (int round = 0; round < 6; round++)
        {
            var shuffled = prints.OrderBy(_ => rnd.Next()).ToArray();
            Assert.Equal(expected, DedupePlanner.Plan(shuffled, 90).Groups.Select(g => string.Join("|", Show(g))));
        }
    }

    [Fact]
    public void MinSharedPercent_DecidesHowManyExtraPagesAreForgiven()
    {
        // 치울 작품 20쪽 가운데 17쪽(85%)만 남길 작품에 있다
        var keeper = Print("무검열", BookClass.Uncensored, Pictures(1..18));
        var other = Print("번역", BookClass.Translated, [.. Pictures(1..18), .. Pictures(700..703)]);

        Assert.Empty(DedupePlanner.Plan([keeper, other], 90).Removals);
        Assert.Equal(["번역"], DedupePlanner.Plan([keeper, other], 85).Removals.Select(i => i.Book.Name));
    }

    [Fact]
    public void LookAlikeBooks_AreNotGrouped()
    {
        // 한 그림의 차분으로만 된 두 작품(서로 다른 차분): 쪽끼리는 문턱 안이지만 같은 작품이라는 증거가 아니다
        var one = Print("차분 모음 1", BookClass.UncensoredTranslated, [.. Enumerable.Range(1, 12).Select(i => Picture(7, edit: i))]);
        var two = Print("차분 모음 2", BookClass.Raw, [.. Enumerable.Range(1, 12).Select(i => Picture(7, edit: 100 + i))]);

        Assert.Empty(Plan(one, two).Groups);
    }

    [Fact]
    public void Related_IsToldEveryComparedPair_BothWays()
    {
        // 진단용: 맞대 본 쌍과 그 수치를 전부 알려 준다(문턱을 실제 원고로 맞출 때 본다) — 묶이지 않은 쌍도
        var told = new List<string>();
        var a = Print("a", BookClass.Raw, Pictures(1..21));
        var b = Print("b", BookClass.Raw, Pictures(11..31));   // 절반만 겹쳐 묶이지 않는다

        var plan = DedupePlanner.Plan([a, b], 90, related: (x, y, m) => { lock (told) told.Add($"{x.Name}->{y.Name}:{m.Matched}"); });

        Assert.Empty(plan.Groups);
        Assert.Equal(["a->b:10", "b->a:10"], told.Order());
    }

    [Fact]
    public void Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            DedupePlanner.Plan([Print("a", BookClass.Raw, Pictures(1..13)), Print("b", BookClass.Raw, Pictures(1..13))], 90, cts.Token));
    }


    [Fact]
    public void Cluster_EveryReadableBookIsInExactlyOneGroup_SingletonsIncluded()
    {
        var a = Print("a", BookClass.Raw, Pictures(1..6));
        var b = Print("b", BookClass.Translated, Pictures(1..6));
        var c = Print("c", BookClass.Raw, Pictures(20..25));
        var d = new BookPrint(new Book(@"R:\lib\d", @"R:\lib", BookClass.Raw, null, null, [new BookPage("001.jpg", 1000, 0), new BookPage("002.jpg", 1000, 0), new BookPage("003.jpg", 1000, 0), new BookPage("004.jpg", 1000, 0)]),
            [Picture(40), null, Picture(41), Picture(42)]);   // 못 읽은 쪽이 있음

        var clusters = DedupePlanner.Cluster([d, c, b, a], 90);

        Assert.Equal(["a", "b", "c"], clusters.Books.Select(p => p.Book.Name));
        Assert.Equal(clusters.Books.Count, clusters.Groups.Sum(g => g.Count));
        Assert.Equal(clusters.Books.Count, clusters.Groups.SelectMany(g => g).Distinct().Count());
        Assert.Contains(clusters.Groups, g => g.Count == 2 && g.Contains(0) && g.Contains(1));
        Assert.Contains(clusters.Groups, g => g.Count == 1 && g[0] == 2);
        Assert.Equal("d", Assert.Single(clusters.Skipped).Book.Name);
        Assert.True(clusters.Holds(0, 1));
        Assert.False(clusters.Holds(0, 2));   // 맞댄 적 없음
    }

    [Fact]
    public void Cluster_LinkedBooks_AreGroupedEvenWithoutSharedPages()
    {
        var a = Print("a", BookClass.Raw, Pictures(1..6));
        var b = Print("b", BookClass.Raw, Pictures(30..35));

        var apart = DedupePlanner.Cluster([a, b], 90);
        var linked = DedupePlanner.Cluster([a, b], 90, [(a.Book, b.Book)]);

        Assert.Equal(2, apart.Groups.Count);
        var group = Assert.Single(linked.Groups);
        Assert.Equal([0, 1], group.Order());
        Assert.True(linked.Relations.ContainsKey((0, 1)));
        Assert.True(linked.Relations.ContainsKey((1, 0)));
        Assert.False(linked.Holds(0, 1));   // 이어도 포함 판정은 그림대로
    }
}
