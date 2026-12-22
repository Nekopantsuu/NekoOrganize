using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.ShelfTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>ArtistPlanner — 작가 폴더 안의 같은 작품 묶음마다 완료로 갈 판·중복으로 갈 판·학습으로 갈 판·기다릴 판을 정함. 지문은 손으로 만듦(그림·파일 없음).
/// 잘못 정하면 사용자의 NekoManga 번역이 밀려나거나, 번역을 기다리는 무검열 원본이 치워지거나, 무검열이 아닌 판이 학습 정답이 됨.</summary>
public class ArtistPlannerTests
{
    private static ArtistPlan Plan(bool collectTraining, params (ShelfItem Item, BookPrint Print)[] shelf) =>
        ArtistPlanner.Plan(shelf, 90, collectTraining);

    private static ArtistPlanItem ItemOf(ArtistGroup g, string name) => g.Items.Single(i => i.Item.Book.Name == name);
    private static ArtistAction Act(ArtistGroup g, string name) => ItemOf(g, name).Action;
    private static string Name(ArtistGroup g, int index) => g.Items[index].Item.Book.Name;

    [Fact]
    public void Plan_RawAndTranslated_TranslatedGoesToDone_RawToDuplicate()
    {
        var plan = Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역"),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10)));

        var g = Assert.Single(plan.Groups);
        Assert.Equal(["t", "r"], g.Items.Select(i => i.Item.Book.Name));
        Assert.Equal(ArtistAction.ToDone, Act(g, "t"));
        var r = ItemOf(g, "r");
        Assert.Equal(ArtistAction.ToDuplicate, r.Action);
        Assert.Equal("t", r.Keeper!.Name);
        Assert.Equal(10, r.Match!.Matched);
        Assert.False(r.NeedsReview);
        Assert.Empty(g.Pairs);
        Assert.Equal(2, plan.Moves.Count());
        Assert.Equal(2, plan.BookCount);
        Assert.Equal(PlanAction.Remove, r.AsPlanItem().Action);
        Assert.Equal(PlanAction.Keep, ItemOf(g, "t").AsPlanItem().Action);
    }

    [Fact]
    public void Plan_SingleBook_GoesToDone()
    {
        var g = Assert.Single(Plan(true, Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역")).Groups);

        var r = Assert.Single(g.Items);
        Assert.Equal(ArtistAction.ToDone, r.Action);
        Assert.Null(r.Keeper);
    }

    [Fact]
    public void Plan_WaitingUncensored_TranslatedGoesToDone_RawToTraining_UncensoredWaits()
    {
        var g = Assert.Single(Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역"),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10)),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "t"));
        Assert.Equal(ArtistAction.ToTraining, Act(g, "r"));
        Assert.Equal(ArtistAction.Wait, Act(g, "u"));
        Assert.Equal(["t", "r", "u"], g.Items.Select(i => i.Item.Book.Name));   // 후보 → 기다림
        Assert.Contains(g.Pairs, p => Name(g, p.Censored) == "r" && Name(g, p.Uncensored) == "u");
        Assert.Contains(g.Pairs, p => Name(g, p.Censored) == "t" && Name(g, p.Uncensored) == "u");
        Assert.All(g.Pairs, p => Assert.Equal(10, p.Match.Matched));
        Assert.True(g.Training);
    }

    [Fact]
    public void Plan_FinishedResult_GoesToDone_SourceAndCensoredGoToTraining()
    {
        var g = Assert.Single(Plan(true,
            Shelf("t", ShelfKind.Done, BookClass.Translated, Ids(1, 10), "완료"),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "u_neko"));
        Assert.Equal(ArtistAction.ToTraining, Act(g, "t"));
        var u = ItemOf(g, "u");
        Assert.Equal(ArtistAction.ToTraining, u.Action);
        Assert.Equal("u_neko", u.Keeper!.Name);
        Assert.Contains(g.Pairs, p => Name(g, p.Censored) == "t" && Name(g, p.Uncensored) == "u");
    }

    [Fact]
    public void Plan_TrainingOff_SendsThoseToDuplicate()
    {
        var g = Assert.Single(Plan(false,
            Shelf("t", ShelfKind.Done, BookClass.Translated, Ids(1, 10), "완료"),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "u_neko"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "t"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "u"));
        Assert.Empty(g.Pairs);
        Assert.False(g.Training);
    }

    [Fact]
    public void Plan_ResultInProgress_SourceWaits_TranslatedStillGoesToDone()
    {
        var g = Assert.Single(Plan(true,
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10)),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 6), "무검열", state: NekoState.InProgress, sourceName: "u")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "t"));
        Assert.Equal(ArtistAction.Wait, Act(g, "u"));
        Assert.Equal(ArtistAction.InProgress, Act(g, "u_neko"));
        Assert.Equal(["t", "u", "u_neko"], g.Items.Select(i => i.Item.Book.Name));   // 후보 → 기다림 → 번역 중
    }

    [Fact]
    public void Plan_DownloadedUncensoredTranslated_LosesToTheNekoMangaResult()
    {
        // 받은 무검열 번역판의 경로가 앞서도(같은 무검열 폴더, '[' < 'u') NekoManga 판이 이김
        var g = Assert.Single(Plan(true,
            Shelf("[Decensored] d", ShelfKind.Copy, BookClass.UncensoredTranslated, Ids(1, 10), "무검열"),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "u_neko"));
        var d = ItemOf(g, "[Decensored] d");
        Assert.Equal(ArtistAction.ToDuplicate, d.Action);   // 검열판이 아니라 학습 대상도 아님
        Assert.Equal("u_neko", d.Keeper!.Name);
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "u"));   // 검열판이 없는 묶음
    }

    [Fact]
    public void Plan_DownloadedUncensoredTranslated_WithWaitingSource_GoesToDone_SourceWaits()
    {
        var g = Assert.Single(Plan(true,
            Shelf("[Decensored] d", ShelfKind.Copy, BookClass.UncensoredTranslated, Ids(1, 10)),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "[Decensored] d"));
        Assert.Equal(ArtistAction.Wait, Act(g, "u"));
    }

    [Fact]
    public void Plan_LowerVersionWithManyOwnPages_IsNotContained_BothGoToDone()
    {
        var g = Assert.Single(Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 20), "미번역"),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10))).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "t"));
        Assert.Equal(ArtistAction.ToDone, Act(g, "r"));
    }

    [Fact]
    public void Plan_LeavingVersionWithFewOwnPages_NeedsReviewOverThree()
    {
        var g = Assert.Single(Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 40), "미번역"),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 36))).Groups);

        var r = ItemOf(g, "r");
        Assert.Equal(ArtistAction.ToDuplicate, r.Action);
        Assert.Equal(4, r.OnlyHere);
        Assert.True(r.NeedsReview);
    }

    [Fact]
    public void Plan_UnknownDoneDisplacedByResult_NeedsReview()
    {
        var g = Assert.Single(Plan(true,
            Shelf("m", ShelfKind.Done, BookClass.UncensoredTranslated, Ids(1, 10), "완료", classKnown: false),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "u_neko"));   // 사용자의 번역이 모름 완료보다 앞섬
        var m = ItemOf(g, "m");
        Assert.Equal(ArtistAction.ToDuplicate, m.Action);
        Assert.True(m.NeedsReview);
    }

    [Fact]
    public void Plan_UnknownDone_StaysAheadOfADownloadedCopy()
    {
        // 경로로는 받은 판(무검열 폴더)이 앞서지만 판을 모르는 완료 작품이 먼저 — 완료를 밀어내지 않음
        var g = Assert.Single(Plan(true,
            Shelf("m", ShelfKind.Done, BookClass.UncensoredTranslated, Ids(1, 10), "완료", classKnown: false),
            Shelf("d", ShelfKind.Copy, BookClass.UncensoredTranslated, Ids(1, 10), "무검열")).Groups);

        Assert.Equal(ArtistAction.StayDone, Act(g, "m"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "d"));
    }

    [Fact]
    public void Plan_FinishedResultOfACensoredSource_DoesNotReleaseTheWaitingOriginal()
    {
        // 미번역판을 NekoManga로 번역한 결과는 "번역" 판 — 무검열 원본은 제 번역을 계속 기다림
        var g = Assert.Single(Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역"),
            Shelf("r_neko", ShelfKind.Result, BookClass.Translated, Ids(1, 10), "미번역", sourceName: "r", sourceOrigin: "미번역"),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "r_neko"));
        Assert.Equal(ArtistAction.Wait, Act(g, "u"));
    }

    [Fact]
    public void Plan_NekoDoneOfTheTranslatedClass_DoesNotReleaseTheWaitingOriginal()
    {
        // 미번역판의 NekoManga 결과였던 완료 작품(판 = 번역)도 무검열 원본을 놓아 주지 않음
        var g = Assert.Single(Plan(true,
            Shelf("k", ShelfKind.Done, BookClass.Translated, Ids(1, 10), "완료", neko: true),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")).Groups);

        Assert.Equal(ArtistAction.StayDone, Act(g, "k"));
        Assert.Equal(ArtistAction.Wait, Act(g, "u"));
    }

    [Fact]
    public void Plan_VersionsLeavingBecauseOfANoSourceResult_NeedReview()
    {
        // 원본을 못 찾은 결과는 확인 필요 — 그 결과 때문에 밀려나는 판(완료 작품 포함)도 체크를 풂
        var g = Assert.Single(Plan(true,
            Shelf("x_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", state: NekoState.NoSource),
            Shelf("t", ShelfKind.Done, BookClass.Translated, Ids(1, 10), "완료"),
            Shelf("c", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역")).Groups);

        Assert.True(ItemOf(g, "x_neko").NeedsReview);
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "t"));
        Assert.True(ItemOf(g, "t").NeedsReview);
        Assert.True(ItemOf(g, "c").NeedsReview);
    }

    [Fact]
    public void Plan_SourceOfAnInProgressResult_StaysWithIt()
    {
        // 번역 중인 결과의 원본(미번역판)은 후보가 아님 — 결과와 함께 그대로, 나머지 판은 따로 정함
        var g = Assert.Single(Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 6), "미번역"),
            Shelf("r_neko", ShelfKind.Result, BookClass.Translated, Ids(1, 6), "미번역", state: NekoState.InProgress, sourceName: "r", sourceOrigin: "미번역"),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 6))).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "t"));
        Assert.Equal(ArtistAction.InProgress, Act(g, "r"));
        Assert.Equal(ArtistAction.InProgress, Act(g, "r_neko"));
    }

    [Fact]
    public void Plan_WaitingOriginalWhoseOwnTranslationIsInProgress_IsNotReleased()
    {
        // 다른 무검열 원본의 번역이 끝나도, 제 번역이 도는 중인 원본은 놓아 주지 않음
        var g = Assert.Single(Plan(true,
            Shelf("u1", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u1_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u1"),
            Shelf("u2", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u2_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", state: NekoState.InProgress, sourceName: "u2")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "u1_neko"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "u1"));
        Assert.Equal(ArtistAction.Wait, Act(g, "u2"));
    }

    [Fact]
    public void Plan_DoneBookHoldingANekoResult_IsNotMoved()
    {
        // 안에 NekoManga 결과가 든 완료 작품은 더 좋은 판이 와도 옮기지 않음
        var x = Shelf("x", ShelfKind.Done, BookClass.Raw, Ids(1, 10), "완료");
        var g = Assert.Single(Plan(true,
            (x.Item with { Busy = true }, x.Print),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10))).Groups);

        Assert.Equal(ArtistAction.InProgress, Act(g, "x"));
        Assert.Equal(ArtistAction.ToDone, Act(g, "t"));
    }

    [Fact]
    public void Plan_NekoResultInTheTranslatedTier_DoesNotJumpTheOrder()
    {
        // NekoManga 먼저는 무검열 번역 칸에서만 — 번역 칸에서는 쪽수·넓이·용량 차례 (설계 6.2)
        var g = Assert.Single(Plan(true,
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 12)),
            Shelf("r_neko", ShelfKind.Result, BookClass.Translated, Ids(1, 10), "미번역", sourceName: "r", sourceOrigin: "미번역"),
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "t"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "r_neko"));
    }

    [Fact]
    public void Plan_CopyLeavingBecauseOfAnUnknownDone_NeedsReview()
    {
        // 판을 모르는 완료 작품보다 받은 판이 더 좋을 수도 있음 → 사용자가 보고 고름
        var g = Assert.Single(Plan(true,
            Shelf("m", ShelfKind.Done, BookClass.UncensoredTranslated, Ids(1, 10), "완료", classKnown: false),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10))).Groups);

        Assert.Equal(ArtistAction.StayDone, Act(g, "m"));
        var t = ItemOf(g, "t");
        Assert.Equal(ArtistAction.ToDuplicate, t.Action);
        Assert.True(t.NeedsReview);
    }

    [Fact]
    public void Plan_DoneAndASameSizedCopy_TheDoneStays()
    {
        // 쪽수·넓이·용량이 같으면 이미 완료에 있는 판을 남김 (경로 차례로는 받은 판이 앞섬: 번역 < 완료)
        var g = Assert.Single(Plan(true,
            Shelf("k", ShelfKind.Done, BookClass.Translated, Ids(1, 10), "완료"),
            Shelf("k2", ShelfKind.Copy, BookClass.Translated, Ids(1, 10))).Groups);

        Assert.Equal(ArtistAction.StayDone, Act(g, "k"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "k2"));
    }

    [Fact]
    public void Decide_WaitingNeitherTheSourceNorHeldByTheResult_KeepsWaiting()
    {
        // 결과의 원본도 아니고 그 결과에 쪽이 담겨 있지도 않은 무검열판은 그 번역으로 풀려나지 않음 (다른 화의 번역일 수 있음)
        var result = Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u");
        var waiting = Shelf("u2", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열");

        var items = ArtistPlanner.Decide([result, waiting], (_, _) => false, (_, _) => null, collectTraining: true);

        Assert.Equal(ArtistAction.Wait, items.Single(i => i.Item.Book.Name == "u2").Action);
    }

    [Fact]
    public void Decide_OwnSourceReleasedWithoutAComparison_IsNotForReview()
    {
        // 끝난 결과의 원본은 owner가 근거 (원본의 모든 쪽에 짝이 맞는 결과 쪽이 있음) — 지문 맞춤이 없어도 체크된 채 둠
        var result = Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u");
        var waiting = Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열");

        var items = ArtistPlanner.Decide([result, waiting], (_, _) => false, (_, _) => null, collectTraining: true);

        var u = items.Single(i => i.Item.Book.Name == "u");
        Assert.Equal(ArtistAction.ToDuplicate, u.Action);
        Assert.False(u.NeedsReview);
    }

    [Fact]
    public void Decide_VersionLeavingWithoutAComparison_NeedsReview()
    {
        // 맞댄 결과 없이 떠나는 판(owner로 이어진 원본 아님)은 이 판에만 있는 쪽을 셀 수 없음 → 체크를 풀어 둠
        var t = Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10));
        var r = Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역");

        var items = ArtistPlanner.Decide([t, r], (x, y) => x == 1 && y == 0, (_, _) => null, collectTraining: true);

        Assert.Equal(ArtistAction.ToDone, items.Single(i => i.Item.Book.Name == "t").Action);
        var leaving = items.Single(i => i.Item.Book.Name == "r");
        Assert.Equal(ArtistAction.ToDuplicate, leaving.Action);
        Assert.Equal("t", leaving.Keeper!.Name);
        Assert.Null(leaving.Match);
        Assert.False(leaving.Linked);
        Assert.False(leaving.Review);
        Assert.Equal(0, leaving.OnlyHere);   // 맞댄 결과가 없으면 쪽 수 규칙(ReviewAbove)으로는 못 잡음
        Assert.True(leaving.NeedsReview);
    }

    [Fact]
    public void Decide_SourceOfAFinishedResult_LeavesWithIt_EvenWithoutAPictureMatch()
    {
        // 번역으로 그림이 많이 바뀌어 지문으로 안 맞아도 결과 + 원본 → 원본은 중복 (둘 다 완료로 가면 같은 이름이라 매번 실패)
        var r = Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역");
        var result = Shelf("r_neko", ShelfKind.Result, BookClass.Translated, Ids(1, 10), "미번역", sourceName: "r", sourceOrigin: "미번역");

        var items = ArtistPlanner.Decide([r, result], (_, _) => false, (_, _) => null, collectTraining: true);

        Assert.Equal(ArtistAction.ToDone, items.Single(i => i.Item.Book.Name == "r_neko").Action);
        var source = items.Single(i => i.Item.Book.Name == "r");
        Assert.Equal(ArtistAction.ToDuplicate, source.Action);
        Assert.Equal("r_neko", source.Keeper!.Name);
        Assert.False(source.NeedsReview);
    }

    [Fact]
    public void Decide_SourceOfAnInProgressResult_StaysWithIt_EvenWithoutTheBusyMark()
    {
        // Plan이 원본에 미리 다는 Busy 없이도 번역 중인 결과의 원본은 후보가 아님 — Decide 혼자서도 결과와 함께 그대로 둠
        var r = Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 6), "미번역");
        var result = Shelf("r_neko", ShelfKind.Result, BookClass.Translated, Ids(1, 6), "미번역", state: NekoState.InProgress, sourceName: "r", sourceOrigin: "미번역");

        var items = ArtistPlanner.Decide([r, result], (_, _) => false, (_, _) => null, collectTraining: true);

        Assert.False(r.Item.Busy);   // Plan을 안 거침 — 원본을 붙잡는 것은 Decide의 규칙뿐
        Assert.Equal(ArtistAction.InProgress, items.Single(i => i.Item.Book.Name == "r").Action);
        Assert.Equal(ArtistAction.InProgress, items.Single(i => i.Item.Book.Name == "r_neko").Action);
        Assert.DoesNotContain(items, i => i.Moves);
    }

    [Fact]
    public void Plan_SourceOfAFinishedResult_WithOtherPictures_LeavesChecked()
    {
        // 계획에서는 이은 쌍을 늘 맞대므로 그림이 다르면 "이 판에만 있는 쪽"이 많음 — owner가 근거라 그것으로도 체크를 풀지 않음
        var g = Assert.Single(Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역"),
            Shelf("r_neko", ShelfKind.Result, BookClass.Translated, Ids(50, 10), "미번역", sourceName: "r", sourceOrigin: "미번역")).Groups);

        var r = ItemOf(g, "r");
        Assert.Equal(ArtistAction.ToDuplicate, r.Action);
        Assert.True(r.Linked);
        Assert.False(r.NeedsReview);
    }

    [Fact]
    public void Listing_NumbersGroupsPerArtist_AndLabelsThem()
    {
        // 목록은 작가 → 묶음 — 번호는 작가마다 1부터, 다른 모음 폴더에 같은 이름이 있으면 경로, 드라이브 뿌리 작가는 경로
        var plan = Plan(true,
            Shelf("a1", ShelfKind.Copy, BookClass.Raw, Ids(1, 5), "미번역", artist: @"C:\lib\A"),
            Shelf("a2", ShelfKind.Copy, BookClass.Raw, Ids(20, 5), "미번역", artist: @"C:\lib\A"),
            Shelf("b1", ShelfKind.Copy, BookClass.Raw, Ids(40, 5), "미번역", artist: @"D:\x\A"),
            Shelf("c1", ShelfKind.Copy, BookClass.Raw, Ids(50, 5), "미번역", artist: @"D:\x\B"),
            Shelf("e1", ShelfKind.Copy, BookClass.Raw, Ids(60, 5), "미번역", artist: @"E:\"));

        Assert.Equal([(@"C:\lib\A", 1), (@"C:\lib\A", 2), (@"D:\x\A", 1), ("B", 1), (@"E:\", 1)], plan.Listing());
    }

    [Fact]
    public void Waiting_CountsWaitAndInProgress()
    {
        var plan = Plan(true,
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 6)),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 6), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 6), "무검열", state: NekoState.InProgress, sourceName: "u"));

        Assert.Equal(2, plan.Waiting);   // 기다림 u + 번역 중 u_neko (확인 창과 요약이 같은 수를 씀)
    }

    [Fact]
    public void Plan_TrainingPairs_CarryEachPagesDistance()
    {
        var g = Assert.Single(Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역"),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10)),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")).Groups);

        Assert.NotEmpty(g.Pairs);
        Assert.All(g.Pairs, pair =>
        {
            Assert.Equal(pair.Match.Pairs.Count, pair.Distances!.Count);
            Assert.All(pair.Distances, d => Assert.InRange(d!.Value, 0, 1));
        });
    }

    [Fact]
    public void Plan_TrainingGroup_DownloadedUncensoredCopy_StillGoesToDuplicate()
    {
        var g = Assert.Single(Plan(true,
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10)),
            Shelf("d", ShelfKind.Copy, BookClass.UncensoredTranslated, Ids(1, 10)),
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u")).Groups);

        Assert.Equal(ArtistAction.ToTraining, Act(g, "t"));
        Assert.Equal(ArtistAction.ToTraining, Act(g, "u"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "d"));   // 무검열 번역판은 검열판도 무검열 쪽도 아님
        Assert.DoesNotContain(g.Pairs, p => Name(g, p.Censored) == "d" || Name(g, p.Uncensored) == "d");
    }

    [Fact]
    public void Plan_ResultAndItsSource_AreOneWorkEvenWhenPicturesDiffer()
    {
        var plan = Plan(true,
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(50, 10), "무검열", sourceName: "u"));

        var g = Assert.Single(plan.Groups);
        Assert.Equal(ArtistAction.ToDone, Act(g, "u_neko"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "u"));
    }

    [Fact]
    public void Plan_ResultWithoutSource_GoesToDoneButNeedsReview()
    {
        var g = Assert.Single(Plan(true,
            Shelf("x_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", state: NekoState.NoSource)).Groups);

        var x = Assert.Single(g.Items);
        Assert.Equal(ArtistAction.ToDone, x.Action);
        Assert.True(x.NeedsReview);
    }

    [Fact]
    public void Plan_ResultWithoutSource_DoesNotReleaseWaitingVersions()
    {
        var g = Assert.Single(Plan(true,
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("x_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", state: NekoState.NoSource)).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "x_neko"));
        Assert.Equal(ArtistAction.Wait, Act(g, "u"));   // 끝났는지 모르는 결과로는 원본을 안 치움
    }

    [Fact]
    public void Plan_OnlyUncensoredVersions_SourceGoesToDuplicateNotTraining()
    {
        var g = Assert.Single(Plan(true,
            Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u")).Groups);

        Assert.Equal(ArtistAction.ToDone, Act(g, "u_neko"));
        Assert.Equal(ArtistAction.ToDuplicate, Act(g, "u"));
        Assert.Empty(g.Pairs);
    }

    [Fact]
    public void Plan_NekoDoneStays_NewWaitingVersionLeaves()
    {
        var g = Assert.Single(Plan(true,
            Shelf("n", ShelfKind.Done, BookClass.UncensoredTranslated, Ids(1, 10), "완료", neko: true),
            Shelf("v", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")).Groups);

        Assert.Equal(ArtistAction.StayDone, Act(g, "n"));
        var v = ItemOf(g, "v");
        Assert.Equal(ArtistAction.ToDuplicate, v.Action);
        Assert.Equal("n", v.Keeper!.Name);
        Assert.Single(ArtistPlanner.Plan([Shelf("n", ShelfKind.Done, BookClass.UncensoredTranslated, Ids(1, 10), "완료", neko: true),
                                          Shelf("v", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")], 90, true).Moves);   // 그대로인 완료는 옮기지 않음
    }

    [Fact]
    public void Plan_DoneThatIsNotNeko_DoesNotReleaseWaitingVersions()
    {
        var g = Assert.Single(Plan(true,
            Shelf("k", ShelfKind.Done, BookClass.UncensoredTranslated, Ids(1, 10), "완료"),
            Shelf("v", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열")).Groups);

        Assert.Equal(ArtistAction.StayDone, Act(g, "k"));
        Assert.Equal(ArtistAction.Wait, Act(g, "v"));   // 받은 무검열 번역판이 완료에 있으면 원본은 NekoManga 번역을 기다림
    }

    [Fact]
    public void Plan_TwoArtists_AreNeverInOneGroup()
    {
        var plan = Plan(true,
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역", artist: @"C:\lib\A"),
            Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10), artist: @"C:\lib\B"));

        Assert.Equal(2, plan.Groups.Count);
        Assert.All(plan.Groups, g => Assert.Equal(ArtistAction.ToDone, Assert.Single(g.Items).Action));
        Assert.Equal([@"C:\lib\A", @"C:\lib\B"], plan.Groups.Select(g => g.Artist));
    }

    [Fact]
    public void Plan_UnreadableBook_IsSkipped_NotJudged()
    {
        var bad = Shelf("bad", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역");
        bad.Print = new BookPrint(bad.Item.Book, [.. bad.Print.Pages.Select((p, i) => i == 0 ? null : p)]);

        var plan = Plan(true, bad, Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 10)));

        Assert.Equal("bad", Assert.Single(plan.Skipped).Book.Name);
        Assert.Equal(ArtistAction.ToDone, Assert.Single(Assert.Single(plan.Groups).Items).Action);
    }

    [Fact]
    public void Order_UntranslatedInAnotherLanguage_ComesAfterTheJapaneseOne_EvenWithMorePages()
    {
        // 사용자 결정: 그림이 같은데 언어가 다르면 한국어 > 일본어 > 그 밖의 언어 차례로 남김
        var japanese = Shelf("ja", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), origin: "미번역");
        var english = Shelf("en", ShelfKind.Copy, BookClass.Raw, Ids(1, 12), origin: "미번역");
        english = (english.Item with { OtherLanguage = true }, english.Print);
        var korean = Shelf("ko", ShelfKind.Copy, BookClass.Translated, Ids(1, 8));

        Assert.True(ArtistPlanner.Order(japanese, english) < 0);
        Assert.True(ArtistPlanner.Order(english, japanese) > 0);
        Assert.True(ArtistPlanner.Order(korean, japanese) < 0);   // 번역(한국어)이 가장 앞
        // 언어 표시가 없는 둘은 예전처럼 쪽수 차례
        Assert.True(ArtistPlanner.Order(Shelf("b", ShelfKind.Copy, BookClass.Raw, Ids(1, 12), origin: "미번역"), japanese) < 0);
    }

    [Fact]
    public void BasisOf_ChangesWithRootsNamesTagsPercentAndTraining()
    {
        static AppSettings S() => new() { ArtistRoots = @"D:\만화" + "\n" + @"E:\받은" };
        var basis = ArtistPlan.BasisOf(S());

        Assert.Equal(basis, ArtistPlan.BasisOf(new AppSettings { ArtistRoots = @"e:\받은\" + "\n" + "d:/만화" }));   // 차례·대소문자·끝 슬래시는 같음
        Assert.Equal(basis, ArtistPlan.BasisOf(new AppSettings { ArtistRoots = S().ArtistRoots, LibraryFolders = @"Raw|F:\x" }));   // 다른 방식의 칸은 상관없음
        foreach (var changed in new Action<AppSettings>[]
                 {
                     s => s.ArtistRoots += "\n" + @"F:\더",
                     s => s.ArtistRawNames = "미번역, 원본",
                     s => s.ArtistTranslatedNames = "번역",
                     s => s.ArtistUncensoredNames = "무검열",
                     s => s.TagsUncensored = "무검열",
                     s => s.UseNameTags = false,
                     s => s.MinSharedPercent = 80,
                     s => s.CollectTrainingPairs = false,
                     s => s.UseLanguageSort = true,
                 })
        {
            var s = S();
            changed(s);
            Assert.NotEqual(basis, ArtistPlan.BasisOf(s));
        }
        var plan = new ArtistPlan([], [], 0, basis);
        Assert.True(plan.IsCurrentFor(S()));
        Assert.False(plan.IsCurrentFor(new AppSettings()));
        Assert.False(new ArtistPlan([], [], 0).IsCurrentFor(S()));   // 바탕을 모르는 계획
    }
}
