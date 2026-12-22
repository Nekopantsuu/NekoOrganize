using System.Security.Cryptography;
using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 표지 아이콘 — 찾기(아무것도 안 씀)·입히기·걷기를 임시 폴더의 합성 그림으로 돎.
/// 셸 알림은 늘 대역으로 받음(진짜 탐색기에 알리지 않음). 남의 파일·NekoManga가 얽힌 작품·바뀐 작품은 그대로여야 함.</summary>
public class PipelineRunnerCoversTests
{
    private const string Ico = ".cover.ico", Ini = "desktop.ini";

    /// <summary>모음 폴더 root의 작가 A를 두고 러너를 모는 자리 (알림은 Notified에 모음)</summary>
    private sealed class Shelf : IDisposable
    {
        private readonly TempDir _temp = new();
        public List<string> Notified { get; } = [];
        public ListProgress Progress { get; private set; } = new();
        public string Artist => _temp.At("root", "A");
        public string Records => Path.Combine(Artist, ".nekoorg");

        public Shelf() => Directory.CreateDirectory(At("번역"));   // 판 폴더가 하나는 있어야 작가 폴더

        public string At(params string[] parts) => Path.Combine([Artist, .. parts]);

        public AppSettings Settings() => new() { UseArtistMode = true, UseCoverIcons = true, ArtistRoots = _temp.At("root") };

        public PipelineRunner Runner(AppSettings? settings = null)
        {
            var runner = PipelineTestHelpers.Runner(_temp, settings ?? Settings());
            runner.HashPageOverride = FakeHash;
            runner.CoverParallel = 1;
            runner.ShellNotifyOverride = f => { lock (Notified) Notified.Add(f); };
            return runner;
        }

        /// <summary>합성 그림 p1.png …가 든 작품 (FakeHash와도 짝이 됨)</summary>
        public string Work(string relative, int pages = 2)
        {
            var folder = At(relative.Split('\\'));
            for (int i = 1; i <= pages; i++) Page(folder, i, seed: i);
            return folder;
        }

        public static void Page(string folder, int number, int seed)
        {
            using var picture = ImageTestHelpers.ColorImage(60, 80, seed);
            ImageTestHelpers.WriteImage(Path.Combine(folder, $"p{number}.png"), picture);
        }

        public async Task<CoverPlan> Find(PipelineRunner? given = null)
        {
            using var own = given == null ? Runner() : null;
            return await (given ?? own!).RunCoversAsync(new ListProgress(), CancellationToken.None);
        }

        public async Task<ApplyResult> Apply(CoverPlan plan, PipelineRunner? given = null, CancellationToken ct = default)
        {
            using var own = given == null ? Runner() : null;
            Progress = new();
            return await (given ?? own!).ApplyCoversAsync(plan, [.. plan.Items], Progress, ct);
        }

        public async Task<ApplyResult> Remove(CoverPlan plan, PipelineRunner? given = null, CancellationToken ct = default)
        {
            using var own = given == null ? Runner() : null;
            Progress = new();
            return await (given ?? own!).RemoveCoversAsync(plan, [.. plan.Items], Progress, ct);
        }

        /// <summary>찾아서 입힘 (전제: 모두 입혀짐)</summary>
        public async Task Dress()
        {
            var plan = await Find();
            var result = await Apply(plan);
            Assert.Equal((plan.Items.Count(i => i.CanApply), 0), (result.Moved, result.Failed));
            Assert.True(result.Moved > 0);
            Notified.Clear();
        }

        public void Dispose() => _temp.Dispose();
    }

    /// <summary>폴더 아래의 모든 것: 상대 경로·속성·(파일이면) 바이트와 쓴 시각</summary>
    private static string[] Snapshot(string root) =>
    [
        .. new DirectoryInfo(root).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(e => $"{Path.GetRelativePath(root, e.FullName)}|{e.Attributes}|" + (e is FileInfo f ? $"{f.LastWriteTimeUtc.Ticks}|{Hash(f.FullName)}" : ""))
            .Order(StringComparer.Ordinal),
    ];

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static CoverItem Row(CoverPlan plan, string folder) => plan.Items.Single(i => i.Folder == folder);
    private static bool HasSystem(string folder) => File.GetAttributes(folder).HasFlag(FileAttributes.System);
    private static void SetBit(string path, FileAttributes bit) => File.SetAttributes(path, File.GetAttributes(path) | bit);
    private static void DropBit(string path, FileAttributes bit) => File.SetAttributes(path, File.GetAttributes(path) & ~bit);

    /// <summary>결과 폴더 하나 (p1.png와 원본을 가리키는 .owner)</summary>
    private static void MakeResult(string folder, string source)
    {
        Shelf.Page(folder, 1, seed: 1);
        Directory.CreateDirectory(Path.Combine(folder, ".neko"));
        File.WriteAllText(Path.Combine(folder, ".neko", "p1.owner"),
            System.Text.Json.JsonSerializer.Serialize(new { Source = Path.Combine(source, "p1.png"), SrcLen = 10 }));
    }

    // ── 찾기 ──

    [Fact]
    public async Task RunCovers_MovesAndWritesNothing()
    {
        using var shelf = new Shelf();
        shelf.Work(@"완료\new");
        var stale = shelf.Work(@"완료\old");
        var moved = shelf.Work(@"완료\left");
        await shelf.Dress();
        Shelf.Page(stale, 1, seed: 9);
        Directory.Move(moved, shelf.At("번역", "left"));
        Directory.Delete(shelf.At("완료", "new"), recursive: true);
        shelf.Work(@"완료\new");
        var before = Snapshot(shelf.Artist);
        using var runner = shelf.Runner();
        var progress = new ListProgress();

        var plan = await runner.RunCoversAsync(progress, CancellationToken.None);

        Assert.Equal([(shelf.At("번역", "left"), CoverState.Leftover), (shelf.At("완료", "new"), CoverState.New), (stale, CoverState.Stale)],
            plan.Items.Select(i => (i.Folder, i.State)));
        Assert.Equal(before, Snapshot(shelf.Artist));
        Assert.Empty(shelf.Notified);
        Assert.True(plan.IsCurrentFor(shelf.Settings()));
        Assert.Equal((JobPhase.Plan, Describe.Summary(plan), 100.0), (progress.Items[^1].Phase, progress.Items[^1].Stage, progress.Items[^1].Percent));
    }

    [Fact]
    public async Task RunCovers_ForeignDesktopIni_IsLeftByteForByte()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        File.WriteAllText(Path.Combine(folder, Ini), "[.ShellClassInfo]\r\nIconResource=my.ico,0\r\n");
        var before = Snapshot(shelf.Artist);

        var plan = await shelf.Find();
        var applied = await shelf.Apply(plan);
        var removed = await shelf.Remove(plan);

        Assert.Equal(CoverState.ForeignIni, Row(plan, folder).State);
        Assert.Equal((0, 0, 0, 0), (applied.Moved, applied.Failed, removed.Moved, removed.Failed));
        Assert.Equal(before, Snapshot(shelf.Artist));
    }

    [Fact]
    public async Task RunCovers_NekoMangaTiedWorks_AreLeftAlone()
    {
        using var shelf = new Shelf();
        var holds = shelf.Work(@"완료\holds");
        MakeResult(Path.Combine(holds, "holds_neko"), holds);         // 안에 결과가 있는 작품
        var pointed = shelf.Work(@"완료\pointed");
        MakeResult(shelf.At("번역", "x_neko"), pointed);              // 다른 자리의 결과가 원본으로 가리키는 작품
        var free = shelf.Work(@"완료\free");
        string[] before = [.. Snapshot(holds), .. Snapshot(pointed)];

        var plan = await shelf.Find();
        var result = await shelf.Apply(plan);

        Assert.Equal(CoverState.Tied, Row(plan, holds).State);
        Assert.Equal(CoverState.Tied, Row(plan, pointed).State);
        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.Equal([free], shelf.Notified);
        Assert.Equal(before, Snapshot(holds).Concat(Snapshot(pointed)));
    }

    // ── 입히기 ──

    [Fact]
    public async Task ApplyCovers_WritesTheIcon_ThenTheNextFindIsCurrent_AndAgainWritesNothing()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        using var runner = shelf.Runner();
        var written = new List<(string, int, long)>();
        runner.CoverWritten = (f, page, bytes, _) => written.Add((f, page, bytes));
        var plan = await shelf.Find(runner);

        var result = await shelf.Apply(plan, runner);

        Assert.Equal((1, 0, 0), (result.Moved, result.Failed, result.RunDirs.Count));
        var disk = FolderIcon.Inspect(folder);
        Assert.Equal(new CoverMarker(CoverPlanner.KeyOf(Row(plan, folder).Pages, 0), "p1.png", Hash(Path.Combine(folder, Ico)), "", SystemAdded: true), disk.Marker);
        Assert.Equal(CoverIcon.Sizes, CoverIcon.UnpackIco(File.ReadAllBytes(Path.Combine(folder, Ico))).Select(f => f.Size));
        Assert.True(HasSystem(folder));
        Assert.Equal([folder], shelf.Notified);
        Assert.Equal([(folder, 1, new FileInfo(Path.Combine(folder, Ico)).Length)], written);
        var row = Assert.Single(shelf.Progress.Items);
        Assert.Equal((folder, true, null, null, 100.0), (row.Item, row.Done, row.Error, row.Warning, row.Percent));

        shelf.Notified.Clear();
        var before = Snapshot(shelf.Artist);
        var next = await shelf.Find(runner);
        Assert.Equal(CoverState.Current, Row(next, folder).State);
        Assert.Equal((0, 0), ((await shelf.Apply(next, runner)).Moved, shelf.Progress.Items.Count));
        // 옛 목록의 줄은 이제 입힐 줄이 아니라서 실패로
        Assert.Equal(1, (await shelf.Apply(plan, runner)).Failed);
        Assert.Equal(before, Snapshot(shelf.Artist));
        Assert.Empty(shelf.Notified);
    }

    [Fact]
    public async Task ApplyCovers_FirstPageChanged_IsStale_AndRewritten()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        var old = Hash(Path.Combine(folder, Ico));
        Shelf.Page(folder, 1, seed: 9);

        var plan = await shelf.Find();
        var result = await shelf.Apply(plan);

        Assert.Equal((CoverState.Stale, CoverReason.PageChanged), (Row(plan, folder).State, Row(plan, folder).Reason));
        Assert.Equal((1, 0), (result.Moved, result.Failed));
        var marker = FolderIcon.Inspect(folder).Marker!;
        Assert.NotEqual(old, marker.Ico);
        Assert.Equal((Hash(Path.Combine(folder, Ico)), old, true), (marker.Ico, marker.Was, marker.SystemAdded));   // 앱이 붙인 비트인 것을 잊지 않음
        Assert.Equal(CoverState.Current, Row(await shelf.Find(), folder).State);
    }

    [Fact]
    public async Task ApplyCovers_FolderMovedAfterTheFind_FailsAndRecreatesNothing()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        var plan = await shelf.Find();
        Directory.Move(folder, shelf.At("완료", "renamed"));
        var before = Snapshot(shelf.Artist);

        var result = await shelf.Apply(plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Contains("찾은 뒤에 작품이 바뀌었다냥", Assert.Single(shelf.Progress.Items).Error);
        Assert.False(Directory.Exists(folder));
        Assert.Equal(before, Snapshot(shelf.Artist));
    }

    [Fact]
    public async Task ApplyCovers_PagesChangedAfterTheFind_FailsAndWritesNothing()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        var plan = await shelf.Find();
        Shelf.Page(folder, 1, seed: 9);
        var before = Snapshot(shelf.Artist);

        var result = await shelf.Apply(plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Contains("찾은 뒤에 작품이 바뀌었다냥", Assert.Single(shelf.Progress.Items).Error);
        Assert.Equal(before, Snapshot(shelf.Artist));
    }

    [Fact]
    public async Task ApplyCovers_ResultAppearedAfterTheFind_FailsAndWritesNothing()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        var plan = await shelf.Find();
        MakeResult(shelf.At("번역", "x_neko"), folder);
        var before = Snapshot(shelf.Artist);

        var result = await shelf.Apply(plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Contains("NekoManga 결과가 생겼다냥", Assert.Single(shelf.Progress.Items).Error);
        Assert.Equal(before, Snapshot(shelf.Artist));
    }

    [Fact]
    public async Task ApplyCovers_PlanMadeUnderOtherSettings_IsRefused()
    {
        using var shelf = new Shelf();
        shelf.Work(@"완료\w");
        var fresh = await shelf.Find();
        var before = Snapshot(shelf.Artist);
        var other = shelf.Settings();
        other.ArtistRawNames = "원본";
        using var runner = shelf.Runner(other);

        await Assert.ThrowsAsync<PipelineRefusedException>(() => shelf.Apply(fresh, runner));
        await Assert.ThrowsAsync<PipelineRefusedException>(() => shelf.Remove(fresh, runner));

        Assert.Equal(before, Snapshot(shelf.Artist));
    }

    [Fact]
    public async Task ApplyCovers_FirstPageBroken_UsesTheNextPage_AndWarns()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w", pages: 3);
        File.WriteAllBytes(Path.Combine(folder, "p1.png"), [1, 2, 3]);
        var none = shelf.Work(@"완료\none", pages: 1);
        File.WriteAllBytes(Path.Combine(none, "p1.png"), [1, 2, 3]);

        var plan = await shelf.Find();
        var result = await shelf.Apply(plan);

        Assert.Equal((1, 1), (result.Moved, result.Failed));
        Assert.Contains("2쪽으로", shelf.Progress.Items.Single(p => p.Item == folder).Warning);
        Assert.Equal((CoverPlanner.KeyOf(Row(plan, folder).Pages, 1), "p2.png"), (FolderIcon.Inspect(folder).Marker!.Key, FolderIcon.Inspect(folder).Marker!.Page));
        Assert.Equal(CoverState.Current, Row(await shelf.Find(), folder).State);
        // 풀리는 쪽이 하나도 없으면 아무것도 안 씀
        Assert.Contains("1장 해 봤다냥", shelf.Progress.Items.Single(p => p.Item == none).Error);
        Assert.Equal(["p1.png"], ImageTestHelpers.FilesUnder(none));
        Assert.False(HasSystem(none));
    }

    [Fact]
    public async Task ApplyCovers_PageLocked_FailsThatRow_WithoutTryingTheNextPage()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        var other = shelf.Work(@"완료\x");
        var plan = await shelf.Find();
        ApplyResult result;
        using (new FileStream(Path.Combine(folder, "p1.png"), FileMode.Open, FileAccess.Read, FileShare.None))
            result = await shelf.Apply(plan);

        Assert.Equal((1, 1), (result.Moved, result.Failed));
        Assert.Contains("표지 쪽을 읽지 못했다냥", shelf.Progress.Items.Single(p => p.Item == folder).Error);
        Assert.False(File.Exists(Path.Combine(folder, Ico)));
        Assert.Equal([other], shelf.Notified);
    }

    [Fact]
    public async Task ApplyCovers_StoppedHalfway_SaysSo_AndTheNextFindFinishesIt()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        using var runner = shelf.Runner();
        runner.CoverWriteOverride = (_, step) => { if (step == CoverStep.WriteIco) throw new IOException("stop"); };
        var plan = await shelf.Find(runner);

        var result = await shelf.Apply(plan, runner);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        var error = Assert.Single(shelf.Progress.Items).Error;
        Assert.StartsWith("stop", error);
        Assert.Contains("덜 입힌", error);

        runner.CoverWriteOverride = (_, step) => { if (step == CoverStep.WriteIni) throw new IOException("stop"); };
        Shelf.Page(folder, 1, seed: 9);
        await shelf.Apply(await shelf.Find(runner), runner);
        Assert.Equal("stop", Assert.Single(shelf.Progress.Items).Error);   // 첫 걸음에서 막히면 달라진 것이 없음

        runner.CoverWriteOverride = null;
        Assert.Equal(1, (await shelf.Apply(await shelf.Find(runner), runner)).Moved);
        Assert.Equal(CoverState.Current, Row(await shelf.Find(runner), folder).State);
    }

    [Fact]
    public async Task ApplyCovers_SystemBitLost_PutsItBack_WithoutRedrawing()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        SetBit(folder, FileAttributes.System);   // 앱이 붙인 것이 아님
        await shelf.Dress();
        Assert.False(FolderIcon.Inspect(folder).Marker!.SystemAdded);
        DropBit(folder, FileAttributes.System);
        var drawn = File.GetLastWriteTimeUtc(Path.Combine(folder, Ico));
        using var runner = shelf.Runner();
        var written = new List<(int, long)>();
        runner.CoverWritten = (_, page, bytes, _) => written.Add((page, bytes));

        var plan = await shelf.Find(runner);
        var result = await shelf.Apply(plan, runner);

        Assert.Equal(CoverReason.SystemMissing, Row(plan, folder).Reason);
        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.True(HasSystem(folder));
        Assert.True(FolderIcon.Inspect(folder).Marker!.SystemAdded);   // 이번에는 앱이 붙였음
        Assert.Equal(drawn, File.GetLastWriteTimeUtc(Path.Combine(folder, Ico)));
        Assert.Equal([(1, 0L)], written);
        Assert.Equal(CoverState.Current, Row(await shelf.Find(runner), folder).State);
    }

    [Fact]
    public async Task ApplyCovers_SystemBitLost_OnlineOnlyIcon_PutsItBack_WithoutReadingTheIcon()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        DropBit(folder, FileAttributes.System);
        SetBit(Path.Combine(folder, Ico), FileAttributes.Offline);
        using var held = File.Open(Path.Combine(folder, Ico), FileMode.Open, FileAccess.Read, FileShare.None);   // 읽으려 들면 실패함 (내려받지 않는지 봄)

        var plan = await shelf.Find();
        var result = await shelf.Apply(plan);

        Assert.Equal((CoverState.Stale, CoverReason.SystemMissing), (Row(plan, folder).State, Row(plan, folder).Reason));
        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.True(HasSystem(folder));
    }

    [Fact]
    public async Task ApplyCovers_OnlyChosenRows_AndCancelStopsBetweenRows()
    {
        using var shelf = new Shelf();
        string a = shelf.Work(@"완료\a"), b = shelf.Work(@"완료\b"), c = shelf.Work(@"완료\c");
        using var runner = shelf.Runner();
        var plan = await shelf.Find(runner);
        using var cancel = new CancellationTokenSource();
        var progress = new ListProgress { OnReport = _ => cancel.Cancel() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.ApplyCoversAsync(plan, [Row(plan, b), Row(plan, c)], progress, cancel.Token));

        Assert.Equal([false, true, false], new[] { a, b, c }.Select(f => File.Exists(Path.Combine(f, Ico))));
    }

    [Fact]
    public async Task ApplyCovers_InParallel_CountsEveryRowOnce()
    {
        using var shelf = new Shelf();
        for (int i = 0; i < 8; i++) shelf.Work($@"완료\w{i}", pages: 1);
        using var runner = shelf.Runner();
        runner.CoverParallel = 4;

        var result = await shelf.Apply(await shelf.Find(runner), runner);

        Assert.Equal((8, 0), (result.Moved, result.Failed));
        Assert.Equal(Enumerable.Range(1, 8).Select(i => 100.0 * i / 8), shelf.Progress.Items.Select(p => p.Percent));
        Assert.All((await shelf.Find(runner)).Items, i => Assert.Equal(CoverState.Current, i.State));
    }

    // ── 걷기 ──

    [Fact]
    public async Task RemoveCovers_MovesOurFilesAside_WritesTheRecord_ClearsOnlyAddedBit()
    {
        using var shelf = new Shelf();
        string plain = shelf.Work(@"완료\a"), system = shelf.Work(@"완료\b");
        SetBit(plain, FileAttributes.NotContentIndexed);
        SetBit(system, FileAttributes.System);
        await shelf.Dress();
        string ico = Hash(Path.Combine(plain, Ico)), ini = Hash(Path.Combine(plain, Ini));
        var plan = await shelf.Find();
        var runDir = Path.Combine(shelf.Records, "covers", "20261209-102030");

        var result = await shelf.Remove(plan);

        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.Equal([runDir], result.RunDirs);
        Assert.Equal(["p1.png", "p2.png"], ImageTestHelpers.FilesUnder(plain));
        Assert.Equal(["p1.png", "p2.png"], ImageTestHelpers.FilesUnder(system));
        Assert.Equal((ico, ini), (Hash(Path.Combine(runDir, "1", Ico)), Hash(Path.Combine(runDir, "1", Ini))));
        Assert.Equal((false, true), (HasSystem(plain), HasSystem(system)));   // 앱이 붙인 비트만 뗌
        Assert.True(File.GetAttributes(plain).HasFlag(FileAttributes.NotContentIndexed));
        Assert.Equal([plain, system], shelf.Notified);
        Assert.Equal([Path.Combine(runDir, "1"), Path.Combine(runDir, "2")], shelf.Progress.Items.Select(p => p.MovedTo));
        var records = CoverRecords.Read(shelf.Records, out bool broken);
        Assert.False(broken);
        Assert.Equal([(plain, Path.Combine(runDir, "1"), true), (system, Path.Combine(runDir, "2"), false)], records.Select(r => (r.Folder, r.Aside, r.SystemCleared)));
        Assert.Equal([Ico, Ini], records[0].Files);
        Assert.Equal((Row(plan, plain).Disk.Marker!.Key, Now.ToString("o")), (records[0].Key, records[0].RemovedAt));
    }

    [Fact]
    public async Task RunCovers_RemovedBefore_ComesBackUnchecked()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        await shelf.Remove(await shelf.Find());
        var fresh = shelf.Work(@"완료\x", pages: 1);
        Shelf.Page(fresh, 1, seed: 20);

        var plan = await shelf.Find();

        Assert.Equal((CoverState.New, true), (Row(plan, folder).State, Row(plan, folder).NeedsReview));
        Assert.Equal((CoverState.New, false), (Row(plan, fresh).State, Row(plan, fresh).NeedsReview));
    }

    [Fact]
    public async Task RunCovers_AsideCopies_AreNeverRows()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        var result = await shelf.Remove(await shelf.Find());
        Assert.NotNull(FolderIcon.Inspect(Path.Combine(result.RunDirs[0], "1")).Marker);   // 걷은 자리에도 우리 표식이 있음

        var plan = await shelf.Find();

        Assert.Equal([folder], plan.Items.Select(i => i.Folder));
        Assert.Equal((0, 0), ((await shelf.Remove(plan)).Moved, shelf.Progress.Items.Count));
    }

    [Fact]
    public async Task RunCovers_ArtistFolderInsideAnother_ListsTheCoverOnce_UnderItsOwnArtist()
    {
        // 모음 폴더 줄이 겹치면 A도, 그 안의 B도 작가 폴더 → B의 표지는 B의 줄로만 나오고 걷은 기록도 B에
        using var shelf = new Shelf();
        Directory.CreateDirectory(shelf.At("B", "번역"));
        var folder = shelf.Work(@"B\완료\w");
        var settings = shelf.Settings();
        settings.ArtistRoots = ArtistLibrary.FormatRoots([shelf.Artist, shelf.At("B")]);
        using var runner = shelf.Runner(settings);
        await shelf.Apply(await shelf.Find(runner), runner);

        var plan = await shelf.Find(runner);

        Assert.Equal([(shelf.At("B"), folder, CoverState.Current)], plan.Items.Select(i => (i.Artist, i.Folder, i.State)));
        var result = await shelf.Remove(plan, runner);
        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.Equal([folder], CoverRecords.Read(shelf.At("B", ".nekoorg"), out _).Select(r => r.Folder));
        Assert.Empty(CoverRecords.Read(shelf.Records, out _));
    }

    [Fact]
    public async Task RemoveCovers_IconFollowedTheWorkToDuplicate_IsFoundAndRemoved()
    {
        using var shelf = new Shelf();
        shelf.Work(@"완료\가", pages: 5);
        ShelfTestHelpers.AppendDone(shelf.At("완료"), new DoneEntry("가", BookClass.Raw, @"D:\x\미번역\가", "2026-12-15T10:00:00"));
        await shelf.Dress();
        shelf.Work(@"번역\나", pages: 5);   // 더 좋은 판이 생김 → 작가 정리가 완료의 가를 중복으로 옮김
        using var runner = shelf.Runner();
        var artistPlan = await runner.RunArtistAsync(new ListProgress(), CancellationToken.None);
        await runner.ApplyArtistAsync(artistPlan, [.. artistPlan.Moves], new ListProgress(), CancellationToken.None);
        var folder = Assert.Single(Directory.GetDirectories(shelf.At("중복"), "가", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(folder, Ico)));

        var plan = await shelf.Find(runner);
        var result = await shelf.Remove(plan, runner);

        Assert.Equal((CoverState.Leftover, CoverReason.OutsideDone), (Row(plan, folder).State, Row(plan, folder).Reason));
        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.False(File.Exists(Path.Combine(folder, Ico)) || File.Exists(Path.Combine(folder, Ini)) || HasSystem(folder));
    }

    [Fact]
    public async Task RemoveCovers_HiddenIconFolder_IsFoundAndBecomesJustHidden()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        SetBit(folder, FileAttributes.Hidden);   // 숨김 + 시스템 → 여느 훑기는 안 들어감
        try
        {
            var plan = await shelf.Find();
            var result = await shelf.Remove(plan);

            Assert.Equal(CoverState.Leftover, Row(plan, folder).State);
            Assert.Equal((1, 0), (result.Moved, result.Failed));
            Assert.Equal((true, false), (File.GetAttributes(folder).HasFlag(FileAttributes.Hidden), HasSystem(folder)));
            Assert.Equal(["p1.png", "p2.png"], ImageTestHelpers.FilesUnder(folder));
        }
        finally { DropBit(folder, FileAttributes.Hidden | FileAttributes.System); }
    }

    [Fact]
    public async Task RemoveCovers_StoppedHalfway_RecordsWhatMoved_AndTheRestComesOffNextTime()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        using var runner = shelf.Runner();
        runner.CoverWriteOverride = (_, step) => { if (step == CoverStep.MoveIni) throw new IOException("stop"); };

        var result = await shelf.Remove(await shelf.Find(runner), runner);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Contains("덜 걷은", Assert.Single(shelf.Progress.Items).Error);
        var first = Assert.Single(CoverRecords.Read(shelf.Records, out _));
        Assert.Equal([Ico], first.Files);
        Assert.True(first.SystemCleared);
        Assert.Equal([Path.GetDirectoryName(first.Aside)!], result.RunDirs);

        runner.CoverWriteOverride = null;
        var rest = await shelf.Remove(await shelf.Find(runner), runner);

        Assert.Equal((1, 0), (rest.Moved, rest.Failed));
        Assert.Equal([Path.Combine(shelf.Records, "covers", "20261209-102030-2")], rest.RunDirs);   // 같은 초여도 앞의 자리와 섞지 않음
        Assert.Equal(["p1.png", "p2.png"], ImageTestHelpers.FilesUnder(folder));
    }

    [Fact]
    public async Task RemoveCovers_PagesChangedAfterTheFind_FailsAndMovesNothing()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        var plan = await shelf.Find();
        Shelf.Page(folder, 3, seed: 3);
        var before = Snapshot(shelf.Artist);

        var result = await shelf.Remove(plan);

        Assert.Equal((0, 1, 0), (result.Moved, result.Failed, result.RunDirs.Count));
        Assert.Contains("찾은 뒤에 작품이 바뀌었다냥", Assert.Single(shelf.Progress.Items).Error);
        Assert.Equal(before, Snapshot(shelf.Artist));   // 빈 걷은 자리도 안 남음
    }

    [Fact]
    public async Task RemoveCovers_Cancelled_StillRecordsWhatWasRemoved()
    {
        using var shelf = new Shelf();
        string a = shelf.Work(@"완료\a"), b = shelf.Work(@"완료\b");
        await shelf.Dress();
        using var runner = shelf.Runner();
        var plan = await shelf.Find(runner);
        using var cancel = new CancellationTokenSource();
        var progress = new ListProgress { OnReport = _ => cancel.Cancel() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RemoveCoversAsync(plan, [.. plan.Items], progress, cancel.Token));

        Assert.Equal((false, true), (File.Exists(Path.Combine(a, Ico)), File.Exists(Path.Combine(b, Ico))));
        Assert.Equal([a], CoverRecords.Read(shelf.Records, out _).Select(r => r.Folder));
    }

    [Fact]
    public async Task RemoveCovers_RecordCannotBeWritten_StaysRemoved_AndWarns()
    {
        using var shelf = new Shelf();
        var folder = shelf.Work(@"완료\w");
        await shelf.Dress();
        var plan = await shelf.Find();
        Directory.CreateDirectory(Path.Combine(shelf.Records, CoverRecords.FileName));   // 기록 파일 자리에 폴더 → 못 씀

        var result = await shelf.Remove(plan);

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.False(File.Exists(Path.Combine(folder, Ico)));
        Assert.Contains("기록을 쓰지 못했다냥", shelf.Progress.Items[^1].Warning);
        Assert.Equal(folder, shelf.Progress.Items[^1].Item);
    }
}
