using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 찾기 — 훑기 → 지문 → 맞대기 → 고르기를 임시 폴더의 합성 라이브러리로 끝까지 돈다.
/// 캐시는 임시 폴더에 둔다(CacheDirOverride). 찾기는 아무것도 옮기지 않는다.</summary>
public class PipelineRunnerFindTests
{
    private static string[] Show(DedupePlan plan) =>
        [.. plan.Groups.Select(g => string.Join(" | ", g.Items.Select(i => i.Action == PlanAction.Keep ? $"{i.Book.Name}:남김" : $"{i.Book.Name}:치움→{i.Keeper!.Name}")))];

    [Fact]
    public async Task RealPictures_TheRawCopyOfAnUncensoredTranslatedBook_IsPlannedForRemoval()
    {
        // 진짜 그림 파일로: 무검열 번역본(가로쓰기 글자·작은 JPEG)과 검열된 원본(모자이크·막대·세로쓰기 글자·PNG)
        using var t = new TempDir();
        var arts = Enumerable.Range(1, 12).ToArray();
        WriteWork(t.At("완성", "작품 A [번역]"), arts, ".jpg", text: 55, verticalText: false, edit: Smaller);
        WriteWork(t.At("원본", "작품 A"), arts, ".png", text: 1, verticalText: true, edit: Censored);
        WriteWork(t.At("원본", "작품 B"), Enumerable.Range(100, 10), ".png");
        var before = ImageTestHelpers.FilesUnder(t.Root);
        using var runner = Runner(t);

        var plan = await runner.RunAsync(
            [new LibraryFolder(BookClass.UncensoredTranslated, t.At("완성")), new LibraryFolder(BookClass.Raw, t.At("원본"))], new ListProgress(), CancellationToken.None);

        Assert.Equal(["작품 A [번역]:남김 | 작품 A:치움→작품 A [번역]"], Show(plan));
        var removal = Assert.Single(plan.Removals);
        Assert.Equal((12, 12), (removal.Match!.Matched, removal.Match.Evidence));
        Assert.True(removal.Match.DiffRate <= PageHash.MaxDistance);
        Assert.Equal(3, plan.BookCount);
        Assert.Empty(plan.Skipped);
        Assert.Empty(runner.Problems);
        Assert.Equal(before, ImageTestHelpers.FilesUnder(t.Root).Where(f => !f.StartsWith("cache")));   // 찾기는 라이브러리를 건드리지 않는다
    }

    [Fact]
    public async Task RealPictures_TextOnlyBooksWithDifferentText_AreNotGrouped()
    {
        // 글만 있는 두 작품(틀은 같고 글이 다르다): 쪽 지문만으로는 서로 닮았다 — 같은 작품으로 묶이면 안 된다
        using var t = new TempDir();
        foreach (var (name, first) in new[] { ("소설 1권", 1), ("소설 2권", 100) })
        {
            Directory.CreateDirectory(t.At("lib", name));
            for (int i = 0; i < 10; i++)
            {
                using var page = SyntheticPages.TextPage(first + i);
                ImageTestHelpers.WriteImage(t.At("lib", name, $"{i + 1:000}.png"), page);
            }
        }
        using var runner = Runner(t);

        var plan = await runner.RunAsync([new LibraryFolder(BookClass.Raw, t.At("lib"))], new ListProgress(), CancellationToken.None);

        Assert.Empty(plan.Groups);
    }

    [Fact]
    public async Task NameTags_FromTheSettings_DecideWhichCopyStays()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("섞인 폴더", "작품 C"), 1, 12);
        MakeFakeBook(t.At("섞인 폴더", "작품 C [무검열]"), 1, 12);
        var settings = new AppSettings { LibraryFolders = LibraryFolder.Format([new LibraryFolder(BookClass.Raw, t.At("섞인 폴더"))]) };
        using var runner = Runner(t, settings);
        runner.HashPageOverride = FakeHash;

        var plan = await runner.RunAsync(new ListProgress(), CancellationToken.None);   // 설정의 라이브러리 폴더로

        Assert.Equal(["작품 C [무검열]:남김 | 작품 C:치움→작품 C [무검열]"], Show(plan));
        var kept = plan.Groups[0].Items[0].Book;
        Assert.Equal((BookClass.Uncensored, "무검열"), (kept.Class, kept.UncensoredTag));

        // 이름 낱말을 끄면 둘 다 미번역이다 → 같은 분류의 규칙(경로 순)으로 하나만 남는다
        using var plain = Runner(t, new AppSettings { LibraryFolders = settings.LibraryFolders, UseNameTags = false });
        plain.HashPageOverride = FakeHash;
        Assert.Equal(["작품 C:남김 | 작품 C [무검열]:치움→작품 C"], Show(await plain.RunAsync(new ListProgress(), CancellationToken.None)));
    }

    [Fact]
    public async Task MinSharedPercent_FromTheSettings_IsUsed()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("무검열", "작품"), 1, 17);
        MakeFakeBook(t.At("번역", "작품"), [.. Enumerable.Range(1, 17), 700, 701, 702]);   // 20쪽 가운데 17쪽(85%)만 겹친다
        LibraryFolder[] folders = [new(BookClass.Uncensored, t.At("무검열")), new(BookClass.Translated, t.At("번역"))];

        using var strict = Runner(t, new AppSettings { MinSharedPercent = 90 });
        strict.HashPageOverride = FakeHash;
        using var loose = Runner(t, new AppSettings { MinSharedPercent = 85 });
        loose.HashPageOverride = FakeHash;

        Assert.Empty((await strict.RunAsync(folders, new ListProgress(), CancellationToken.None)).Removals);
        Assert.Single((await loose.RunAsync(folders, new ListProgress(), CancellationToken.None)).Removals);
    }

    [Fact]
    public async Task BookWithAPageThatCannotBeRead_IsSkipped_NotJudged()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("lib", "멀쩡한 판"), 1, 12);
        MakeFakeBook(t.At("lib2", "깨진 쪽이 든 판"), 1, 12);
        File.WriteAllBytes(t.At("lib2", "깨진 쪽이 든 판", "bad1.jpg"), new byte[30]);
        MakeFakeBook(t.At("lib2", "못 읽는 형식이 든 판"), 1, 12);
        File.WriteAllBytes(t.At("lib2", "못 읽는 형식이 든 판", "p13.avif"), new byte[30]);
        int hashed = 0;
        using var runner = Runner(t);
        runner.HashPageOverride = path => { Interlocked.Increment(ref hashed); return FakeHash(path); };

        var plan = await runner.RunAsync(
            [new LibraryFolder(BookClass.Raw, t.At("lib")), new LibraryFolder(BookClass.UncensoredTranslated, t.At("lib2"))], new ListProgress(), CancellationToken.None);

        // 둘 다 분류가 더 높지만, 무엇이 들었는지 모르는 작품을 근거로 멀쩡한 판을 치우지 않는다
        Assert.Empty(plan.Groups);
        Assert.Equal([("깨진 쪽이 든 판", SkipReason.UnreadablePages), ("못 읽는 형식이 든 판", SkipReason.UnreadablePages)], plan.Skipped.Select(s => (s.Book.Name, s.Reason)));
        Assert.Equal(12 + 13 + 12, hashed);   // 못 읽는 형식(avif)은 읽으려 들지도 않는다
    }

    [Fact]
    public async Task SecondRun_ReusesTheCache_AndRereadsOnlyWhatChanged()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("lib", "a"), 1, 12);
        MakeFakeBook(t.At("lib", "b"), 1, 12);
        LibraryFolder[] folders = [new(BookClass.Raw, t.At("lib"))];
        int hashed = 0;
        async Task<DedupePlan> Find()
        {
            hashed = 0;
            using var runner = Runner(t);
            runner.HashPageOverride = path => { Interlocked.Increment(ref hashed); return FakeHash(path); };
            return await runner.RunAsync(folders, new ListProgress(), CancellationToken.None);
        }

        var first = await Find();
        Assert.Equal(24, hashed);
        Assert.True(File.Exists(t.At("cache", "pages.bin")));

        var second = await Find();
        Assert.Equal(0, hashed);                                   // 전부 캐시에서
        Assert.Equal(Show(first), Show(second));

        File.WriteAllBytes(t.At("lib", "b", "p3.jpg"), new byte[77]);   // 한 쪽이 다시 저장됐다
        MakeFakeBook(t.At("lib", "c"), 50, 5);                          // 작품이 하나 늘었다
        await Find();
        Assert.Equal(1 + 5, hashed);
    }

    [Fact]
    public async Task ListedFolderThatIsUnplugged_KeepsItsCachedHashes()
    {
        // 외장 드라이브를 뺀 채로 한 번 찾았다고 그 드라이브의 지문을 버리면, 다시 꽂았을 때 전부 다시 읽는다(몇 시간)
        using var t = new TempDir();
        MakeFakeBook(t.At("늘 있는 폴더", "a"), 1, 12);
        MakeFakeBook(t.At("외장 드라이브", "b"), 101, 12);
        LibraryFolder[] folders = [new(BookClass.Raw, t.At("늘 있는 폴더")), new(BookClass.Raw, t.At("외장 드라이브"))];
        int hashed = 0;
        async Task Find()
        {
            hashed = 0;
            using var runner = Runner(t);
            runner.HashPageOverride = path => { Interlocked.Increment(ref hashed); return FakeHash(path); };
            await runner.RunAsync(folders, new ListProgress(), CancellationToken.None);
        }

        await Find();
        Assert.Equal(24, hashed);
        Directory.Move(t.At("외장 드라이브"), t.At("뺀 드라이브"));      // 목록에는 그대로 있는데 폴더가 없다
        await Find();
        Assert.Equal(0, hashed);
        Directory.Move(t.At("뺀 드라이브"), t.At("외장 드라이브"));      // 다시 꽂았다

        await Find();

        Assert.Equal(0, hashed);
    }

    [Fact]
    public void PrunableRoots_AreTheFoldersThatWereScannedWithoutTrouble()
    {
        // 지문을 가지치기해도 되는 곳: 있는 폴더이고, 그 아래에서 문제(못 읽은 하위 폴더 등)가 없었던 라이브러리 폴더뿐이다
        using var t = new TempDir();
        string fine = t.At("멀쩡한 폴더"), troubled = t.At("문제가 난 폴더"), missing = t.At("없는 폴더");
        Directory.CreateDirectory(fine);
        Directory.CreateDirectory(Path.Combine(troubled, "못 읽은 하위 폴더"));
        LibraryFolder[] folders = [new(BookClass.Raw, fine), new(BookClass.Raw, troubled), new(BookClass.Raw, missing)];
        ScanProblem[] problems = [new(Path.Combine(troubled, "못 읽은 하위 폴더"), "접근 거부"), new(missing, "없음"), new(t.At("멀쩡한 폴더 2"), "이름만 비슷한 다른 폴더")];

        Assert.Equal([fine], PipelineRunner.PrunableRoots(folders, problems));
        Assert.Equal([fine, troubled], PipelineRunner.PrunableRoots(folders, []));
    }

    [Fact]
    public async Task Cancelled_Throws_AndKeepsTheHashesItAlreadyMade()
    {
        using var t = new TempDir();
        for (int b = 0; b < 30; b++) MakeFakeBook(t.At("lib", $"작품 {b:00}"), b * 20 + 1, 8);
        LibraryFolder[] folders = [new(BookClass.Raw, t.At("lib"))];
        using var cts = new CancellationTokenSource();
        int hashed = 0;
        using (var runner = Runner(t))
        {
            runner.HashPageOverride = path => { if (Interlocked.Increment(ref hashed) == 60) cts.Cancel(); return FakeHash(path); };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(folders, new ListProgress(), cts.Token));
        }
        Assert.InRange(hashed, 60, 239);

        int again = 0;
        using var next = Runner(t);
        next.HashPageOverride = path => { Interlocked.Increment(ref again); return FakeHash(path); };
        await next.RunAsync(folders, new ListProgress(), CancellationToken.None);

        Assert.True(again < 240, "멈추기 전에 뽑은 지문이 캐시에 남아 있어야 한다");
        Assert.True(again > 0);
    }

    [Fact]
    public async Task NoLibraryFolders_IsAPreparationFailure()
    {
        using var t = new TempDir();
        using var runner = Runner(t);

        // 버그가 아니라 "시작할 수 없음"이다 — 화면이 까닭을 그대로 보이는 예외로 구별한다
        var none = await Assert.ThrowsAsync<PipelineRefusedException>(() => runner.RunAsync([], new ListProgress(), CancellationToken.None));
        var missing = await Assert.ThrowsAsync<PipelineRefusedException>(() =>
            runner.RunAsync([new LibraryFolder(BookClass.Raw, t.At("없는 폴더")), new LibraryFolder(BookClass.Raw, t.At("또 없는 폴더"))], new ListProgress(), CancellationToken.None));

        Assert.NotEmpty(none.Message);
        Assert.NotEqual(none.Message, missing.Message);
        Assert.False(Directory.Exists(t.At("cache")));   // 준비에서 멈추면 아무것도 만들지 않는다
    }

    [Fact]
    public async Task Plan_CarriesTheBasisItWasMadeFrom()
    {
        // 계획은 어떤 라이브러리 폴더·분류·낱말·비율로 만들었는지를 들고 다닌다 — 정리할 때 지금 설정과 견준다
        using var t = new TempDir();
        MakeFakeBook(t.At("lib", "a"), 1, 12);
        var settings = new AppSettings { LibraryFolders = LibraryFolder.Format([new LibraryFolder(BookClass.Raw, t.At("lib"))]) };
        using var runner = Runner(t, settings);
        runner.HashPageOverride = FakeHash;

        var plan = await runner.RunAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(DedupePlan.BasisOf(settings), plan.Basis);
        Assert.NotEmpty(plan.Basis);
        // 경로의 대소문자·끝의 역슬래시·폴더의 차례는 바탕을 바꾸지 않는다. 분류는 바꾼다
        LibraryFolder a = new(BookClass.Raw, @"D:\만화\a"), b = new(BookClass.Uncensored, @"D:\만화\b");
        Assert.Equal(DedupePlan.BasisOf([a, b], settings), DedupePlan.BasisOf([b with { Path = @"d:\만화\B\" }, a], settings));
        Assert.NotEqual(DedupePlan.BasisOf([a, b], settings), DedupePlan.BasisOf([a, b with { Class = BookClass.Raw }], settings));
        Assert.False(new DedupePlan([], [], 0).IsCurrentFor(settings));   // 바탕을 모르는 계획은 지금 것이 아니다
    }

    [Fact]
    public async Task OneMissingFolder_IsAProblem_TheRestIsStillSearched()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("lib", "a"), 1, 12);
        MakeFakeBook(t.At("lib", "b"), 1, 12);
        using var runner = Runner(t);
        runner.HashPageOverride = FakeHash;

        var plan = await runner.RunAsync(
            [new LibraryFolder(BookClass.Raw, t.At("꺼 둔 드라이브")), new LibraryFolder(BookClass.Raw, t.At("lib"))], new ListProgress(), CancellationToken.None);

        Assert.Single(plan.Groups);
        Assert.Equal(t.At("꺼 둔 드라이브"), Assert.Single(runner.Problems).Path);
    }

    [Fact]
    public async Task Progress_GoesThroughThePhasesInOrder_AndEndsAtAHundred()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("lib", "a"), 1, 12);
        MakeFakeBook(t.At("lib", "b"), 1, 12);
        var progress = new ListProgress();
        using var runner = Runner(t);
        runner.HashPageOverride = FakeHash;

        await runner.RunAsync([new LibraryFolder(BookClass.Raw, t.At("lib"))], progress, CancellationToken.None);

        var phases = progress.Items.Select(p => p.Phase).ToList();
        Assert.Equal([JobPhase.Scan, JobPhase.Fingerprint, JobPhase.Match, JobPhase.Plan], phases.Distinct());
        Assert.Equal(phases.Order(), phases);                              // 뒤 단계에서 앞 단계로 돌아가지 않는다
        var percents = progress.Items.Select(p => p.Percent).ToList();
        Assert.Equal(percents.Order(), percents);                          // 진행률은 줄지 않는다
        Assert.Equal(100, percents[^1]);
        Assert.All(progress.Items, p => Assert.NotEmpty(p.Stage));
    }
}
