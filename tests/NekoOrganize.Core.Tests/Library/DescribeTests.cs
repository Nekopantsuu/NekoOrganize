using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>Describe — 화면에 보일 설명 글(용량, 분류의 근거, 남김·치움의 까닭, 찾기 요약). 시험은 한국어로 돈다.
/// 창은 이 글을 그대로 보여 주기만 한다 — 까닭이 틀리게 나오면 사용자가 잘못된 줄을 믿고 치운다.</summary>
public class DescribeTests
{
    private static Book Book(string name, BookClass c, int pages = 10, string? uncensoredTag = null, string? translatedTag = null, long bytesPerPage = 1000) =>
        new($@"D:\만화\{name}", @"D:\만화", c, uncensoredTag, translatedTag, [.. Enumerable.Range(1, pages).Select(i => new BookPage($"{i:000}.jpg", bytesPerPage, 0))]);

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "2 KB")]
    [InlineData(1024 * 1024 - 1, "1024 KB")]
    [InlineData(1024 * 1024, "1.0 MB")]
    [InlineData(123_456_789, "117.7 MB")]
    [InlineData(1024L * 1024 * 1024, "1.00 GB")]
    [InlineData(5_368_709_120, "5.00 GB")]
    [InlineData(1_234_567_890_123, "1149.78 GB")]
    public void Bytes_ReadsLikeExplorer(long bytes, string expected)
    {
        // 소수점은 지역 설정과 무관하게 점이다(쉼표인 지역에서 "1,0 MB"가 되면 헷갈린다)
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        try { Assert.Equal(expected, Describe.Bytes(bytes)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData(@"D:\만화", 30, @"D:\만화")]                                                             // 짧으면 그대로
    [InlineData(@"C:\Users\someone\AppData\Local\Temp\lib\무검열 번역", 30, @"C:\…\Local\Temp\lib\무검열 번역")]   // 끝쪽 조각을 들어가는 만큼
    [InlineData(@"C:\Users\someone\AppData\Local\Temp\lib\무검열 번역", 20, @"C:\…\Temp\lib\무검열 번역")]
    [InlineData(@"C:\a\마지막", 3, @"C:\a\마지막")]                                                        // 줄여도 짧아지지 않으면 그대로
    [InlineData(@"C:\아주 긴 이름의 폴더 하나뿐인 경로 0123456789", 20, @"C:\아주 긴 이름의 폴더 하나뿐인 경로 0123456789")]   // 줄일 조각이 없으면 그대로
    [InlineData(@"C:\a\b\아주 긴 이름의 마지막 폴더 0123456789", 20, @"C:\…\아주 긴 이름의 마지막 폴더 0123456789")]        // 마지막 조각은 늘 남긴다
    [InlineData(@"\\nas\share\만화\번역\완성\2026", 22, @"\\nas\share\…\완성\2026")]
    public void ShortPath_KeepsTheRootAndTheTail(string path, int max, string expected)
    {
        // 분류 카드의 좁은 줄에 경로의 끝쪽(폴더 이름)이 보여야 어느 폴더인지 안다
        Assert.Equal(expected, Describe.ShortPath(path, max));
    }

    [Fact]
    public void ClassReason_FolderClassOnly()
    {
        Assert.Equal("폴더에 지정한 분류다냥", Describe.ClassReason(Book("a", BookClass.Uncensored)));
    }

    [Fact]
    public void ClassReason_NamesTheWordThatLiftedTheClass_AndTheFolderClassItCameFrom()
    {
        // 이름 때문에 분류가 올라간 작품은 어느 낱말 때문인지 보여 준다 — 낱말이 엉뚱하게 걸린 것을 알아볼 수 있게
        Assert.Equal("폴더 분류는 미번역인데, 이름에 '무검열' 낱말이 있어 무검열로 봤다냥",
            Describe.ClassReason(Book("a [무검열]", BookClass.Uncensored, uncensoredTag: "무검열")));
        Assert.Equal("폴더 분류는 미번역인데, 이름에 'korean' 낱말이 있어 번역완료로 봤다냥",
            Describe.ClassReason(Book("a [Korean]", BookClass.Translated, translatedTag: "korean")));
        Assert.Equal("폴더 분류는 무검열인데, 이름에 '한글' 낱말이 있어 무검열 번역완료로 봤다냥",
            Describe.ClassReason(Book("a 한글", BookClass.UncensoredTranslated, translatedTag: "한글")));
        Assert.Equal("폴더 분류는 미번역인데, 이름에 'uncensored'·'korean' 낱말이 있어 무검열 번역완료로 봤다냥",
            Describe.ClassReason(Book("a", BookClass.UncensoredTranslated, uncensoredTag: "uncensored", translatedTag: "korean")));
    }

    [Fact]
    public void Reason_ForARemoval_SaysWhereItsPagesAre()
    {
        var keeper = Book("남길 판", BookClass.Uncensored, 26);
        var item = new PlanItem(Book("치울 판", BookClass.Translated, 27), PlanAction.Remove, keeper, new PairMatch(26, 26, 26, 0.03, 0.5, []));
        var whole = new PlanItem(Book("다 들어 있는 판", BookClass.Translated, 26), PlanAction.Remove, keeper, new PairMatch(26, 26, 26, 0.03, 0.5, []));

        // 남길 작품에 없는 쪽이 같이 옮겨진다는 것을 숨기지 않는다
        Assert.Equal("쪽 27장 가운데 26장이 '남길 판'에 있다냥 · 이 작품에만 있는 1장도 같이 옮겨진다냥", Describe.Reason(item));
        Assert.Equal("쪽 26장이 전부 '남길 판'에 있다냥", Describe.Reason(whole));
        Assert.Equal((1, 0), (item.OnlyHere, whole.OnlyHere));
    }

    [Fact]
    public void RemovalWithSeveralPagesOnlyInIt_NeedsReview()
    {
        // 90%는 채웠지만 이 작품에만 있는 쪽이 여러 장이다(200쪽 가운데 20쪽이면 한 화 분량) — 계획은 치움이어도 사용자가 보고 고르게 표시한다
        var keeper = Book("남길 판", BookClass.Uncensored, 180);
        PlanItem Removal(int pages, int matched) =>
            new(Book("치울 판", BookClass.Raw, pages), PlanAction.Remove, keeper, new PairMatch(matched, matched, matched, 0.03, 0.5, []));

        Assert.Equal(3, DedupePlanner.ReviewAbove);
        Assert.False(Removal(30, 27).NeedsReview);    // 크레딧·광고 두세 장
        Assert.True(Removal(40, 36).NeedsReview);
        Assert.True(Removal(200, 180).NeedsReview);
        Assert.False(new PlanItem(Book("남는 판", BookClass.Raw, 200), PlanAction.Keep, keeper, new PairMatch(150, 150, 150, 0.03, 0.5, [])).NeedsReview);   // 남김 줄은 볼 것이 없다
    }

    [Fact]
    public void Reason_ForAKeptBook_SaysWhyItStays()
    {
        var first = new PlanItem(Book("가장 좋은 판", BookClass.UncensoredTranslated, 20), PlanAction.Keep, null, null);
        var fuller = new PlanItem(Book("쪽이 더 많은 판", BookClass.Raw, 26), PlanAction.Keep, first.Book, new PairMatch(20, 20, 20, 0.0, 0.5, []));
        var lookAlike = new PlanItem(Book("차분 모음", BookClass.Raw, 12), PlanAction.Keep, first.Book, new PairMatch(12, 12, 12, 0.05, 0.05, []));

        Assert.Equal("이 묶음에서 가장 우선인 작품이다냥", Describe.Reason(first));
        Assert.Equal("쪽 26장 가운데 20장만 '가장 좋은 판'에 있어서 남긴다냥", Describe.Reason(fuller));
        // 쪽은 다 짝이 됐는데 남긴 경우(증거·대비가 모자람): "12장 가운데 12장만"이라고 하지 않는다
        Assert.Equal("쪽은 '가장 좋은 판'의 것과 다 짝이 되지만 같은 작품이라는 증거가 모자라 남긴다냥", Describe.Reason(lookAlike));
    }

    [Fact]
    public void Skip_SaysWhyTheBookWasNotJudged()
    {
        Assert.Equal("읽지 못한 쪽이 있어 판정하지 않았다냥 (깨진 그림이거나 AVIF·HEIC·JXL)", Describe.Skip(SkipReason.UnreadablePages));
        Assert.Equal($"그림 쪽이 {BookMatcher.MinEvidencePages}장보다 적어 판정하지 않았다냥", Describe.Skip(SkipReason.TooFewPages));
    }

    [Fact]
    public void Summary_CountsBooksGroupsRemovalsAndTheirSize()
    {
        var keeper = Book("남길 판", BookClass.Uncensored, 12);
        var removal = new PlanItem(Book("치울 판", BookClass.Raw, 12, bytesPerPage: 1024 * 1024), PlanAction.Remove, keeper, new PairMatch(12, 12, 12, 0, 0.5, []));
        var plan = new DedupePlan([new DedupeGroup([new PlanItem(keeper, PlanAction.Keep, null, null), removal])],
            [new SkippedBook(Book("건너뛴 판", BookClass.Raw), SkipReason.TooFewPages)], BookCount: 40);

        Assert.Equal("작품 40편 가운데 묶음 1개 · 치울 작품 1편 (12.0 MB) · 건너뛴 작품 1편", Describe.Summary(plan));
        Assert.Equal("작품 7편을 봤는데 겹치는 작품이 없다냥 ♪", Describe.Summary(new DedupePlan([], [], 7)));
        // 묶음은 있는데 치울 것이 없는 경우(우선순위가 높은 쪽이 쪽이 모자라 둘 다 남김): "0편 (0 B)"라고 하지 않는다
        var bothKept = new DedupePlan([new DedupeGroup([new PlanItem(keeper, PlanAction.Keep, null, null), new PlanItem(removal.Book, PlanAction.Keep, keeper, removal.Match)])], [], 9);
        Assert.Equal("작품 9편 가운데 묶음 1개 · 치울 작품은 없다냥", Describe.Summary(bothKept));
        Assert.Equal("작품 7편을 봤는데 겹치는 작품이 없다냥 ♪ · 건너뛴 작품 2편",
            Describe.Summary(new DedupePlan([], [new SkippedBook(keeper, SkipReason.TooFewPages), new SkippedBook(removal.Book, SkipReason.UnreadablePages)], 7)));
        // 이 작품에만 있는 쪽이 많아 체크를 풀어 둔 줄이 있으면 알린다
        var review = new PlanItem(Book("볼 판", BookClass.Raw, 40), PlanAction.Remove, keeper, new PairMatch(36, 36, 36, 0, 0.5, []));
        var withReview = new DedupePlan([new DedupeGroup([new PlanItem(keeper, PlanAction.Keep, null, null), removal, review])], [], 40);
        Assert.Equal("작품 40편 가운데 묶음 1개 · 치울 작품 2편 (12.0 MB) · 그 가운데 1편은 이 작품에만 있는 쪽이 많아 체크를 풀어 두었다냥", Describe.Summary(withReview));
    }

    [Fact]
    public void Reason_ArtistVersionsHeldInPlace_SayWhyTheyStay()
    {
        var ids = ShelfTestHelpers.Ids(1, 3);
        var source = ShelfTestHelpers.Shelf("r", ShelfKind.Copy, BookClass.Raw, ids, "미번역").Item;
        var result = ShelfTestHelpers.Shelf("r_neko", ShelfKind.Result, BookClass.Translated, ids, "미번역", state: NekoState.InProgress, sourceName: "r", sourceOrigin: "미번역").Item;
        var done = ShelfTestHelpers.Shelf("x", ShelfKind.Done, BookClass.Raw, ids, "완료").Item with { Busy = true };

        Assert.Equal("번역 중인 NekoManga 결과의 원본이라 그대로 둔다냥", Describe.Reason(new ArtistPlanItem(source, ArtistAction.InProgress, null, null)));
        Assert.Equal("NekoManga 번역이 아직 덜 끝났다냥", Describe.Reason(new ArtistPlanItem(result, ArtistAction.InProgress, null, null)));
        Assert.Equal("안에 NekoManga 결과가 든 완료 작품이라 그대로 둔다냥", Describe.Reason(new ArtistPlanItem(done, ArtistAction.InProgress, null, null)));
    }

    [Fact]
    public void Reason_SourceOfAFinishedNekoResult_SaysItLeavesWithIt()
    {
        // 지문 맞춤 없이 owner로 이어진 원본 — "가장 우선인 작품"이라고 하면 안 됨
        var ids = ShelfTestHelpers.Ids(1, 3);
        var source = ShelfTestHelpers.Shelf("r", ShelfKind.Copy, BookClass.Raw, ids, "미번역").Item;
        var result = ShelfTestHelpers.Shelf("r_neko", ShelfKind.Result, BookClass.Translated, ids, "미번역", sourceName: "r", sourceOrigin: "미번역").Item;

        Assert.Equal("이 판을 NekoManga로 번역한 결과가 끝나서 원본은 중복으로 간다냥",
            Describe.Reason(new ArtistPlanItem(source, ArtistAction.ToDuplicate, result.Book, null, Linked: true)));
        Assert.Equal("이 판을 NekoManga로 번역한 결과가 끝나서 원본은 학습 자료로 간다냥",
            Describe.Reason(new ArtistPlanItem(source, ArtistAction.ToTraining, result.Book, null, Linked: true)));
    }

    [Fact]
    public void Problem_WithAGuess_NamesTheArtistFolder()
    {
        var plain = new ScanProblem(@"D:\모음\[도지로] 새 작품", "판 폴더(미번역·번역·무검열)가 없어 건너뛰었다냥");
        Assert.Equal(plain.Message, Describe.Problem(plain));

        var text = Describe.Problem(plain with { Guess = new ArtistGuess("도지로", @"D:\모음\도지로 폴더") });

        Assert.StartsWith(plain.Message, text);
        Assert.Contains("[도지로]", text);
        Assert.Contains("'도지로 폴더'", text);
    }

    private static readonly CoverDisk NoDisk = new(false, true, null, false, true, false, null, FileAttributes.Directory, []);

    private static CoverItem Cover(CoverState state, CoverReason reason = CoverReason.None, bool removedBefore = false) =>
        new(@"D:\A", @"D:\A\완료\T", [], state, reason, 0, NoDisk, removedBefore);

    [Fact]
    public void CoverTexts_EveryStateAndReason_HasItsOwnText()
    {
        var blockers = new[] { CoverReason.DoneRoot, CoverReason.NotLeaf, CoverReason.Hidden, CoverReason.OtherContent, CoverReason.NoReadablePage, CoverReason.LongPath, CoverReason.NoPages };
        var items = new List<CoverItem>
        {
            Cover(CoverState.Tied, CoverReason.Tied), Cover(CoverState.Unreadable), Cover(CoverState.ForeignIni), Cover(CoverState.ForeignIco),
            Cover(CoverState.Current), Cover(CoverState.Current, CoverReason.IcoOffline),
            Cover(CoverState.Stale, CoverReason.PageChanged), Cover(CoverState.Stale, CoverReason.IconMissing),
            Cover(CoverState.Stale, CoverReason.IconOld), Cover(CoverState.Stale, CoverReason.SystemMissing),
            Cover(CoverState.New), Cover(CoverState.New, removedBefore: true),
            Cover(CoverState.Leftover, CoverReason.OutsideDone),
        };
        items.AddRange(blockers.Select(r => Cover(CoverState.Blocked, r)));
        items.AddRange(blockers.Select(r => Cover(CoverState.Leftover, r)));

        var reasons = items.Select(Describe.Reason).ToList();
        Assert.All(reasons, t => Assert.False(string.IsNullOrWhiteSpace(t)));
        Assert.Equal(reasons.Count, reasons.Distinct().Count());   // 상태·까닭마다 제 글

        var states = Enum.GetValues<CoverState>().Select(s => Describe.State(Cover(s))).ToList();
        Assert.All(states, t => Assert.False(string.IsNullOrWhiteSpace(t)));
        Assert.Equal("표지 없음", Describe.State(Cover(CoverState.New)));
        Assert.NotEqual(Describe.State(Cover(CoverState.New)), Describe.State(Cover(CoverState.Current)));
        Assert.NotEqual(Describe.State(Cover(CoverState.Stale)), Describe.State(Cover(CoverState.Leftover)));
    }

    [Fact]
    public void CoverSummary_CountsTheLinesByWhatCanBeDone()
    {
        var plan = new CoverPlan([Cover(CoverState.New), Cover(CoverState.New, removedBefore: true), Cover(CoverState.Stale, CoverReason.IconOld),
            Cover(CoverState.Current), Cover(CoverState.Leftover, CoverReason.NoPages), Cover(CoverState.Blocked, CoverReason.Hidden), Cover(CoverState.Tied, CoverReason.Tied)], "b");

        var text = Describe.Summary(plan);

        Assert.Contains("새로 입힐 것 2개", text);
        Assert.Contains("낡은 것 1개", text);
        Assert.Contains("확인 필요 1개", text);
        Assert.Contains("손대지 않는 것 1개", text);
        Assert.Contains("입힐 수 없는 것 1개", text);
        Assert.Contains("표지를 찾지 못했다냥", Describe.Summary(new CoverPlan([], "b")));
    }

    [Fact]
    public void Reason_EveryUndoBlock_HasItsOwnText()
    {
        var record = new SeriesRecord(@"D:\A\번역\T", "2026-12-22T10:00:00", [new("1-001.jpg", @"D:\A\번역\T 1\p1.jpg"), new("2-001.jpg", @"D:\A\번역\T 2\p5.jpg")]);
        var volumes = SeriesUndoPlanner.VolumesOf(record);

        var texts = Enum.GetValues<SeriesUndoBlock>().Select(b => Describe.Reason(new SeriesUndo(@"D:\A", record, volumes, b))).ToList();

        Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t)));
        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.Contains("권 2개", texts[0]);                                   // 풀 수 있으면 권·쪽 수
        Assert.Equal("2번째 · 1쪽 · T 2", Describe.UndoVolume(volumes[1], 2));
    }

    [Fact]
    public void SeriesTexts_AnUndoneSeries_AndTheMergedSeriesCount()
    {
        var volume = new SeriesVolume(Book("T 1", BookClass.Translated), 1, false);
        var undone = new SeriesGroup(@"D:\A", "T", [volume], @"D:\만화\T", SeriesReview.Undone);
        Assert.NotEqual(Describe.Reason(undone with { Review = SeriesReview.None }), Describe.Reason(undone));

        var record = new SeriesRecord(@"D:\A\번역\T", "t", [new("1-001.jpg", @"D:\A\번역\T 1\p1.jpg")]);
        var volumes = SeriesUndoPlanner.VolumesOf(record);
        var plan = new SeriesPlan([], "b") { Undos = [new SeriesUndo(@"D:\A", record, volumes), new SeriesUndo(@"D:\A", record, volumes, SeriesUndoBlock.Gone)] };

        Assert.EndsWith(" · 합친 시리즈 2개 (풀 수 있는 것 1개)", Describe.Summary(plan));
        Assert.DoesNotContain("합친 시리즈", Describe.Summary(new SeriesPlan([], "b")));
    }
}
