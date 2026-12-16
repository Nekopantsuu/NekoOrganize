using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;
using static NekoOrganize.Core.Tests.ShelfTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>작가 폴더 방식 — 2026-12-16 재검토에서 재현된 문제들이 다시 생기지 않게 붙듦. 임시 폴더의 가짜 작품과 손으로 만든 줄로 돎(그림·모델 없음).
/// 기다리는 판은 제 번역(또는 그것을 담은 판)으로만 풀려나고, 번역 중인 원본은 결과가 판정에 못 들어도 안 옮기고, 번역 안 한 결과는 번역판이 아니어야 함.</summary>
public class PipelineRunnerArtistReviewTests
{
    private static PipelineRunner ArtistRunner(TempDir t)
    {
        var runner = Runner(t, new AppSettings { UseArtistMode = true, ArtistRoots = t.At("root") });
        runner.HashPageOverride = FakeHash;
        return runner;
    }

    private static ArtistPlanItem ItemOf(ArtistPlan plan, string name) => plan.Groups.SelectMany(g => g.Items).Single(i => i.Item.Book.Name == name);

    // B2-I1 (a): 단행본 m이 두 화를 한 묶음으로 이음 — u2(3쪽)는 u1_neko와 한 쪽도 안 맞는데 풀려나는가
    [Fact]
    public void R1a_WaitingNotHeldByTheNekoKeeper_ThreePages()
    {
        var plan = ArtistPlanner.Plan([
            Shelf("u1", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u1_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u1"),
            Shelf("m", ShelfKind.Copy, BookClass.Translated, Ids(1, 10).Concat(Ids(20, 3)), "번역"),
            Shelf("u2", ShelfKind.Waiting, BookClass.Uncensored, Ids(20, 3), "무검열"),
        ], 90, true);

        var u2 = ItemOf(plan, "u2");
        Assert.True(u2.Action == ArtistAction.Wait, $"u2: {u2.Action}, NeedsReview={u2.NeedsReview}, keeper={u2.Keeper?.Name}, matched={u2.Match?.Matched}, groups={plan.Groups.Count}");
    }

    // B2-I1: 10쪽 가운데 7쪽만 남는 결과에 있는(70% < 90%) 기다림 판
    [Fact]
    public void R1b_WaitingSeventyPercentInTheNekoKeeper()
    {
        var plan = ArtistPlanner.Plan([
            Shelf("u1", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u1_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u1"),
            Shelf("m", ShelfKind.Copy, BookClass.Translated, Ids(1, 13), "번역"),
            Shelf("w", ShelfKind.Waiting, BookClass.Uncensored, Ids(4, 10), "무검열"),
        ], 90, true);

        var w = ItemOf(plan, "w");
        Assert.True(w.Action == ArtistAction.Wait, $"w: {w.Action}, NeedsReview={w.NeedsReview}, keeper={w.Keeper?.Name}, matched={w.Match?.Matched}, groups={plan.Groups.Count}");
    }

    // B2-I1 (c): 두 화가 다 번역됨 — u2의 근거가 제 결과인가
    [Fact]
    public void R1c_TwoTranslatedChapters_EachSourceLeavesWithItsOwnResult()
    {
        var plan = ArtistPlanner.Plan([
            Shelf("u1", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 10), "무검열"),
            Shelf("u1_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 10), "무검열", sourceName: "u1"),
            Shelf("m", ShelfKind.Copy, BookClass.Translated, Ids(1, 10).Concat(Ids(20, 10)), "번역"),
            Shelf("u2", ShelfKind.Waiting, BookClass.Uncensored, Ids(20, 10), "무검열"),
            Shelf("u2_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(20, 10), "무검열", sourceName: "u2"),
        ], 90, true);

        var u2 = ItemOf(plan, "u2");
        Assert.True(u2.Keeper?.Name == "u2_neko" && !u2.NeedsReview, $"u2: {u2.Action}, NeedsReview={u2.NeedsReview}, Linked={u2.Linked}, keeper={u2.Keeper?.Name}");
    }

    // B2-I2: 번역 중인 결과가 2쪽뿐이라 판정에서 빠짐 — 원본(받은 판)이 붙잡히는가
    [Fact]
    public void R2a_SourceOfAnInProgressResultWithTwoPages_PlanLevel()
    {
        var plan = ArtistPlanner.Plan([
            Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 10), "미번역"),
            Shelf("r_neko", ShelfKind.Result, BookClass.Translated, Ids(1, 2), "미번역", state: NekoState.InProgress, sourceName: "r", sourceOrigin: "미번역"),
        ], 90, true);

        var r = ItemOf(plan, "r");
        Assert.True(r.Action == ArtistAction.InProgress, $"r: {r.Action}, NeedsReview={r.NeedsReview}, skipped={string.Join(",", plan.Skipped.Select(s => s.Book.Name + ":" + s.Reason))}");
    }

    // B1-I1: 디스크에서 — 미번역\r(6쪽)을 번역 중, r\r_neko에 2쪽
    [Fact]
    public async Task R2b_RawCopyBeingTranslated_WithTwoResultPages_OnDisk()
    {
        using var t = new TempDir();
        var r = MakeFakeBook(t.At("root", "A", "미번역", "r"), 1, 6);
        MakeFakeResult(r, Path.Combine(r, "r_neko"), 1, 2);
        using var runner = ArtistRunner(t);

        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        var item = ItemOf(plan, "r");
        Assert.True(!item.Moves, $"r: {item.Action}, NeedsReview={item.NeedsReview}, skipped={string.Join(",", plan.Skipped.Select(s => s.Book.Name + ":" + s.Reason))}");
    }

    // B1-I1: 결과 폴더에 .neko만 있음(쪽 0장) — 원본이 폴더째 완료로 가는가
    [Fact]
    public async Task R2c_EmptyResultInsideARawCopy_OnDisk()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        var r = MakeFakeBook(Path.Combine(a, "미번역", "r"), 1, 6);
        Directory.CreateDirectory(Path.Combine(r, "r_neko", ".neko"));
        File.WriteAllText(Path.Combine(r, "r_neko", ".neko", "p1_jpg.mask.json"), "{}");
        using var runner = ArtistRunner(t);

        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var item = ItemOf(plan, "r");
        var before = $"r: {item.Action}, NeedsReview={item.NeedsReview}";
        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves.Where(i => !i.NeedsReview)], new ListProgress(), CancellationToken.None);

        Assert.True(!item.Moves, $"{before} → moved {result.Moved}, 완료\\r\\r_neko 있음={Directory.Exists(Path.Combine(a, "완료", "r", "r_neko"))}, 제자리 r_neko 있음={Directory.Exists(Path.Combine(r, "r_neko"))}");
    }

    // B2-I3: 1회차 {u 기다림, d 받은 무검열 번역판, r 미번역} → 번역 뒤 2회차에 u가 학습으로 가는가
    [Fact]
    public async Task R3_TrainingPairSplitAcrossRuns()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "r"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "d [uncensored]"), 1, 5);
        var u = MakeFakeBook(Path.Combine(a, "무검열", "u"), 1, 5);
        string first;
        using (var one = ArtistRunner(t))
        {
            var plan = await one.RunArtistAsync(new ListProgress(), CancellationToken.None);
            first = string.Join(", ", plan.Groups.SelectMany(g => g.Items).Select(i => $"{i.Item.Book.Name}:{i.Action}"));
            await one.ApplyArtistAsync(plan, [.. plan.Moves.Where(i => !i.NeedsReview)], new ListProgress(), CancellationToken.None);
        }
        MakeFakeResult(u, Path.Combine(a, "무검열", "번역완료", "u_neko"), 1, 2, 3, 4, 5);
        using var two = ArtistRunner(t);

        var next = await two.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var second = string.Join(", ", next.Groups.SelectMany(g => g.Items).Select(i => $"{i.Item.Book.Name}:{i.Action}{(i.NeedsReview ? "(review)" : "")}"));
        await two.ApplyArtistAsync(next, [.. next.Moves.Where(i => !i.NeedsReview)], new ListProgress(), CancellationToken.None);
        var pairs = TrainingPairs.Load(Path.Combine(a, "학습", "u"));
        var folders = pairs == null ? "(기록 없음)" : string.Join(", ", pairs.Versions.Select(v => $"{v.Side}:{v.Folder ?? "null"}"));

        Assert.True(Directory.Exists(Path.Combine(a, "학습", "u", "무검열")),
            $"1회차 [{first}] / 2회차 [{second}] / pairs 판 [{folders}] / 중복\\무검열\\u 있음={Directory.Exists(Path.Combine(a, "중복", "무검열", "u"))}");
    }

    // C-I1: 기본 체크대로 정리한 뒤, 남은 확인 필요 줄을 같은 계획으로 정리
    [Fact]
    public async Task R4_SecondApplyOfTheSamePlan_ReviewLineAfterItsKeeperMoved()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "번역", "t"), 1, 42);
        MakeFakeBook(Path.Combine(a, "미번역", "r"), 1, 46);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var r = ItemOf(plan, "r");
        var shape = $"t:{ItemOf(plan, "t").Action}, r:{r.Action} review={r.NeedsReview}";
        var one = await runner.ApplyArtistAsync(plan, [.. plan.Moves.Where(i => !i.NeedsReview)], new ListProgress(), CancellationToken.None);
        var progress = new ListProgress();

        var two = await runner.ApplyArtistAsync(plan, [r], progress, CancellationToken.None);

        var errors = string.Join(" / ", progress.Items.Where(p => p.Error != null).Select(p => p.Error));
        Assert.True((two.Moved, two.Failed) == (1, 0), $"{shape} / 1차 ({one.Moved},{one.Failed}) / 2차 ({two.Moved},{two.Failed}) / 오류: {errors}");
    }

    // A-I1: 폴더째 옮기는데 안의 쪽을 누가 잠깐 쥠 — 다시 해 보는가
    [Fact]
    public async Task R5_WholeFolderMove_FileInsideHeldForAMoment()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        var book = MakeFakeBook(Path.Combine(a, "번역", "t"), 1, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        string raw;
        using (new FileStream(Path.Combine(book, "p1.jpg"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var ex = Record.Exception(() => Directory.Move(book, book + "-x"));
            raw = ex == null ? "no exception" : $"{ex.GetType().Name} 0x{ex.HResult:X8}";
        }
        if (Directory.Exists(book + "-x")) Directory.Move(book + "-x", book);
        var held = new FileStream(Path.Combine(book, "p1.jpg"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = new Thread(() => { Thread.Sleep(150); held.Dispose(); });
        release.Start();
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);
        release.Join();

        var errors = string.Join(" / ", progress.Items.Where(p => p.Error != null).Select(p => p.Error));
        Assert.True((result.Moved, result.Failed) == (1, 0), $"쪽을 쥔 채 Directory.Move: {raw} / 결과 ({result.Moved},{result.Failed}) / 오류: {errors}");
    }

    // A-I2: 찾은 뒤에 NekoManga가 번역을 시작함(작품 안에 결과 폴더가 생김) — 정리가 옮기는가
    [Fact]
    public async Task R6_ResultAppearedInsideABookSinceTheFind()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        var x = MakeFakeBook(Path.Combine(a, "미번역", "x"), 1, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        MakeFakeResult(x, Path.Combine(x, "x_neko"), 1, 2);
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

        Assert.True((result.Moved, result.Failed) == (0, 1),
            $"결과 ({result.Moved},{result.Failed}) / 미번역/x 쪽 수={(Directory.Exists(x) ? Directory.GetFiles(x, "*.jpg").Length : -1)} / 완료/x 쪽 수={(Directory.Exists(Path.Combine(a, "완료", "x")) ? Directory.GetFiles(Path.Combine(a, "완료", "x"), "*.jpg").Length : -1)} / x_neko 제자리={Directory.Exists(Path.Combine(x, "x_neko"))} / 완료/x/x_neko={Directory.Exists(Path.Combine(a, "완료", "x", "x_neko"))}");
    }

    // B1-I2: 검열 제거만 한 결과(식자 기록이 없음)는 번역판이 아님 — 사람이 번역한 판을 밀어내지 않음
    [Fact]
    public async Task ResultWithoutLetterRecords_IsNotATranslation_AndDoesNotDisplaceTheTranslatedCopy()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        var r = MakeFakeBook(Path.Combine(a, "미번역", "r"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "t"), 1, 5);
        MakeFakeResult(r, Path.Combine(a, "미번역", "out", "r_neko"), 1, 2, 3, 4, 5);
        foreach (var letters in Directory.GetFiles(Path.Combine(a, "미번역", "out", "r_neko", ".neko"), "*.json")) File.Delete(letters);
        using var runner = ArtistRunner(t);

        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(BookClass.Raw, ItemOf(plan, "r_neko").Item.Book.Class);
        Assert.Equal(ArtistAction.ToDone, ItemOf(plan, "t").Action);
    }
}
