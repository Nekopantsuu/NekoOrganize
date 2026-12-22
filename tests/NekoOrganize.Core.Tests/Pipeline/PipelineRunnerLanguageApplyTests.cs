using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 언어로 나누기(정리) — 고른 줄의 작품을 읽은 언어의 자리로 옮김. 임시 폴더의 가짜 작품으로 돎(글 읽기는 대역).
/// 고르지 않은 줄·확인 필요 줄은 안 옮기고, 있는 것을 덮지 않고, 찾은 뒤 바뀐 작품과 NekoManga 결과가 생긴 작품은 안 옮겨야 함.</summary>
public class PipelineRunnerLanguageApplyTests
{
    /// <summary>글 읽기 대역: 작품 폴더 이름의 앞 두 글자로 (ko·ja, 그 밖은 일본어·영어가 섞임)</summary>
    private static LetterCounts? ByFolderName(string pagePath) => Path.GetFileName(Path.GetDirectoryName(pagePath)!)[..2] switch
    {
        "ko" => new LetterCounts(30, 2, 0, 1),
        "ja" => new LetterCounts(0, 20, 10, 1),
        _ => new LetterCounts(0, 20, 5, 20),
    };

    private static (PipelineRunner Runner, AppSettings Settings) LanguageRunner(TempDir t, Func<string, LetterCounts?>? read = null)
    {
        var settings = new AppSettings { ArtistRoots = t.At("root") };
        var runner = Runner(t, settings);
        runner.ReadPageOverride = read ?? ByFolderName;
        return (runner, settings);
    }

    private static Task<LanguagePlan> Find(PipelineRunner runner) => runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

    private static Task<ApplyResult> Apply(PipelineRunner runner, LanguagePlan plan, ListProgress? progress = null, IEnumerable<LanguageItem>? chosen = null) =>
        runner.ApplyLanguageAsync(plan, [.. chosen ?? plan.Moves], progress ?? new ListProgress(), CancellationToken.None);

    private static LanguageItem ItemOf(LanguagePlan plan, string name) => plan.Items.Single(i => i.Book.Name == name);

    [Fact]
    public async Task Apply_MovesEachBookToItsLanguagesPlace_AndWritesWhereItCameFrom()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "ja_raw"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "ko_misfiled"), 10, 5);
        MakeFakeBook(Path.Combine(a, "번역", "ja_misfiled"), 20, 5);
        MakeFakeBook(Path.Combine(a, "번역", "ko_ok"), 30, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "시리즈", "ja_v1"), 40, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);

        var result = await Apply(runner, plan);

        Assert.Equal((4, 0), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "미번역", "일본어", "ja_raw")).Length);
        Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "번역", "ko_misfiled")).Length);
        Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "미번역", "일본어", "ja_misfiled")).Length);
        Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "미번역", "일본어", "시리즈", "ja_v1")).Length);   // 사용자의 하위 폴더는 살림
        Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "번역", "ko_ok")).Length);
        Assert.False(Directory.Exists(Path.Combine(a, "미번역", "ja_raw")));
        var records = HoldFolder.ReadRecords(Path.Combine(a, PipelineRunner.LanguageRecordFolder));
        Assert.Equal(4, records.Count);
        Assert.Contains(records, r => r.From == Path.Combine(a, "미번역", "ja_raw") && r.To == Path.Combine(a, "미번역", "일본어", "ja_raw") && r.Pages == 5);
        Assert.Equal([Path.Combine(a, PipelineRunner.LanguageRecordFolder)], result.RunDirs);
    }

    [Fact]
    public async Task Apply_ThenFindAgain_EverythingStays_AndNothingIsReadAgain()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "ja_raw"), 1, 5);
        MakeFakeBook(t.At("root", "A", "미번역", "ko_misfiled"), 10, 5);
        var reads = 0;
        var (runner, _) = LanguageRunner(t, p => { Interlocked.Increment(ref reads); return ByFolderName(p); });
        using var _r = runner;
        await Apply(runner, await Find(runner));
        reads = 0;

        var again = await Find(runner);

        Assert.All(again.Items, i => Assert.Equal(LanguageAction.Stay, i.Action));
        Assert.Equal(2, again.Items.Count);
        Assert.Equal(0, reads);   // 옮긴 작품의 읽은 결과는 새 자리로 따라감
    }

    /// <summary>지문 캐시에 그 작품의 지문을 심어 둠 (작가 찾기가 뽑아 둔 것처럼)</summary>
    private static void SeedPrints(TempDir t, string book)
    {
        var cache = FingerprintCache.Load(t.At("cache", "pages.bin"));
        cache.Store(book, [.. BookScanner.ListPages(book).Select(p => (p, FakeHash(Path.Combine(book, p.Name))!))]);
        Assert.True(cache.Save());
    }

    [Fact]
    public async Task Apply_MovedBooks_TakeTheirPrintsAlong()
    {
        // 언어 정리로 옮긴 작품도 작가 찾기가 다시 훑음 → 지문을 새 자리로 옮겨 적어 다시 안 뽑게
        using var t = new TempDir();
        var from = MakeFakeBook(t.At("root", "A", "미번역", "ko_misfiled"), 10, 5);
        SeedPrints(t, from);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;

        var result = await Apply(runner, await Find(runner));

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        var to = t.At("root", "A", "번역", "ko_misfiled");
        var page = BookScanner.ListPages(to)[0];
        var cache = FingerprintCache.Load(t.At("cache", "pages.bin"));
        Assert.NotNull(cache.Find(to, page));
        Assert.Null(cache.Find(from, page));
    }

    [Fact]
    public async Task Apply_ABrokenPrintCache_IsLeftAsItIs()
    {
        // 못 읽는 지문 캐시는 빈 캐시로 읽힘 → 옮겨 적을 것이 없으니 파일을 빈 캐시로 덮지 않음
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "ko_misfiled"), 10, 5);
        byte[] junk = [1, 2, 3, 4, 5, 6, 7, 8];
        Directory.CreateDirectory(t.At("cache"));
        File.WriteAllBytes(t.At("cache", "pages.bin"), junk);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;

        var result = await Apply(runner, await Find(runner));

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.Equal(junk, File.ReadAllBytes(t.At("cache", "pages.bin")));
    }

    [Fact]
    public async Task Apply_OnlyMovesTheChosenLines_AndNeverAReviewLine()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "ja_one"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "ja_two"), 10, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "mixed"), 20, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);

        var result = await Apply(runner, plan, chosen: [ItemOf(plan, "ja_one"), ItemOf(plan, "mixed")]);

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "일본어", "ja_one")));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "ja_two")));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "mixed")));
    }

    [Fact]
    public async Task Apply_SameNameAlreadyAtTheTarget_IsNotOverwritten_AndTheLineFails()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        var source = MakeFakeBook(Path.Combine(a, "미번역", "ko_twice"), 1, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        var there = MakeFakeBook(Path.Combine(a, "번역", "ko_twice"), 50, 3);   // 찾은 뒤에 같은 이름이 생김
        var progress = new ListProgress();

        var result = await Apply(runner, plan, progress);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(source).Length);
        Assert.Equal(3, Directory.GetFiles(there).Length);
        Assert.Contains(progress.Items, p => p.Item == source && p.Error != null);
    }

    [Fact]
    public async Task Apply_AnEmptyFolderWithTheSameNameAtTheTarget_IsNotFilled()
    {
        // 이번 실행이 만든 자리가 아니면 폴더만 있어도 남의 것 — 섞어 넣지 않음
        using var t = new TempDir();
        var a = t.At("root", "A");
        var source = MakeFakeBook(Path.Combine(a, "미번역", "ko_series"), 1, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        Directory.CreateDirectory(Path.Combine(a, "번역", "ko_series", "1권"));

        var result = await Apply(runner, plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(source).Length);
    }

    [Fact]
    public async Task Apply_ABookInsideAnotherBook_BothArriveTogether()
    {
        // 작품 폴더 안에 또 작품이 있으면 바깥 것은 쪽만 옮기고, 안쪽 것은 그 아래 제자리로 감
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "ja_outer"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "ja_outer", "ja_inner"), 10, 4);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);

        var result = await Apply(runner, plan, chosen: plan.Moves.Reverse());   // 고른 차례와 상관없음

        Assert.Equal((2, 0), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(Path.Combine(a, "미번역", "일본어", "ja_outer")).Length);
        Assert.Equal(4, Directory.GetFiles(Path.Combine(a, "미번역", "일본어", "ja_outer", "ja_inner")).Length);
    }

    [Fact]
    public async Task Apply_AFolderMadeByAnInnerBookOfAnotherWork_IsNotFilledByASameNamedBook()
    {
        // 미번역\X\Y(안쪽만 옮김)가 만든 일본어\X 자리에, 다른 작품인 미번역\중국어\X의 쪽을 섞어 넣지 않음
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "ja_x", "ja_y"), 1, 5);
        var other = MakeFakeBook(Path.Combine(a, "미번역", "중국어", "ja_x"), 10, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);

        var result = await Apply(runner, plan);

        Assert.Equal((1, 1), (result.Moved, result.Failed));
        Assert.Equal(5, Directory.GetFiles(other).Length);
        Assert.Empty(Directory.GetFiles(Path.Combine(a, "미번역", "일본어", "ja_x")));
    }

    [Fact]
    public async Task Apply_RecordCannotBeWritten_TheMoveStands_AndTheLineIsWarned()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        var source = MakeFakeBook(Path.Combine(a, "미번역", "ja_raw"), 1, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        File.WriteAllText(Path.Combine(a, PipelineRunner.LanguageRecordFolder), "");   // 기록 폴더 자리에 파일 → 기록을 못 씀
        var progress = new ListProgress();

        var result = await Apply(runner, plan, progress);

        Assert.Equal((1, 0), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "일본어", "ja_raw")));
        Assert.Contains(progress.Items, p => p.Item == source && p.Warning != null && p.Error == null);
        Assert.Empty(result.RunDirs);
    }

    [Fact]
    public async Task Apply_Cancelled_StillWritesTheRecordOfWhatMoved()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "ja_one"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "ja_two"), 10, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        using var cts = new CancellationTokenSource();
        var progress = new ListProgress { OnReport = p => { if (p.Done) cts.Cancel(); } };   // 첫 줄을 옮긴 뒤 멈춤

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.ApplyLanguageAsync(plan, [.. plan.Moves], progress, cts.Token));

        Assert.Single(HoldFolder.ReadRecords(Path.Combine(a, PipelineRunner.LanguageRecordFolder)));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "ja_two")));
    }

    [Fact]
    public async Task Apply_BookChangedAfterTheFind_IsNotMoved()
    {
        using var t = new TempDir();
        var source = MakeFakeBook(t.At("root", "A", "미번역", "ja_grew"), 1, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        File.WriteAllBytes(Path.Combine(source, "p9.jpg"), [1, 2, 3]);

        var result = await Apply(runner, plan);

        Assert.Equal((0, 1), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(source));
    }

    [Fact]
    public async Task Apply_BookThatGotANekoMangaResultAfterTheFind_IsNotMoved()
    {
        // 찾은 뒤에 번역을 시작한 작품 — 옮기면 NekoManga가 원본을 잃음
        using var t = new TempDir();
        var a = t.At("root", "A");
        var source = MakeFakeBook(Path.Combine(a, "미번역", "ja_started"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "ja_free"), 10, 5);
        var (runner, _) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        MakeFakeResult(source, Path.Combine(a, "번역", "ja_started_neko"), 1, 2);

        var result = await Apply(runner, plan);

        Assert.Equal((1, 1), (result.Moved, result.Failed));
        Assert.True(Directory.Exists(source));
        Assert.True(Directory.Exists(Path.Combine(a, "미번역", "일본어", "ja_free")));
    }

    [Fact]
    public async Task Apply_PlanMadeUnderOtherSettings_IsRefused()
    {
        using var t = new TempDir();
        var source = MakeFakeBook(t.At("root", "A", "미번역", "ja_raw"), 1, 5);
        var (runner, settings) = LanguageRunner(t);
        using var _r = runner;
        var plan = await Find(runner);
        settings.LanguageJapaneseName = "일어";

        await Assert.ThrowsAsync<PipelineRefusedException>(() => Apply(runner, plan));
        Assert.True(Directory.Exists(source));
    }

    [Fact]
    public async Task Find_UsesTheLanguageFolderNamesFromTheSettings_AndRefusesNamesThatCannotBeUsed()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "ja_raw"), 1, 5);
        var (runner, settings) = LanguageRunner(t);
        using var _r = runner;
        settings.LanguageJapaneseName = "日本語";

        Assert.Equal(t.At("root", "A", "미번역", "日本語", "ja_raw"), Assert.Single((await Find(runner)).Items).Target);

        settings.LanguageJapaneseName = "완료";   // 이 앱이 쓰는 폴더 이름
        await Assert.ThrowsAsync<PipelineRefusedException>(() => Find(runner));
    }
}
