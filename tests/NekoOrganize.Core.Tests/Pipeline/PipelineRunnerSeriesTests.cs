using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 시리즈 합치기 — 같은 폴더 안의 같은 제목의 권들을 찾고, 고른 시리즈의 쪽을 한 폴더로 이어 옮김. 임시 폴더의 가짜 작품으로 돎(지문은 대역).
/// 찾기는 아무것도 옮기지 않고, 합치다 실패하면 옮긴 쪽이 제자리로 돌아와야 하고, 있는 폴더를 덮거나 딸린 것이 든 권을 합치면 안 됨.</summary>
public class PipelineRunnerSeriesTests
{
    private static (PipelineRunner Runner, AppSettings Settings) SeriesRunner(TempDir t)
    {
        var settings = new AppSettings { UseArtistMode = true, UseSeriesMerge = true, ArtistRoots = t.At("root") };
        var runner = Runner(t, settings);
        runner.HashPageOverride = FakeHash;
        return (runner, settings);
    }

    private static Task<SeriesPlan> Find(PipelineRunner runner) => runner.RunSeriesAsync(new ListProgress(), CancellationToken.None);

    private static Task<ApplyResult> Apply(PipelineRunner runner, SeriesPlan plan, ListProgress? progress = null) =>
        runner.ApplySeriesAsync(plan, plan.Groups, progress ?? new ListProgress(), CancellationToken.None);

    /// <summary>작가 A의 번역 폴더에 Title · Title 2 · Title 3 [Extra](쪽 5·4·3장, 그림은 서로 다름)과 다른 작품 하나</summary>
    private static string Series(TempDir t)
    {
        var tr = t.At("root", "A", "번역");
        MakeFakeBook(Path.Combine(tr, "[X] Title"), 1, 5);
        MakeFakeBook(Path.Combine(tr, "[X] Title 2"), 20, 4);
        MakeFakeBook(Path.Combine(tr, "[X] Title [Extra]"), 40, 3);
        MakeFakeBook(Path.Combine(tr, "[X] Other"), 60, 5);
        return tr;
    }

    [Fact]
    public async Task RunSeries_FindsTheVolumes_AndMovesNothing()
    {
        using var t = new TempDir();
        var tr = Series(t);
        MakeFakeBook(t.At("root", "A", "미번역", "[X] Title 3"), 80, 5);   // 미번역의 권은 번역의 시리즈에 안 들어감
        var before = Directory.GetFileSystemEntries(t.At("root"), "*", SearchOption.AllDirectories).Order().ToList();
        var (runner, settings) = SeriesRunner(t);
        using var _r = runner;

        var plan = await Find(runner);

        var group = Assert.Single(plan.Groups);
        Assert.Equal(["[X] Title", "[X] Title 2", "[X] Title [Extra]"], group.Volumes.Select(v => v.Book.Name));
        Assert.Equal(Path.Combine(tr, "[X] Title" + SeriesPlanner.SameNameSuffix), group.Target);
        Assert.Equal(SeriesReview.None, group.Review);
        Assert.True(plan.IsCurrentFor(settings));
        Assert.Equal(before, Directory.GetFileSystemEntries(t.At("root"), "*", SearchOption.AllDirectories).Order());
    }

    [Fact]
    public async Task ApplySeries_MovesEveryPageIntoOneFolder_InOrder_AndWritesWhereTheyCameFrom()
    {
        using var t = new TempDir();
        var tr = t.At("root", "A", "번역");
        MakeFakeBook(Path.Combine(tr, "[X] Title 1"), 1, 5);
        MakeFakeBook(Path.Combine(tr, "[X] Title 2"), 20, 4);
        MakeFakeBook(Path.Combine(tr, "[X] Other"), 60, 5);
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        var plan = await Find(runner);

        var result = await Apply(runner, plan);

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        var target = Path.Combine(tr, "[X] Title");
        Assert.Equal(["1-001.jpg", "1-002.jpg", "1-003.jpg", "1-004.jpg", "1-005.jpg", "2-001.jpg", "2-002.jpg", "2-003.jpg", "2-004.jpg"],
            Directory.GetFiles(target).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(tr, "[X] Title 1")));   // 다 옮겨 빈 권 폴더는 치움
        Assert.False(Directory.Exists(Path.Combine(tr, "[X] Title 2")));
        Assert.Equal(5, Directory.GetFiles(Path.Combine(tr, "[X] Other")).Length);
        var record = Assert.Single(SeriesRecords.Read(Path.Combine(t.At("root", "A"), PipelineRunner.LanguageRecordFolder), SeriesRecords.MergedFile, out _));
        Assert.Equal(target, record.Target);
        Assert.Equal(9, record.Files.Count);
        Assert.Equal(("2-001.jpg", Path.Combine(tr, "[X] Title 2", "p20.jpg")), (record.Files[5].Name, record.Files[5].From));
        Assert.Empty((await Find(runner)).Groups);   // 다시 찾으면 후보가 없음
    }

    [Fact]
    public async Task ApplySeries_MergedPages_KeepTheirPrintsUnderTheNewNames()
    {
        // 합친 폴더도 작가 찾기가 훑음 → 찾기가 뽑아 둔 권의 지문을 새 이름으로 옮겨 적음
        using var t = new TempDir();
        var tr = t.At("root", "A", "번역");
        var one = MakeFakeBook(Path.Combine(tr, "[X] Title 1"), 1, 5);
        MakeFakeBook(Path.Combine(tr, "[X] Title 2"), 20, 4);
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        var plan = await Find(runner);

        await Apply(runner, plan);

        var target = Path.Combine(tr, "[X] Title");
        var pages = BookScanner.ListPages(target);
        var cache = FingerprintCache.Load(t.At("cache", "pages.bin"));
        Assert.Equal(9, pages.Count);
        Assert.All(pages, p => Assert.NotNull(cache.Find(target, p)));
        Assert.Null(cache.Find(one, pages[0] with { Name = "p1.jpg" }));   // 옛 권 자리의 지문은 남지 않음
    }

    [Fact]
    public async Task RunSeries_VolumesWithTheSamePictures_NeedReview()
    {
        using var t = new TempDir();
        var tr = t.At("root", "A", "번역");
        MakeFakeBook(Path.Combine(tr, "Title 1"), 1, 5);
        MakeFakeBook(Path.Combine(tr, "Title 2"), 1, 5);   // 같은 그림 — 이름만 다른 같은 권
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;

        Assert.Equal(SeriesReview.SamePictures, Assert.Single((await Find(runner)).Groups).Review);
    }

    [Fact]
    public async Task ApplySeries_ABlockedSeries_IsNotMerged_EvenWhenChosen()
    {
        using var t = new TempDir();
        var tr = Series(t);
        Directory.CreateDirectory(Path.Combine(tr, "[X] Title" + SeriesPlanner.SameNameSuffix));   // 합칠 자리가 이미 있음
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        Assert.Equal(SeriesReview.TargetExists, Assert.Single(plan.Groups).Review);

        var result = await Apply(runner, plan);

        Assert.Equal((0, 0), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(Path.Combine(tr, "[X] Title")).Length);
        Assert.Equal(4, Directory.GetFiles(Path.Combine(tr, "[X] Title 2")).Length);
    }

    [Fact]
    public async Task ApplySeries_AMoveFailsHalfway_EveryPageGoesBack()
    {
        using var t = new TempDir();
        var tr = t.At("root", "A", "번역");
        var one = MakeFakeBook(Path.Combine(tr, "Title 1"), 1, 5);
        var two = MakeFakeBook(Path.Combine(tr, "Title 2"), 20, 4);
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        int moves = 0;
        runner.SeriesMoveOverride = (from, to) =>
        {
            if (++moves == 7) throw new IOException("잠김");
            File.Move(from, to);
        };
        var progress = new ListProgress();

        var result = await Apply(runner, plan, progress);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(one).Length);
        Assert.Equal(4, Directory.GetFiles(two).Length);
        Assert.False(Directory.Exists(Path.Combine(tr, "Title")));
        Assert.Contains(progress.Items, p => p.Error != null);
    }

    [Fact]
    public async Task ApplySeries_AVolumeChangedAfterTheFind_NothingIsMoved()
    {
        using var t = new TempDir();
        var tr = t.At("root", "A", "번역");
        var one = MakeFakeBook(Path.Combine(tr, "Title 1"), 1, 5);
        var two = MakeFakeBook(Path.Combine(tr, "Title 2"), 20, 4);
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        File.WriteAllBytes(Path.Combine(two, "p99.jpg"), [1, 2, 3]);

        var result = await Apply(runner, plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(one).Length);
        Assert.False(Directory.Exists(Path.Combine(tr, "Title")));
    }

    [Fact]
    public async Task ApplySeries_ATargetThatAppearedAfterTheFind_IsNotOverwritten()
    {
        using var t = new TempDir();
        var tr = t.At("root", "A", "번역");
        var one = MakeFakeBook(Path.Combine(tr, "Title 1"), 1, 5);
        MakeFakeBook(Path.Combine(tr, "Title 2"), 20, 4);
        var (runner, _) = SeriesRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        Directory.CreateDirectory(Path.Combine(tr, "Title"));

        var result = await Apply(runner, plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(one).Length);
        Assert.Empty(Directory.GetFiles(Path.Combine(tr, "Title")));
    }

    [Fact]
    public async Task ApplySeries_PlanMadeUnderOtherSettings_IsRefused()
    {
        using var t = new TempDir();
        var tr = t.At("root", "A", "번역");
        MakeFakeBook(Path.Combine(tr, "Title 1"), 1, 5);
        MakeFakeBook(Path.Combine(tr, "Title 2"), 20, 4);
        var (runner, settings) = SeriesRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        settings.ArtistTranslatedNames = "번역, 한글";

        await Assert.ThrowsAsync<PipelineRefusedException>(() => Apply(runner, plan));
        Assert.True(Directory.Exists(Path.Combine(tr, "Title 1")));
    }
}
