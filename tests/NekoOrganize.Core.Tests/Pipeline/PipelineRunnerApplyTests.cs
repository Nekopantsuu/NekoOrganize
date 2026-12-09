using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.ImageTestHelpers;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 정리 — 계획에서 치우기로 한 작품을 보관 폴더로 옮긴다. 임시 폴더의 가짜 작품으로 돈다(지문은 대역).
/// 한 작품의 실패가 다음 작품을 막지 않고, 찾은 뒤 바뀐 것은 옮기지 않는다.</summary>
public class PipelineRunnerApplyTests
{
    private static async Task<(PipelineRunner Runner, DedupePlan Plan)> Find(TempDir t, params LibraryFolder[] folders)
    {
        var runner = Runner(t);
        runner.HashPageOverride = FakeHash;
        return (runner, await runner.RunAsync(folders, new ListProgress(), CancellationToken.None));
    }

    /// <summary>무검열 폴더와 원본 폴더에 같은 작품 둘(가·나)이 든 라이브러리.</summary>
    private static LibraryFolder[] TwoWorksInTwoFolders(TempDir t)
    {
        MakeFakeBook(t.At("무검열", "가"), 1, 12);
        MakeFakeBook(t.At("무검열", "나"), 101, 12);
        MakeFakeBook(t.At("원본", "가"), 1, 12);
        MakeFakeBook(t.At("원본", "나"), 101, 12);
        return [new(BookClass.Uncensored, t.At("무검열")), new(BookClass.Raw, t.At("원본"))];
    }

    [Fact]
    public async Task Removals_AreMovedIntoTheHoldFolder_Recorded_AndReportedOneByOne()
    {
        using var t = new TempDir();
        var (runner, plan) = await Find(t, TwoWorksInTwoFolders(t));
        var progress = new ListProgress();
        using var _ = runner;

        var result = await runner.ApplyAsync([.. plan.Removals], progress, CancellationToken.None);

        var runDir = t.At("원본", "_nekoorg", "20261209-102030");
        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.Equal([runDir], result.RunDirs);
        Assert.False(Directory.Exists(t.At("원본", "가")));
        Assert.False(Directory.Exists(t.At("원본", "나")));
        Assert.Equal(12, Directory.GetFiles(Path.Combine(runDir, "가")).Length);
        Assert.Equal(12, Directory.GetFiles(t.At("무검열", "가")).Length);   // 남길 작품은 그대로
        Assert.Equal([(t.At("원본", "가"), t.At("무검열", "가")), (t.At("원본", "나"), t.At("무검열", "나"))], HoldFolder.ReadRecords(runDir).Select(r => (r.From, r.Keeper)));
        Assert.Equal([t.At("원본", "가"), t.At("원본", "나")], progress.Items.Select(p => p.Item));
        Assert.Equal([Path.Combine(runDir, "가"), Path.Combine(runDir, "나")], progress.Items.Select(p => p.MovedTo));   // 화면이 그 줄에서 옮긴 자리를 열 수 있게
        Assert.All(progress.Items, p => Assert.True(p is { Phase: JobPhase.Apply, Done: true, Error: null, Warning: null }));
        Assert.Equal(100, progress.Items[^1].Percent);
    }

    [Fact]
    public async Task AfterApplying_FindingAgain_SeesNeitherTheHeldBooksNorAnyDuplicate()
    {
        using var t = new TempDir();
        var folders = TwoWorksInTwoFolders(t);
        var (runner, plan) = await Find(t, folders);
        using (runner) await runner.ApplyAsync([.. plan.Removals], new ListProgress(), CancellationToken.None);

        var (again, second) = await Find(t, folders);
        using var _ = again;

        Assert.Equal(2, second.BookCount);
        Assert.Empty(second.Groups);
    }

    [Fact]
    public async Task BookChangedSinceTheFind_IsNotMoved_AndTheNextOneStillIs()
    {
        using var t = new TempDir();
        var (runner, plan) = await Find(t, TwoWorksInTwoFolders(t));
        using var _ = runner;
        File.WriteAllBytes(t.At("원본", "가", "p99.jpg"), new byte[9]);   // 찾은 뒤에 쪽이 하나 늘었다
        var progress = new ListProgress();

        var result = await runner.ApplyAsync([.. plan.Removals], progress, CancellationToken.None);

        Assert.Equal((1, 1), (result.Moved, result.Failed));
        Assert.Equal(13, Directory.GetFiles(t.At("원본", "가")).Length);
        Assert.False(Directory.Exists(t.At("원본", "나")));
        var failed = progress.Items.Single(p => p.Item == t.At("원본", "가"));
        Assert.NotNull(failed.Error);
        Assert.Null(progress.Items.Single(p => p.Item == t.At("원본", "나")).Error);
        Assert.Single(HoldFolder.ReadRecords(result.RunDirs[0]));
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("changed")]
    public async Task KeeperGoneOrChangedSinceTheFind_NothingIsMovedOnItsWord(string how)
    {
        // 근거가 된 남길 작품이 그사이 없어졌거나 바뀌었으면, 치울 작품이 유일한 사본일 수 있다
        using var t = new TempDir();
        var (runner, plan) = await Find(t, TwoWorksInTwoFolders(t));
        using var _ = runner;
        if (how == "gone") Directory.Delete(t.At("무검열", "가"), recursive: true);
        else File.Delete(t.At("무검열", "가", "p5.jpg"));
        var progress = new ListProgress();

        var result = await runner.ApplyAsync([.. plan.Removals], progress, CancellationToken.None);

        Assert.Equal((1, 1), (result.Moved, result.Failed));
        Assert.Equal(12, Directory.GetFiles(t.At("원본", "가")).Length);
        // 옮기기 전에 알아챈다 (옮겼다가 되돌리는 것은 마지막 방어일 뿐이다)
        Assert.Contains("다시 찾아", progress.Items.Single(p => p.Item == t.At("원본", "가")).Error);
    }

    [Fact]
    public async Task Cancelled_StopsBetweenBooks_AndWhatWasMovedStaysRecorded()
    {
        using var t = new TempDir();
        var (runner, plan) = await Find(t, TwoWorksInTwoFolders(t));
        using var _ = runner;
        using var cts = new CancellationTokenSource();
        var progress = new ListProgress { OnReport = _ => cts.Cancel() };   // 첫 작품을 옮기자마자 멈춘다

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.ApplyAsync([.. plan.Removals], progress, cts.Token));

        Assert.False(Directory.Exists(t.At("원본", "가")));
        Assert.True(Directory.Exists(t.At("원본", "나")));
        Assert.Single(HoldFolder.ReadRecords(t.At("원본", "_nekoorg", "20261209-102030")));
    }

    [Fact]
    public async Task EachLibraryFolder_GetsItsOwnHoldFolder()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("무검열", "가"), 1, 12);
        MakeFakeBook(t.At("원본 1", "가"), 1, 12);
        MakeFakeBook(t.At("원본 2", "가"), 1, 12);
        var (runner, plan) = await Find(t, new(BookClass.Uncensored, t.At("무검열")), new(BookClass.Raw, t.At("원본 1")), new(BookClass.Raw, t.At("원본 2")));
        using var _ = runner;

        var result = await runner.ApplyAsync([.. plan.Removals], new ListProgress(), CancellationToken.None);

        Assert.Equal(2, result.Moved);
        Assert.Equal([t.At("원본 1", "_nekoorg", "20261209-102030"), t.At("원본 2", "_nekoorg", "20261209-102030")], result.RunDirs);
        Assert.True(Directory.Exists(t.At("원본 1", "_nekoorg", "20261209-102030", "가")));
        Assert.True(Directory.Exists(t.At("원본 2", "_nekoorg", "20261209-102030", "가")));
    }

    [Fact]
    public async Task RecordThatCannotBeWritten_IsAWarning_TheBookIsStillMoved()
    {
        using var t = new TempDir();
        var (runner, plan) = await Find(t, TwoWorksInTwoFolders(t));
        using var _ = runner;
        Directory.CreateDirectory(t.At("원본", "_nekoorg", "20261209-102030", HoldFolder.RecordFile));   // 기록 파일의 자리를 폴더가 차지했다
        var progress = new ListProgress();

        var result = await runner.ApplyAsync([.. plan.Removals], progress, CancellationToken.None);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.All(progress.Items, p => Assert.True(p.Error == null && p.Warning != null));
        Assert.False(Directory.Exists(t.At("원본", "가")));
    }

    [Fact]
    public async Task BookThatIsPhysicallyItsOwnKeeper_IsNotMoved()
    {
        // 찾은 뒤에 경로가 겹치게 된 경우까지 막는다: 치울 작품과 남길 작품이 사실은 같은 폴더면 옮기지 않는다(옮기면 하나뿐인 사본이 간다)
        using var t = new TempDir();
        MakeFakeBook(t.At("진짜", "작품"), 1, 12);
        var alias = t.At("다른 이름");
        LibraryTestHelpers.MakeJunction(alias, t.At("진짜"));
        try
        {
            var keeper = LibraryTestHelpers.Scan(t.At("진짜"), BookClass.UncensoredTranslated).Single();
            var book = keeper with { Path = Path.Combine(alias, "작품"), Root = alias, Class = BookClass.Raw };
            using var runner = Runner(t);
            var progress = new ListProgress();

            var result = await runner.ApplyAsync([new PlanItem(book, PlanAction.Remove, keeper, new NekoOrganize.Core.Engine.PairMatch(12, 12, 12, 0, 0.5, []))], progress, CancellationToken.None);

            Assert.Equal((0, 1), (result.Moved, result.Failed));
            Assert.NotNull(progress.Items.Single().Error);
            Assert.Equal(12, Directory.GetFiles(t.At("진짜", "작품")).Length);
            Assert.False(Directory.Exists(t.At("진짜", "_nekoorg")));
        }
        finally { Directory.Delete(alias); }
    }

    [Fact]
    public async Task AfterTheMove_IfTheKeeperIsGoneToo_TheMoveIsUndone()
    {
        // 같은 폴더인지 미리 알아내지 못한 경우의 마지막 방어: 옮기고 보니 남길 작품이 같이 없어졌으면(경로만 다른 같은 폴더였다) 되돌린다
        using var t = new TempDir();
        var (runner, plan) = await Find(t, TwoWorksInTwoFolders(t));
        using var _ = runner;
        var first = plan.Removals.First();
        runner.MoveOverride = (book, keeper, runDir, now, keep) =>
        {
            var record = HoldFolder.Move(book, keeper, runDir, now, keep);
            if (book.Path == first.Book.Path) File.Delete(keeper.PagePath(0));   // 옮기는 바람에 남길 작품의 쪽이 사라진 것처럼
            return record;
        };
        var progress = new ListProgress();

        var result = await runner.ApplyAsync([.. plan.Removals], progress, CancellationToken.None);

        Assert.Equal((1, 1), (result.Moved, result.Failed));
        Assert.Contains("되돌렸다냥", progress.Items[0].Error);
        Assert.Null(progress.Items[0].MovedTo);
        Assert.Equal(12, Directory.GetFiles(first.Book.Path).Length);                                   // 치우려던 작품이 제자리에 돌아왔다
        Assert.False(Directory.Exists(Path.Combine(result.RunDirs.Single(), first.Book.Name)));
        Assert.Single(HoldFolder.ReadRecords(result.RunDirs.Single()));                                  // 되돌린 것은 기록에 없다
    }

    [Fact]
    public async Task LibraryFolderInsideTheRemovedBook_StaysWhereItIs()
    {
        // 치울 작품의 폴더 안, 점으로 시작하는 폴더를 라이브러리로 따로 넣어 둔 경우: 폴더째 옮기면 그 라이브러리의 작품(남길 작품이든 아니든)이 딸려 간다
        using var t = new TempDir();
        MakeFakeBook(t.At("lib", "제목"), 1, 12);
        MakeFakeBook(t.At("lib", "제목", ".번역"), 1, 12);
        MakeFakeBook(t.At("lib", "다른 제목"), 101, 12);
        MakeFakeBook(t.At("lib", "다른 제목", ".상관없는 것", "작품"), 301, 12);
        MakeFakeBook(t.At("좋은 판", "다른 제목"), 101, 12);
        LibraryFolder[] folders =
        [
            new(BookClass.Raw, t.At("lib")), new(BookClass.Translated, t.At("lib", "제목", ".번역")),
            new(BookClass.Raw, t.At("lib", "다른 제목", ".상관없는 것")), new(BookClass.Uncensored, t.At("좋은 판")),
        ];
        using var runner = Runner(t, new AppSettings { LibraryFolders = LibraryFolder.Format(folders) });
        runner.HashPageOverride = FakeHash;
        var plan = await runner.RunAsync(new ListProgress(), CancellationToken.None);
        Assert.Equal([t.At("lib", "다른 제목"), t.At("lib", "제목")], plan.Removals.Select(r => r.Book.Path).Order());

        var result = await runner.ApplyAsync([.. plan.Removals], new ListProgress(), CancellationToken.None);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.Equal(12, Directory.GetFiles(t.At("lib", "제목", ".번역")).Length);
        Assert.Equal(12, Directory.GetFiles(t.At("lib", "다른 제목", ".상관없는 것", "작품")).Length);
        Assert.All(HoldFolder.ReadRecords(result.RunDirs.Single()), r => Assert.Equal("Files", r.Mode));
    }

    [Fact]
    public async Task PlanMadeBeforeTheLibraryOrSettingsChanged_IsRefused_AndNothingMoves()
    {
        // 찾은 뒤에 폴더를 다른 분류로 옮기거나 목록에서 뺐다: 옛 분류로 정한 "치움"을 그대로 옮기면 더 좋은 판이 치워질 수 있다
        using var t = new TempDir();
        var folders = TwoWorksInTwoFolders(t);
        var settings = new AppSettings { LibraryFolders = LibraryFolder.Format(folders) };
        DedupePlan plan;
        using (var finder = Runner(t, settings.ShallowClone()))
        {
            finder.HashPageOverride = FakeHash;
            plan = await finder.RunAsync(new ListProgress(), CancellationToken.None);
        }
        Assert.Equal(2, plan.Removals.Count());
        Assert.True(plan.IsCurrentFor(settings));

        foreach (var change in new Action<AppSettings>[]
        {
            s => s.LibraryFolders = LibraryFolder.Format([new(BookClass.Raw, t.At("무검열")), new(BookClass.Uncensored, t.At("원본"))]),   // 분류를 맞바꿈
            s => s.LibraryFolders = LibraryFolder.Format([folders[0]]),                                                                    // 폴더 하나를 뺌
            s => s.MinSharedPercent = 100,
            s => s.TagsUncensored += ", 새 낱말",
            s => s.UseNameTags = false,
        })
        {
            var changed = settings.ShallowClone();
            change(changed);
            using var runner = Runner(t, changed);

            var refused = await Assert.ThrowsAsync<PipelineRefusedException>(() => runner.ApplyAsync(plan, [.. plan.Removals], new ListProgress(), CancellationToken.None));

            Assert.Contains("다시 찾아", refused.Message);
            Assert.False(plan.IsCurrentFor(changed));
        }
        Assert.Equal(12, Directory.GetFiles(t.At("원본", "가")).Length);
        Assert.False(Directory.Exists(t.At("원본", "_nekoorg")));

        // 그대로면(바꿨다가 되돌렸으면) 정리된다. 낱말 사이의 빈칸만 다른 것은 같은 설정이다
        var same = settings.ShallowClone();
        same.TagsTranslated = same.TagsTranslated.Replace(", ", " ,  ");
        using var again = Runner(t, same);

        var result = await again.ApplyAsync(plan, [.. plan.Removals], new ListProgress(), CancellationToken.None);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
    }

    [Fact]
    public async Task OnlyRemovalsOfThatPlan_AreMoved()
    {
        // 화면이 남김 줄이나 그 계획에 없는 줄을 넘겨도 옮기지 않는다
        using var t = new TempDir();
        var settings = new AppSettings { LibraryFolders = LibraryFolder.Format(TwoWorksInTwoFolders(t)) };
        using var runner = Runner(t, settings);
        runner.HashPageOverride = FakeHash;
        var plan = await runner.RunAsync(new ListProgress(), CancellationToken.None);
        var keep = plan.Groups[0].Items[0];
        var stranger = plan.Removals.First() with { };   // 내용은 같지만 이 계획의 줄이 아니다

        var result = await runner.ApplyAsync(plan, [keep, stranger], new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 0), (result.Moved, result.Failed));
        Assert.False(Directory.Exists(t.At("원본", "_nekoorg")));
    }

    [Fact]
    public async Task KeepItems_AreNeverMoved_EvenIfHandedIn()
    {
        // 화면이 실수로 남길 줄을 넘겨도 러너가 옮기지 않는다
        using var t = new TempDir();
        var (runner, plan) = await Find(t, TwoWorksInTwoFolders(t));
        using var _ = runner;
        var keeps = plan.Groups.SelectMany(g => g.Items).Where(i => i.Action == PlanAction.Keep).ToList();

        var result = await runner.ApplyAsync(keeps, new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 0), (result.Moved, result.Failed));
        Assert.Equal(["가", "나"], Directory.GetDirectories(t.At("무검열")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task BookNestedInsideItsKeeper_AndTheOtherWayRound_MoveWithoutTouchingTheKeeper()
    {
        // NekoManga의 결과 폴더(무검열 번역)가 원고 폴더(원본) 안에 있다: 원고의 쪽만 옮기고 결과 폴더는 제자리에 남는다
        using var t = new TempDir();
        MakeFakeBook(t.At("lib", "제목"), 1, 12);
        MakeFakeBook(t.At("lib", "제목", "제목_neko"), 1, 12);
        var settings = new AppSettings { TagsUncensored = "_neko", TagsTranslated = "_neko" };
        using var runner = Runner(t, settings);
        runner.HashPageOverride = FakeHash;
        var plan = await runner.RunAsync([new LibraryFolder(BookClass.Raw, t.At("lib"))], new ListProgress(), CancellationToken.None);
        var removal = Assert.Single(plan.Removals);
        Assert.Equal((t.At("lib", "제목"), t.At("lib", "제목", "제목_neko")), (removal.Book.Path, removal.Keeper!.Path));

        var result = await runner.ApplyAsync([removal], new ListProgress(), CancellationToken.None);

        Assert.Equal(1, result.Moved);
        Assert.Equal(12, Directory.GetFiles(t.At("lib", "제목", "제목_neko")).Length);
        Assert.Empty(Directory.GetFiles(t.At("lib", "제목")));
        Assert.Equal("Files", Assert.Single(HoldFolder.ReadRecords(result.RunDirs[0])).Mode);
        Assert.Equal(12, FilesUnder(Path.Combine(result.RunDirs[0], "제목")).Length);
    }
}
