using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;
using static NekoOrganize.Core.Tests.ShelfTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 작가 폴더 방식 — 모음 폴더의 작가 폴더마다 찾고(완료·중복·학습·기다림), 고른 줄을 묶음 한 덩어리로 옮김. 임시 폴더의 가짜 작품으로 돎(지문은 대역, 그림은 안 읽음).
/// 묶음의 한 줄이라도 못 옮기면 그 묶음은 하나도 안 옮겨져야 하고, 완료의 같은 이름은 덮지 않고, NekoManga 결과를 안 옮기면 그 원본도 안 옮김.</summary>
public class PipelineRunnerArtistTests
{
    /// <summary>작가 폴더 방식 러너 (캐시는 임시 폴더, 시각은 고정, 지문은 FakeHash).</summary>
    private static PipelineRunner ArtistRunner(TempDir t, AppSettings? settings = null)
    {
        var runner = Runner(t, settings ?? new AppSettings { UseArtistMode = true, ArtistRoots = t.At("root") });
        runner.HashPageOverride = FakeHash;
        return runner;
    }

    /// <summary>작가 A: 미번역\r · 번역\t · 무검열\u + 무검열\번역완료\u_neko(끝남) · 무검열\w(결과 없음). 모두 쪽 5장.</summary>
    private static string ArtistA(TempDir t, bool withResult = true)
    {
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "r"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "t"), 1, 5);
        var u = MakeFakeBook(Path.Combine(a, "무검열", "u"), 1, 5);
        if (withResult) MakeFakeResult(u, Path.Combine(a, "무검열", "번역완료", "u_neko"), 1, 2, 3, 4, 5);
        MakeFakeBook(Path.Combine(a, "무검열", "w"), 30, 5);
        return a;
    }

    private static ArtistPlanItem ItemOf(ArtistPlan plan, string name) => plan.Groups.SelectMany(g => g.Items).Single(i => i.Item.Book.Name == name);
    private static ArtistAction Act(ArtistPlan plan, string name) => ItemOf(plan, name).Action;

    [Fact]
    public async Task RunArtist_FindsDoneDuplicateTrainingAndWaiting()
    {
        using var t = new TempDir();
        ArtistA(t);
        using var runner = ArtistRunner(t);

        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(ArtistAction.ToDone, Act(plan, "u_neko"));
        Assert.Equal(ArtistAction.ToTraining, Act(plan, "t"));
        Assert.Equal(ArtistAction.ToTraining, Act(plan, "r"));
        Assert.Equal(ArtistAction.ToTraining, Act(plan, "u"));
        Assert.Equal(ArtistAction.Wait, Act(plan, "w"));
        Assert.Equal(ArtistPlan.BasisOf(new AppSettings { UseArtistMode = true, ArtistRoots = t.At("root") }), plan.Basis);
        Assert.Equal(5, plan.BookCount);
    }

    [Fact]
    public async Task RunArtist_OtherLanguageCopy_GoesBehindTheJapaneseOne_OnlyWhenLanguageSortIsOn()
    {
        // 언어로 나누기를 안 켠 사용자의 결과는 그대로여야 함 (미번역\영어는 그냥 하위 폴더)
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "영어", "en"), 1, 6);
        MakeFakeBook(t.At("root", "A", "미번역", "ja"), 1, 5);
        using var off = ArtistRunner(t, new AppSettings { UseArtistMode = true, ArtistRoots = t.At("root"), MinSharedPercent = 80 });
        using var on = ArtistRunner(t, new AppSettings { UseArtistMode = true, UseLanguageSort = true, ArtistRoots = t.At("root"), MinSharedPercent = 80 });

        var before = await off.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var after = await on.RunArtistAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(ArtistAction.ToDone, Act(before, "en"));   // 쪽이 더 많은 판
        Assert.Equal(ArtistAction.ToDuplicate, Act(before, "ja"));
        Assert.Equal(ArtistAction.ToDone, Act(after, "ja"));    // 일본어 판이 앞
        Assert.Equal(ArtistAction.ToDuplicate, Act(after, "en"));
    }

    [Fact]
    public async Task RunArtist_SamePicturesUnderTwoArtists_AreNeverGrouped()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "x"), 1, 5);
        MakeFakeBook(t.At("root", "B", "번역", "y"), 1, 5);
        using var runner = ArtistRunner(t);

        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(2, plan.Groups.Count);
        Assert.Equal(ArtistAction.ToDone, Act(plan, "x"));
        Assert.Equal(ArtistAction.ToDone, Act(plan, "y"));
    }

    [Fact]
    public async Task ApplyArtist_MovesIntoDoneDuplicateTraining_AndWritesRecords()
    {
        using var t = new TempDir();
        var a = ArtistA(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

        Assert.Equal((4, 0), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "완료", "u")));                       // 결과가 원본 이름으로
        Assert.True(File.Exists(Path.Combine(a, "완료", "u", ".neko", "p1.owner")));       // .neko 같이
        Assert.True(Directory.Exists(Path.Combine(a, "학습", "u", "무검열")));
        Assert.True(Directory.Exists(Path.Combine(a, "학습", "u", "검열", "번역")));
        Assert.True(Directory.Exists(Path.Combine(a, "학습", "u", "검열", "미번역")));
        Assert.True(Directory.Exists(Path.Combine(a, "무검열", "w")));                      // 기다림은 그대로
        Assert.False(Directory.Exists(Path.Combine(a, "무검열", "u")));
        Assert.True(ShelfTestHelpers.LoadDone(Path.Combine(a, "완료"))["u"].Neko);
        Assert.Equal(BookClass.UncensoredTranslated, ShelfTestHelpers.LoadDone(Path.Combine(a, "완료"))["u"].Class);
        var pairs = TrainingPairs.Load(Path.Combine(a, "학습", "u"))!;
        Assert.Equal(3, pairs.Versions.Count);
        Assert.Equal("무검열", pairs.Versions.Single(v => v.Side == "uncensored").Folder);
        Assert.Equal(2, pairs.Pairs.Count);
        Assert.All(pairs.Pairs, p => Assert.Equal(5, p.Pages.Count));
        Assert.Contains(pairs.Pairs[0].Pages, p => p is { Censored: "p1.jpg", Uncensored: "p1.jpg" });
        Assert.Equal(3, HoldFolder.ReadRecords(Path.Combine(a, "학습")).Count);
        Assert.Equal(4, progress.Items.Count(p => p is { Phase: JobPhase.Apply, Done: true, Error: null }));
        Assert.Equal(Path.Combine(a, "완료", "u"), progress.Items.Single(p => p.Item == Path.Combine(a, "무검열", "번역완료", "u_neko")).MovedTo);
        Assert.Contains(Path.Combine(a, "완료"), result.RunDirs);
        Assert.Contains(Path.Combine(a, "학습"), result.RunDirs);
    }

    [Fact]
    public async Task AfterApplying_FindingAgain_LeavesDoneAsIs_AndMovesNothing()
    {
        using var t = new TempDir();
        ArtistA(t);
        using (var runner = ArtistRunner(t))
        {
            var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
            await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);
        }
        using var again = ArtistRunner(t);

        var next = await again.RunArtistAsync(new ListProgress(), CancellationToken.None);

        Assert.Empty(next.Moves);
        Assert.Equal(ArtistAction.StayDone, Act(next, "u"));
        Assert.Equal(ArtistAction.Wait, Act(next, "w"));
    }

    [Fact]
    public async Task ApplyArtist_BooksMovedToDone_KeepTheirPrints_SoTheNextFindReadsNoPage()
    {
        // 완료는 다음 찾기도 훑음 → 정리가 지문을 새 자리로 옮겨 적었으면 쪽을 다시 읽지 않음 (중복으로 간 판은 훑지 않음)
        using var t = new TempDir();
        TwoCopies(t);
        var read = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var runner = ArtistRunner(t);
        runner.HashPageOverride = path => { read.Add(path); return FakeHash(path); };
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);
        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(t.At("root", "A", ArtistNames.DoneFolder, "가")));
        read.Clear();

        await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        Assert.Empty(read);
    }

    [Fact]
    public async Task ApplyArtist_WaitingFirstThenTranslated_FillsTheSameWorkFolder()
    {
        using var t = new TempDir();
        var a = ArtistA(t, withResult: false);
        using (var first = ArtistRunner(t))
        {
            var plan = await first.RunArtistAsync(new ListProgress(), CancellationToken.None);
            Assert.Equal(ArtistAction.ToDone, Act(plan, "t"));
            Assert.Equal(ArtistAction.ToTraining, Act(plan, "r"));
            Assert.Equal(ArtistAction.Wait, Act(plan, "u"));
            await first.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);
        }
        Assert.True(Directory.Exists(Path.Combine(a, "완료", "t")));
        Assert.True(Directory.Exists(Path.Combine(a, "학습", "u", "검열", "미번역")));
        // 원본을 NekoManga로 다 번역함
        MakeFakeResult(Path.Combine(a, "무검열", "u"), Path.Combine(a, "무검열", "번역완료", "u_neko"), 1, 2, 3, 4, 5);
        using var second = ArtistRunner(t);

        var next = await second.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var result = await second.ApplyArtistAsync(next, [.. next.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((3, 0), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "완료", "u")));
        Assert.False(Directory.Exists(Path.Combine(a, "완료", "t")));
        Assert.True(Directory.Exists(Path.Combine(a, "학습", "u", "검열", "완료")));         // 완료에서 밀려난 검열판 (판 폴더 = 완료)
        Assert.True(Directory.Exists(Path.Combine(a, "학습", "u", "무검열")));
        var pairs = TrainingPairs.Load(Path.Combine(a, "학습", "u"))!;
        Assert.Equal(3, pairs.Versions.Count);                                              // r(1회차) · u · t(2회차)
        Assert.Equal("무검열", pairs.Versions.Single(v => v.Side == "uncensored").Folder);    // 1회차에 비어 있던 자리가 채워짐
        Assert.Equal(2, pairs.Pairs.Count);
    }

    [Fact]
    public async Task ApplyArtist_DoneNameTaken_FailsTheWholeGroup_NothingMoves()
    {
        using var t = new TempDir();
        var a = ArtistA(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        LibraryTestHelpers.MakeBook(Path.Combine(a, "완료", "u"), 2);   // 찾은 뒤 사용자가 같은 이름을 넣음
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

        Assert.Equal((0, 4), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "무검열", "번역완료", "u_neko")));
        Assert.True(Directory.Exists(Path.Combine(a, "무검열", "u")));
        Assert.True(Directory.Exists(Path.Combine(a, "번역", "t")));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "r")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(a, "완료", "u")).Length);   // 덮지 않음
        Assert.All(progress.Items, p => Assert.NotNull(p.Error));
        Assert.Contains(progress.Items, p => p.Error!.Contains("완료에 같은 이름이 이미 있다냥"));
    }

    [Fact]
    public async Task ApplyArtist_TargetWouldPass260_FailsTheGroup_NothingMoves()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        // 기다리는 원본의 쪽 경로가 257자 → 학습 자리(학습\<이름>\검열\미번역)는 260자를 넘음
        int pad = 257 - Path.Combine(a, "무검열", "", "p1.jpg").Length;
        var longName = new string('가', pad);
        MakeFakeBook(Path.Combine(a, "미번역", "r"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "t"), 1, 5);
        MakeFakeBook(Path.Combine(a, "무검열", longName), 1, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        Assert.Equal(ArtistAction.ToTraining, Act(plan, "r"));

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 2), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "번역", "t")));   // 먼저 옮긴 완료도 되돌림
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "r")));
        Assert.False(Directory.Exists(Path.Combine(a, "완료", "t")));
    }

    [Fact]
    public async Task ApplyArtist_SourceChosenWithoutItsResult_IsNotMoved()
    {
        using var t = new TempDir();
        var a = ArtistA(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves.Where(i => i.Item.Book.Name != "u_neko")], progress, CancellationToken.None);

        Assert.True(Directory.Exists(Path.Combine(a, "무검열", "u")));
        Assert.True(Directory.Exists(Path.Combine(a, "무검열", "번역완료", "u_neko")));
        var u = progress.Items.Single(p => p.Item == Path.Combine(a, "무검열", "u"));
        Assert.Contains("번역 결과를 완료로 옮기지 않아서 원본도 그대로 뒀다냥", u.Error);
        // 결과에 밀려나는 검열판(r·t)도 결과가 완료로 안 가면 그대로 둠
        foreach (var name in new[] { Path.Combine("미번역", "r"), Path.Combine("번역", "t") })
        {
            Assert.True(Directory.Exists(Path.Combine(a, name)));
            Assert.Contains("남길 판을 완료로 옮기지 않아서 이 판도 그대로 뒀다냥", progress.Items.Single(p => p.Item == Path.Combine(a, name)).Error);
        }
        Assert.Equal((0, 3), (result.Moved, result.Failed));
    }

    [Fact]
    public async Task ApplyArtist_MoveFailsMidGroup_UndoesTheGroup()
    {
        using var t = new TempDir();
        var a = ArtistA(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        int calls = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) =>
            ++calls == 2 ? throw new IOException("막힘") : HoldFolder.MoveTo(book, keeper, target, now);

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 4), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "무검열", "번역완료", "u_neko")));   // 첫 옮김(완료로)이 되돌려짐
        Assert.False(Directory.Exists(Path.Combine(a, "완료")));                           // 되돌리며 만든 빈 폴더도 치움
        Assert.True(Directory.Exists(Path.Combine(a, "번역", "t")));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "r")));
        Assert.True(Directory.Exists(Path.Combine(a, "무검열", "u")));
    }

    [Fact]
    public async Task ApplyArtist_BookChangedSinceTheFind_FailsOnlyItsGroup()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "가"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "가"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "나"), 101, 5);
        MakeFakeBook(Path.Combine(a, "번역", "나"), 101, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        File.WriteAllBytes(Path.Combine(a, "미번역", "가", "p99.jpg"), new byte[3]);   // 찾은 뒤 쪽이 늘어남

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((2, 2), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "번역", "가")));     // 그 묶음은 하나도 안 옮김
        Assert.True(Directory.Exists(Path.Combine(a, "완료", "나")));     // 다른 묶음은 옮김
        Assert.True(Directory.Exists(Path.Combine(a, "중복", "미번역", "나")));
    }

    /// <summary>작가 A: 미번역\가 · 번역\가 (같은 그림 5쪽) → 번역 가는 완료로, 미번역 가는 중복으로 (근거 = 번역 가)</summary>
    private static string TwoCopies(TempDir t)
    {
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "가"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "가"), 1, 5);
        return a;
    }

    [Fact]
    public async Task ApplyArtist_StayingDoneChangedSinceTheFind_NothingIsEvenTried()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "가"), 1, 5);
        MakeFakeBook(Path.Combine(a, "완료", "가"), 1, 5);
        ShelfTestHelpers.AppendDone(Path.Combine(a, "완료"), new DoneEntry("가", BookClass.Translated, @"D:\x\번역\가", "2026-12-15T10:00:00"));
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        File.WriteAllBytes(Path.Combine(a, "완료", "가", "p99.jpg"), new byte[3]);   // 찾은 뒤 남는 완료 작품(근거)의 쪽이 늘어남
        int moves = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) => { moves++; return HoldFolder.MoveTo(book, keeper, target, now); };
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(0, moves);   // 옮겼다 되돌리는 것이 아니라 처음부터 안 옮김
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "가")));
        Assert.Contains(progress.Items, p => p.Error?.Contains("찾은 뒤에 작품이 바뀌었다냥") == true);
    }

    [Fact]
    public async Task ApplyArtist_KeeperGoneAfterTheMoves_TheGroupIsUndone()
    {
        using var t = new TempDir();
        var a = TwoCopies(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        int calls = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) =>
        {
            // 두 번째 옮김(떠나는 판)을 하다가 완료로 간 근거 판의 쪽이 사라짐
            if (++calls == 2) File.Delete(Path.Combine(a, "완료", "가", "p1.jpg"));
            return HoldFolder.MoveTo(book, keeper, target, now);
        };
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

        Assert.Equal((0, 2), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "가")));   // 떠나는 판은 제자리로
        Assert.True(Directory.Exists(Path.Combine(a, "번역", "가")));     // 근거 판도 제자리로
        Assert.Contains(progress.Items, p => p.Error!.Contains("옮기고 보니 남길 판이 바뀌었거나 없어졌다냥"));
    }

    [Fact]
    public async Task ApplyArtist_KeeperIsTheSameFolderThroughAJunction_NothingMoves()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "x"), 1, 5);
        var done = Path.Combine(a, "완료");
        LibraryTestHelpers.MakeJunction(done, Path.Combine(a, "미번역"));   // 완료가 미번역을 가리킴 → 같은 작품이 완료 작품과 받은 판으로 두 번 잡힘
        try
        {
            using var runner = ArtistRunner(t);
            var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
            var progress = new ListProgress();

            var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

            Assert.Equal(0, result.Moved);
            Assert.True(Directory.Exists(Path.Combine(a, "미번역", "x")));
            Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "미번역", "x")).Length);
            Assert.Contains(progress.Items, p => p.Error!.Contains("남길 작품과 같은 폴더다냥"));
        }
        finally { Directory.Delete(done); }
    }

    [Fact]
    public async Task ApplyArtist_ResultInsideItsSource_TheSourceMovesAsAWholeFolder()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "번역", "t"), 1, 5);
        var u = MakeFakeBook(Path.Combine(a, "무검열", "u"), 1, 5);
        MakeFakeResult(u, Path.Combine(u, "u_neko"), 1, 2, 3, 4, 5);   // NekoManga 기본 자리
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((3, 0), (result.Moved, result.Failed));
        Assert.True(File.Exists(Path.Combine(a, "완료", "u", ".neko", "p1.owner")));
        Assert.False(Directory.Exists(u));                                                   // 빈 원본 폴더가 남지 않음
        Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "학습", "u", "무검열")).Length);
        Assert.Equal(HoldFolder.ModeFolder, HoldFolder.ReadRecords(Path.Combine(a, "학습")).Single(r => r.From == u).Mode);
    }

    [Fact]
    public async Task ApplyArtist_UnexpectedErrorMidGroup_UndoesTheGroup_AndRethrows()
    {
        using var t = new TempDir();
        var a = TwoCopies(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        int calls = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) =>
            ++calls == 2 ? throw new ArgumentException("뜻밖") : HoldFolder.MoveTo(book, keeper, target, now);

        await Assert.ThrowsAsync<ArgumentException>(() => runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None));

        Assert.True(Directory.Exists(Path.Combine(a, "번역", "가")));   // 먼저 옮긴 것을 되돌림
        Assert.False(Directory.Exists(Path.Combine(a, "완료")));
    }

    [Fact]
    public async Task ApplyArtist_DoneLeavingWithoutItsReplacement_IsNotMoved()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "완료", "가"), 1, 5);
        ShelfTestHelpers.AppendDone(Path.Combine(a, "완료"), new DoneEntry("가", BookClass.Raw, @"D:\x\미번역\가", "2026-12-15T10:00:00"));
        MakeFakeBook(Path.Combine(a, "번역", "가"), 1, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var leaving = plan.Moves.Single(i => i.Action == ArtistAction.ToDuplicate);   // 완료의 미번역판
        var progress = new ListProgress();

        // 들어올 번역판(완료로)은 고르지 않고 떠날 완료 작품만 고름
        var result = await runner.ApplyArtistAsync(plan, [leaving], progress, CancellationToken.None);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "완료", "가")));   // 완료에서 작품이 빠지지 않음
        Assert.Contains(progress.Items, p => p.Error?.Contains("남길 판을 완료로 옮기지 않아서 이 판도 그대로 뒀다냥") == true);
    }

    /// <summary>작가 A: 완료\가(미번역판, 기록 있음) · 번역\&lt;copy&gt;(같은 그림 5쪽) → 번역판은 완료로, 완료의 가는 중복으로</summary>
    private static string DoneAndABetterCopy(TempDir t, string copy)
    {
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "완료", "가"), 1, 5);
        ShelfTestHelpers.AppendDone(Path.Combine(a, "완료"), new DoneEntry("가", BookClass.Raw, @"D:\x\미번역\가", "2026-12-15T10:00:00"));
        MakeFakeBook(Path.Combine(a, "번역", copy), 1, 5);
        return a;
    }

    [Fact]
    public async Task ApplyArtist_PairsRecordTheVersionsClass_AndEachPagesDistance()
    {
        using var t = new TempDir();
        var a = ArtistA(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        var pairs = TrainingPairs.Load(Path.Combine(a, "학습", "u"))!;
        // 검열판이 번역판인지 미번역판인지 (글이 다르면 학습 짝의 차이에 글도 섞임)
        Assert.Equal(nameof(BookClass.Translated), pairs.Versions.Single(v => v.Origin == "번역").Class);
        Assert.Equal(nameof(BookClass.Raw), pairs.Versions.Single(v => v.Origin == "미번역").Class);
        Assert.Contains(Path.Combine(a, "무검열", "번역완료", "u_neko"), pairs.Members!);   // 학습으로 안 간 판(완료로 간 결과)도 이 작품의 판으로 적음
        Assert.All(pairs.Pairs.SelectMany(p => p.Pages), p => Assert.Equal(0, p.Distance));   // 같은 그림의 합성 쪽 → 거리 0
    }

    [Fact]
    public async Task ApplyArtist_TwoWorksWithTheSameName_GetTheirOwnTrainingFolders()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        // 무검열\x와 무삭제\x는 다른 작품 (그림이 다름), 저마다 검열판 둘
        MakeFakeBook(Path.Combine(a, "무검열", "x"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "a1"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "a2"), 1, 5);
        MakeFakeBook(Path.Combine(a, "무삭제", "x"), 30, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "b1"), 30, 5);
        MakeFakeBook(Path.Combine(a, "번역", "b2"), 30, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal(0, result.Failed);
        // 학습 폴더마다 한 작품의 판만 (a1과 그 짝 무검열\x, b1과 그 짝 무삭제\x)
        var sets = new[] { "x", "x (2)" }.Select(n => TrainingPairs.Load(Path.Combine(a, "학습", n))!.Versions.Select(v => v.Id).Order().ToList()).ToList();
        Assert.Contains(sets, s => s.SequenceEqual([Path.Combine(a, "무검열", "x"), Path.Combine(a, "미번역", "a1")]));
        Assert.Contains(sets, s => s.SequenceEqual([Path.Combine(a, "무삭제", "x"), Path.Combine(a, "미번역", "b1")]));
    }

    [Fact]
    public async Task ApplyArtist_GroupWithoutTrainingLines_IgnoresALockedTrainingRecord()
    {
        // 학습으로 가는 줄이 없는 묶음은 학습 기록을 읽지 않음 — 같은 이름의 학습 기록이 잠겨도 실패하지 않음
        using var t = new TempDir();
        var a = TwoCopies(t);
        var work = Path.Combine(a, "학습", "가");
        TrainingPairs.Merge(work, "가", [new PairVersion(@"D:\x\번역\가", null, @"D:\x\번역\가", "censored", "censored", "번역")], []);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        ApplyResult result;
        using (new FileStream(Path.Combine(work, TrainingPairs.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
            result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
    }

    [Fact]
    public async Task ApplyArtist_DoneLeaving_DropsItsDoneRecord()
    {
        using var t = new TempDir();
        var a = DoneAndABetterCopy(t, "나");
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.Equal(["나"], ShelfTestHelpers.LoadDone(Path.Combine(a, "완료")).Keys);   // 떠난 완료 작품의 줄은 지움 (나중에 같은 이름이 판을 물려받지 않게)
    }

    [Fact]
    public async Task ApplyArtist_DoneReplacedByASameNamedBetterCopy_SwapsThem()
    {
        using var t = new TempDir();
        var a = DoneAndABetterCopy(t, "가");
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "중복", "완료", "가")));   // 옛 완료 판
        Assert.Equal(BookClass.Translated, ShelfTestHelpers.LoadDone(Path.Combine(a, "완료"))["가"].Class);   // 같은 이름의 새 판 (지운 뒤 적음)
    }

    [Fact]
    public async Task ApplyArtist_DoneRecordLocked_TheMovesStay_AndEachLineWarns()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "번역", "가"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "나"), 30, 5);
        Directory.CreateDirectory(Path.Combine(a, "완료"));
        ShelfTestHelpers.AppendDone(Path.Combine(a, "완료"), new DoneEntry("옛", BookClass.Raw, @"D:\x\옛", "2026-12-15T10:00:00"));
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        var progress = new ListProgress();

        ApplyResult result;
        using (new FileStream(Path.Combine(a, "완료", DoneShelf.RecordFile), FileMode.Open, FileAccess.Read, FileShare.Delete))
            result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
        foreach (var name in new[] { "가", "나" })
            Assert.Contains(progress.Items, p => p.Item == Path.Combine(a, "번역", name) && p.Warning?.Contains("옮겼지만 기록을 쓰지 못했다냥") == true);
        Assert.Equal(["옛"], ShelfTestHelpers.LoadDone(Path.Combine(a, "완료")).Keys);   // 잠긴 기록은 안 치움
    }

    [Fact]
    public async Task ApplyArtist_DoneNameTakenBeforeTheMove_NothingIsEvenTried()
    {
        using var t = new TempDir();
        var a = DoneAndABetterCopy(t, "나");
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        Directory.CreateDirectory(Path.Combine(a, "완료", "나"));
        File.WriteAllText(Path.Combine(a, "완료", "나", "메모.txt"), "");   // 찾은 뒤 같은 이름의 폴더가 생김
        int moves = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) => { moves++; return HoldFolder.MoveTo(book, keeper, target, now); };
        var progress = new ListProgress();

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, CancellationToken.None);

        Assert.Equal((0, 2), (result.Moved, result.Failed));
        Assert.Equal(0, moves);   // 완료를 떠나는 판을 옮겼다 되돌리지 않고 처음부터 안 옮김
        Assert.Contains(progress.Items, p => p.Error?.Contains("완료에 같은 이름이 이미 있다냥") == true);
    }

    [Fact]
    public async Task ApplyArtist_TargetWouldPass260_NothingIsEvenTried()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        int pad = 257 - Path.Combine(a, "무검열", "", "p1.jpg").Length;   // 학습 자리(학습\<이름>\검열\미번역)가 260자를 넘음
        MakeFakeBook(Path.Combine(a, "미번역", "r"), 1, 5);
        MakeFakeBook(Path.Combine(a, "번역", "t"), 1, 5);
        MakeFakeBook(Path.Combine(a, "무검열", new string('가', pad)), 1, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        int moves = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) => { moves++; return HoldFolder.MoveTo(book, keeper, target, now); };

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 2), (result.Moved, result.Failed));
        Assert.Equal(0, moves);   // 완료로 갈 판을 옮겼다 되돌리지 않음
    }

    [Fact]
    public async Task ApplyArtist_BugInsideTheMove_IsNotTakenForALineFailure()
    {
        using var t = new TempDir();
        var a = TwoCopies(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        runner.ArtistMoveOverride = (_, _, _, _) => throw new InvalidOperationException("버그");

        // 코드의 버그는 "못 옮긴 줄"로 삼키지 않고 올림 (화면이 오류로 기록)
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None));
        Assert.True(Directory.Exists(Path.Combine(a, "번역", "가")));
    }

    [Fact]
    public async Task ApplyArtist_UnexpectedErrorAndTheUndoFails_SaysWhatWasLeftWhere()
    {
        using var t = new TempDir();
        var a = TwoCopies(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        int calls = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) =>
        {
            if (++calls == 1) return HoldFolder.MoveTo(book, keeper, target, now);
            Directory.CreateDirectory(Path.Combine(a, "번역", "가"));   // 먼저 옮긴 판의 원래 자리가 막혀 되돌리지 못함
            throw new ArgumentException("뜻밖");
        };

        var error = await Assert.ThrowsAnyAsync<Exception>(() => runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None));

        Assert.Contains(Path.Combine(a, "완료", "가"), error.Message);
        Assert.IsType<ArgumentException>(error.InnerException);
    }

    [Fact]
    public async Task ApplyArtist_FailedGroup_KeepsAnEmptyDoneFolderThatWasAlreadyThere()
    {
        using var t = new TempDir();
        var a = TwoCopies(t);
        Directory.CreateDirectory(Path.Combine(a, "완료"));   // 사용자가 미리 만든 빈 완료 폴더
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        int calls = 0;
        runner.ArtistMoveOverride = (book, keeper, target, now) =>
            ++calls == 2 ? throw new IOException("막힘") : HoldFolder.MoveTo(book, keeper, target, now);

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 2), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "완료")));   // 이 묶음이 만든 것이 아니면 비어도 둠
    }

    [Fact]
    public async Task ApplyArtist_MoveFailsAfterMakingItsFolder_LeavesNoNewEmptyFolder()
    {
        using var t = new TempDir();
        var a = TwoCopies(t);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        runner.ArtistMoveOverride = (_, _, target, _) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);   // 옮기려고 부모 폴더를 만든 뒤 실패
            throw new IOException("막힘");
        };

        var result = await runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 2), (result.Moved, result.Failed));
        Assert.False(Directory.Exists(Path.Combine(a, "완료")));
    }

    [Fact]
    public async Task RunArtist_GivenRoots_ThePlanIsCurrentOnlyForThoseRoots()
    {
        using var t = new TempDir();
        TwoCopies(t);
        var settings = new AppSettings { UseArtistMode = true, ArtistRoots = t.At("다른 곳") };
        using var runner = ArtistRunner(t, settings);

        var plan = await runner.RunArtistAsync([t.At("root")], new ListProgress(), CancellationToken.None);

        Assert.False(plan.IsCurrentFor(settings));   // 설정의 모음 폴더로 찾은 계획이 아님
        Assert.True(plan.IsCurrentFor(new AppSettings { UseArtistMode = true, ArtistRoots = t.At("root") }));
    }

    [Fact]
    public async Task ApplyArtist_StalePlan_IsRefused()
    {
        using var t = new TempDir();
        ArtistA(t);
        var settings = new AppSettings { UseArtistMode = true, ArtistRoots = t.At("root") };
        using var runner = ArtistRunner(t, settings);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        settings.ArtistUncensoredNames = "무검열";

        await Assert.ThrowsAsync<PipelineRefusedException>(() => runner.ApplyArtistAsync(plan, [.. plan.Moves], new ListProgress(), CancellationToken.None));
    }

    [Fact]
    public async Task RunArtist_NoRootsOrNoArtistFolders_IsRefused()
    {
        using var t = new TempDir();
        using (var none = ArtistRunner(t, new AppSettings { UseArtistMode = true }))
            await Assert.ThrowsAsync<PipelineRefusedException>(() => none.RunArtistAsync(new ListProgress(), CancellationToken.None));
        MakeFakeBook(t.At("root", "아무거나", "x"), 1, 5);   // 판 폴더가 없음
        using var noArtist = ArtistRunner(t);
        var refused = await Assert.ThrowsAsync<PipelineRefusedException>(() => noArtist.RunArtistAsync(new ListProgress(), CancellationToken.None));
        Assert.Contains("작가 폴더를 찾지 못했다냥", refused.Message);
    }

    [Fact]
    public async Task ApplyArtist_Cancelled_StopsBetweenGroups()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "가"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "나"), 101, 5);
        using var runner = ArtistRunner(t);
        var plan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var progress = new ListProgress { OnReport = _ => cts.Cancel() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.ApplyArtistAsync(plan, [.. plan.Moves], progress, cts.Token));

        Assert.Single(progress.Items);   // 첫 묶음은 옮겼고 둘째 묶음 앞에서 멈춤
        Assert.Single(Directory.GetDirectories(Path.Combine(a, "완료")));
        Assert.Single(ShelfTestHelpers.LoadDone(Path.Combine(a, "완료")));   // 멈춰도 옮긴 것의 기록은 씀 (모아 둔 기록을 finally에서)
    }

    [Fact]
    public void ArtistMoveOrder_DoneLeavesFirst_NestedResultBeforeItsSource()
    {
        var t =new ArtistPlanItem(Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 3)).Item, ArtistAction.ToDone, null, null);
        var r = new ArtistPlanItem(Shelf("r", ShelfKind.Copy, BookClass.Raw, Ids(1, 3), "미번역").Item, ArtistAction.ToTraining, null, null);
        var u = new ArtistPlanItem(Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 3), "무검열").Item, ArtistAction.ToTraining, null, null);
        var nested = new ArtistPlanItem(Shelf(Path.Combine("u", "u_neko"), ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 3), "무검열", sourceName: "u").Item, ArtistAction.ToDone, null, null);
        var done = new ArtistPlanItem(Shelf("d", ShelfKind.Done, BookClass.Translated, Ids(1, 3), "완료").Item, ArtistAction.ToTraining, null, null);

        var order = PipelineRunner.ArtistMoveOrder([t, r, u, nested, done]);

        Assert.Same(done, order[0]);
        Assert.True(order.ToList().IndexOf(nested) < order.ToList().IndexOf(u));
        Assert.True(order.ToList().IndexOf(t) < order.ToList().IndexOf(r));
        Assert.Equal(5, order.Count);

        // 둘 다 완료로 가는 권(바깥)과 그 안의 화(안쪽) — 안쪽을 먼저 옮겨야 바깥이 안쪽을 끌고 가지 않음
        var volume = new ArtistPlanItem(Shelf("권", ShelfKind.Copy, BookClass.Translated, Ids(1, 3)).Item, ArtistAction.ToDone, null, null);
        var chapter = new ArtistPlanItem(Shelf(Path.Combine("권", "화"), ShelfKind.Copy, BookClass.Translated, Ids(4, 3)).Item, ArtistAction.ToDone, null, null);
        Assert.Equal([chapter, volume], PipelineRunner.ArtistMoveOrder([volume, chapter]));
    }
}
