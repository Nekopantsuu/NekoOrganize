using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 시리즈 풀기 — 시리즈 합치기의 기록(series.json)대로 합친 쪽을 원래 권 폴더·원래 이름으로 되돌림. 임시 폴더의 가짜 작품으로 돎(지문은 대역).
/// 찾기는 아무것도 옮기지 않고, 시리즈마다 한 덩어리(실패하면 합친 그대로)이고, 기록과 다르거나 원래 자리에 무엇이 생겼으면 안 풀어야 함.</summary>
public class PipelineRunnerSeriesUndoTests
{
    private static (PipelineRunner Runner, AppSettings Settings) SeriesRunner(TempDir t)
    {
        var settings = new AppSettings { UseArtistMode = true, UseSeriesMerge = true, ArtistRoots = t.At("root") };
        var runner = Runner(t, settings);
        runner.HashPageOverride = FakeHash;
        return (runner, settings);
    }

    private static Task<SeriesPlan> Find(PipelineRunner runner) => runner.RunSeriesAsync(new ListProgress(), CancellationToken.None);

    private static Task<ApplyResult> Undo(PipelineRunner runner, SeriesPlan plan, ListProgress? progress = null, CancellationToken ct = default) =>
        runner.ApplySeriesAsync(plan, [], plan.Undos, progress ?? new ListProgress(), ct);

    private static string RecordDir(TempDir t) => Path.Combine(t.At("root", "A"), PipelineRunner.LanguageRecordFolder);

    private static string Translated(TempDir t) => t.At("root", "A", "번역");

    /// <summary>번역 폴더에 "{title} 1"(그림 first부터 5쪽)·"{title} 2"(first+20부터 4쪽)</summary>
    private static void MakeVolumes(TempDir t, string title, int first)
    {
        MakeFakeBook(Path.Combine(Translated(t), title + " 1"), first, 5);
        MakeFakeBook(Path.Combine(Translated(t), title + " 2"), first + 20, 4);
    }

    /// <summary>찾은 시리즈 후보를 전부 합침</summary>
    private static async Task MergeAll(PipelineRunner runner)
    {
        var plan = await Find(runner);
        var result = await runner.ApplySeriesAsync(plan, plan.Groups, new ListProgress(), CancellationToken.None);
        Assert.Equal((plan.Groups.Count, 0), (result.Moved, result.Failed));
    }

    /// <summary>폴더 아래 모든 파일의 상대 경로 (정렬)</summary>
    private static List<string> Tree(string root) =>
        [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task RunSeries_AMergedSeries_IsListedAsUndoable_AndFindMovesNothing()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var after = Tree(t.At("root"));

        var plan = await Find(runner);

        Assert.Empty(plan.Groups);
        var undo = Assert.Single(plan.Undos);
        Assert.Equal((SeriesUndoBlock.None, Path.Combine(Translated(t), "[X] Title"), 9, 2), (undo.Block, undo.Target, undo.Pages, undo.Volumes.Count));
        Assert.Equal(after, Tree(t.At("root")));
    }

    [Fact]
    public async Task ApplySeriesUndo_PutsEveryPageBack_AndSetsTheRecordAside()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        var before = Tree(Translated(t));
        await MergeAll(runner);
        var target = Path.Combine(Translated(t), "[X] Title");

        var result = await Undo(runner, await Find(runner));

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.Equal(before, Tree(Translated(t)));                  // 원래 권 폴더·원래 쪽 이름 그대로
        Assert.False(Directory.Exists(target));                      // 다 비운 합친 폴더는 치움
        Assert.Empty(SeriesRecords.Read(RecordDir(t), SeriesRecords.MergedFile, out _));
        var undone = Assert.Single(SeriesRecords.Read(RecordDir(t), SeriesRecords.UndoneFile, out _));
        Assert.Equal((target, Now.ToString("o"), 9), (undone.Target, undone.UndoneAt, undone.Files.Count));
        Assert.Equal([RecordDir(t)], result.RunDirs);
    }

    [Fact]
    public async Task ApplySeriesUndo_PrintsFollowThePagesBack()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);

        await Undo(runner, await Find(runner));

        var one = Path.Combine(Translated(t), "[X] Title 1");
        var page = BookScanner.ListPages(one)[0];
        var cache = FingerprintCache.Load(t.At("cache", "pages.bin"));
        Assert.NotNull(cache.Find(one, page));
        Assert.Null(cache.Find(Path.Combine(Translated(t), "[X] Title"), page with { Name = "1-001.jpg" }));
    }

    [Fact]
    public async Task ApplySeriesUndo_AMoveFailsHalfway_TheSeriesStaysMerged()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var target = Path.Combine(Translated(t), "[X] Title");
        var plan = await Find(runner);
        int moves = 0;
        runner.SeriesMoveOverride = (from, to) =>
        {
            if (++moves == 3) throw new IOException("잠김");
            File.Move(from, to);
        };
        var progress = new ListProgress();

        var result = await Undo(runner, plan, progress);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(9, Directory.GetFiles(target).Length);                     // 옮긴 쪽은 합친 폴더로 돌아옴
        Assert.False(Directory.Exists(Path.Combine(Translated(t), "[X] Title 1")));   // 만든 권 폴더는 치움
        Assert.False(Directory.Exists(Path.Combine(Translated(t), "[X] Title 2")));
        Assert.Single(SeriesRecords.Read(RecordDir(t), SeriesRecords.MergedFile, out _));
        Assert.Empty(SeriesRecords.Read(RecordDir(t), SeriesRecords.UndoneFile, out _));
        Assert.Contains(progress.Items, p => p.Item == target && p.Error != null);
    }

    [Fact]
    public async Task ApplySeriesUndo_PagesThatCannotGoBack_AreReportedWithTheirFolder()
    {
        // 되돌리기마저 막힌 쪽은 어느 폴더에 남았는지 알려야 사용자가 찾음
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var one = Path.Combine(Translated(t), "[X] Title 1");
        var plan = await Find(runner);
        int moves = 0;
        runner.SeriesMoveOverride = (from, to) =>
        {
            if (++moves == 3) throw new IOException("잠김");                                   // 세 번째 쪽에서 멈춤
            if (from == Path.Combine(one, "p2.jpg")) throw new IOException("되돌리기도 잠김");   // 되돌릴 때 한 쪽이 안 움직임
            File.Move(from, to);
        };
        var progress = new ListProgress();

        var result = await Undo(runner, plan, progress);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        var error = Assert.Single(progress.Items, p => p.Error != null).Error!;
        Assert.Contains(one, error);
        Assert.True(File.Exists(Path.Combine(one, "p2.jpg")));                                  // 못 돌아온 쪽은 그 자리에
    }

    [Fact]
    public async Task ApplySeriesUndo_TheMergedFolderChangedAfterTheFind_NothingIsMoved()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var target = Path.Combine(Translated(t), "[X] Title");
        var plan = await Find(runner);
        File.Copy(Path.Combine(target, "2-004.jpg"), Path.Combine(target, "2-005.jpg"));   // 찾은 뒤 쪽이 하나 늚

        var result = await Undo(runner, plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(10, Directory.GetFiles(target).Length);
        Assert.False(Directory.Exists(Path.Combine(Translated(t), "[X] Title 1")));
    }

    [Fact]
    public async Task ApplySeriesUndo_AVolumeNameCameBackAfterTheFind_NothingIsMoved()
    {
        // 찾은 뒤 같은 권을 다시 받음 → 그 폴더에 옛 쪽을 섞지 않음
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var target = Path.Combine(Translated(t), "[X] Title");
        var plan = await Find(runner);
        var again = MakeFakeBook(Path.Combine(Translated(t), "[X] Title 1"), 90, 3);

        var result = await Undo(runner, plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(9, Directory.GetFiles(target).Length);
        Assert.Equal(3, Directory.GetFiles(again).Length);
    }

    [Fact]
    public async Task ApplySeriesUndo_ANekoMangaResultAppearedAfterTheFind_NothingIsMoved()
    {
        // 찾은 뒤 NekoManga가 합친 폴더를 번역하기 시작함 (결과는 다른 판 폴더에) → 원본 쪽을 옮기지 않음
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var target = Path.Combine(Translated(t), "[X] Title");
        var plan = await Find(runner);
        var neko = LibraryTestHelpers.MakeBook(t.At("root", "A", "무검열", "묶음", "x_neko"), ["p1.png"]);
        Directory.CreateDirectory(Path.Combine(neko, ".neko"));
        var source = Path.Combine(target, "1-001.jpg");
        File.WriteAllText(Path.Combine(neko, ".neko", "p1.owner"), System.Text.Json.JsonSerializer.Serialize(new { Source = source, SrcLen = new FileInfo(source).Length }));
        File.WriteAllText(Path.Combine(neko, ".neko", "p1.json"), "{}");

        var result = await Undo(runner, plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(9, Directory.GetFiles(target).Length);
    }

    [Fact]
    public async Task ApplySeriesUndo_LitterInTheMergedFolder_StaysWithTheFolder()
    {
        // 사용자 결정: 합친 폴더는 완전히 비었을 때만 치움 (찌꺼기도 지우지 않음)
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var target = Path.Combine(Translated(t), "[X] Title");
        File.WriteAllText(Path.Combine(target, "Thumbs.db"), "x");

        var result = await Undo(runner, await Find(runner));

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.Equal(["Thumbs.db"], Directory.GetFiles(target).Select(Path.GetFileName));
        Assert.Equal(5, Directory.GetFiles(Path.Combine(Translated(t), "[X] Title 1")).Length);
        Assert.Equal(4, Directory.GetFiles(Path.Combine(Translated(t), "[X] Title 2")).Length);
    }

    [Fact]
    public async Task ApplySeriesUndo_LitterLeftInAVolume_DoesNotBlockTheUndo()
    {
        // 맥 zip의 __MACOSX·찌꺼기 파일이 든 권은 합친 뒤에도 폴더가 남음 → 찌꺼기만 있으면 그 자리는 비어 있는 셈
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        var one = Path.Combine(Translated(t), "[X] Title 1");
        Directory.CreateDirectory(Path.Combine(one, "__MACOSX"));
        File.WriteAllText(Path.Combine(one, "__MACOSX", "._p1.jpg"), "x");
        File.WriteAllText(Path.Combine(one, "Thumbs.db"), "x");
        await MergeAll(runner);
        Assert.True(Directory.Exists(one));                                         // 찌꺼기가 남은 권 폴더는 합치기가 안 지움

        var plan = await Find(runner);
        var result = await Undo(runner, plan);

        Assert.Equal(SeriesUndoBlock.None, Assert.Single(plan.Undos).Block);
        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.Equal(5, BookScanner.ListPages(one).Count);
        Assert.True(File.Exists(Path.Combine(one, "__MACOSX", "._p1.jpg")));       // 찌꺼기도 그대로
    }

    [Fact]
    public async Task ApplySeriesUndo_StoppedBetweenSeries_TheFinishedOneIsRecorded()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        MakeVolumes(t, "[Y] Story", 40);
        await MergeAll(runner);
        var plan = await Find(runner);
        Assert.Equal(2, plan.Undos.Count);
        using var cts = new CancellationTokenSource();
        int moves = 0;
        runner.SeriesMoveOverride = (from, to) =>
        {
            File.Move(from, to);
            if (++moves == 9) cts.Cancel();   // 첫 시리즈의 마지막 쪽을 옮긴 뒤 멈춤
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Undo(runner, plan, ct: cts.Token));

        Assert.Equal(Path.Combine(Translated(t), "[X] Title"), Assert.Single(SeriesRecords.Read(RecordDir(t), SeriesRecords.UndoneFile, out _)).Target);
        Assert.Equal(Path.Combine(Translated(t), "[Y] Story"), Assert.Single(SeriesRecords.Read(RecordDir(t), SeriesRecords.MergedFile, out _)).Target);
        Assert.Equal(9, Directory.GetFiles(Path.Combine(Translated(t), "[Y] Story")).Length);
    }

    [Fact]
    public async Task RunSeries_AnUndoneSeries_ComesBackUnchecked_AsUndone()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        await Undo(runner, await Find(runner));

        var plan = await Find(runner);

        Assert.Equal(SeriesReview.Undone, Assert.Single(plan.Groups).Review);
        Assert.Empty(plan.Undos);
    }

    [Fact]
    public async Task RunSeries_TheMergedFolderWasMoved_IsBlockedAsGone()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        Directory.Move(Path.Combine(Translated(t), "[X] Title"), Path.Combine(Translated(t), "다른 이름"));

        var plan = await Find(runner);

        Assert.Equal(SeriesUndoBlock.Gone, Assert.Single(plan.Undos).Block);
    }

    [Fact]
    public async Task RunSeries_ANekoMangaResultInTheMergedFolder_IsBlockedAsTied()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var target = Path.Combine(Translated(t), "[X] Title");
        Directory.CreateDirectory(Path.Combine(target, "[X] Title_neko", ".neko"));   // 번역을 시작한 결과 폴더

        var plan = await Find(runner);
        var result = await Undo(runner, plan);

        Assert.Equal(SeriesUndoBlock.Tied, Assert.Single(plan.Undos).Block);
        Assert.Equal((0, 0), (result.Moved, result.Failed));                    // 막힌 줄은 골라도 안 풂
        Assert.Equal(9, Directory.GetFiles(target).Length);
    }

    [Fact]
    public async Task RunSeries_AFileWhereAVolumeWas_IsBlockedAsOccupied()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        File.WriteAllText(Path.Combine(Translated(t), "[X] Title 2"), "같은 이름의 파일");

        var plan = await Find(runner);

        Assert.Equal(SeriesUndoBlock.Occupied, Assert.Single(plan.Undos).Block);
    }

    [Fact]
    public async Task RunSeries_ALockedRecordFile_IsAProblem_NotACrash()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var file = Path.Combine(RecordDir(t), SeriesRecords.MergedFile);
        SeriesPlan plan;

        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) plan = await Find(runner);

        Assert.Empty(plan.Undos);
        Assert.Contains(runner.Problems, p => p.Path == file);
    }

    [Fact]
    public async Task RunSeries_ARecordWithMissingFields_IsAProblem_NotACrash()
    {
        // 손으로 고친 기록 한 줄이 시리즈 찾기 전체를 멈추면 안 됨 → 그 줄만 빼고 문제 줄 하나
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var file = Path.Combine(RecordDir(t), SeriesRecords.MergedFile);
        File.WriteAllText(file, "[null,{\"Target\":\"T\",\"MergedAt\":\"t\"}," + File.ReadAllText(file).TrimStart()[1..]);

        var plan = await Find(runner);

        Assert.Equal(SeriesUndoBlock.None, Assert.Single(plan.Undos).Block);   // 온전한 기록은 그대로 풀 수 있음
        Assert.Contains(runner.Problems, p => p.Path == file);
    }

    [Fact]
    public async Task RunSeries_AnUnreadableUndoneRecord_LeavesThatArtistsCandidatesUnchecked()
    {
        // 푼 기록을 못 읽으면 어느 시리즈를 풀었는지 모름 → 그 작가의 후보는 체크를 풀어 둠 (남기는 쪽)
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        Directory.CreateDirectory(RecordDir(t));
        var file = Path.Combine(RecordDir(t), SeriesRecords.UndoneFile);
        File.WriteAllText(file, "{깨진 기록");

        var plan = await Find(runner);

        Assert.Equal(SeriesReview.Undone, Assert.Single(plan.Groups).Review);
        Assert.Contains(runner.Problems, p => p.Path == file);
    }

    [Fact]
    public async Task ApplySeriesUndo_PlanMadeUnderOtherSettings_IsRefused()
    {
        using var t = new TempDir();
        var (runner, settings) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var plan = await Find(runner);
        settings.ArtistTranslatedNames = "번역, 한글";

        await Assert.ThrowsAsync<PipelineRefusedException>(() => Undo(runner, plan));
        Assert.Equal(9, Directory.GetFiles(Path.Combine(Translated(t), "[X] Title")).Length);
    }

    [Fact]
    public async Task ApplySeries_OldFourArgumentCall_StillMergesOnly()
    {
        using var t = new TempDir();
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        MakeVolumes(t, "[X] Title", 1);
        await MergeAll(runner);
        var plan = await Find(runner);

        var result = await runner.ApplySeriesAsync(plan, plan.Groups, new ListProgress(), CancellationToken.None);

        Assert.Equal((0, 0), (result.Moved, result.Failed));
        Assert.Equal(9, Directory.GetFiles(Path.Combine(Translated(t), "[X] Title")).Length);
    }
}
