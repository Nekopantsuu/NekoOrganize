using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.Pipeline.PipelineTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>PipelineRunner의 언어로 나누기(찾기) — 작가 폴더의 미번역·번역 작품마다 글을 읽어 갈 자리를 정함. 임시 폴더의 가짜 작품으로 돎(글 읽기는 대역, 그림·모델 없음).
/// 찾기는 아무것도 옮기지 않아야 하고, NekoManga 결과가 얽힌 작품과 무검열 폴더는 읽지도 옮기지도 않아야 함.</summary>
public class PipelineRunnerLanguageTests
{
    /// <summary>글 읽기 대역: 작품 폴더 이름의 앞 글자로 그 쪽의 글자 수를 줌 (ko·ja·zh·en·mix, bad는 못 읽은 쪽, 그 밖은 글 없음)</summary>
    private static LetterCounts? ByFolderName(string pagePath)
    {
        var name = Path.GetFileName(Path.GetDirectoryName(pagePath)!);
        return name[..2] switch
        {
            "ko" => new LetterCounts(30, 2, 0, 1),
            "ja" => new LetterCounts(0, 20, 10, 1),
            "zh" => new LetterCounts(0, 0, 30, 0),
            "en" => new LetterCounts(0, 0, 0, 40),
            "mi" => new LetterCounts(0, 20, 5, 20),
            "ba" => null,
            _ => new LetterCounts(0, 0, 0, 0),
        };
    }

    private static PipelineRunner LanguageRunner(TempDir t, Func<string, LetterCounts?>? read = null)
    {
        var runner = Runner(t, new AppSettings { ArtistRoots = t.At("root") });
        runner.ReadPageOverride = read ?? ByFolderName;
        return runner;
    }

    private static LanguageItem ItemOf(LanguagePlan plan, string name) => plan.Items.Single(i => i.Book.Name == name);

    [Fact]
    public async Task RunLanguage_SortsByWhatIsRead_AndMovesNothing()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "ja_raw"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "ko_misfiled"), 10, 5);
        MakeFakeBook(Path.Combine(a, "번역", "ko_ok"), 20, 5);
        MakeFakeBook(Path.Combine(a, "번역", "en_misfiled"), 30, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "일본어", "ja_sorted"), 40, 5);
        var before = Directory.GetDirectories(a, "*", SearchOption.AllDirectories).Order().ToList();
        using var runner = LanguageRunner(t);

        var plan = await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal((LanguageAction.ToLanguageFolder, Path.Combine(a, "미번역", "일본어", "ja_raw")), (ItemOf(plan, "ja_raw").Action, ItemOf(plan, "ja_raw").Target));
        Assert.Equal((LanguageAction.ToTranslated, Path.Combine(a, "번역", "ko_misfiled")), (ItemOf(plan, "ko_misfiled").Action, ItemOf(plan, "ko_misfiled").Target));
        Assert.Equal(LanguageAction.Stay, ItemOf(plan, "ko_ok").Action);
        Assert.Equal((LanguageAction.ToLanguageFolder, Path.Combine(a, "미번역", "영어", "en_misfiled")), (ItemOf(plan, "en_misfiled").Action, ItemOf(plan, "en_misfiled").Target));
        Assert.Equal(LanguageAction.Stay, ItemOf(plan, "ja_sorted").Action);
        Assert.Equal(new LetterCounts(150, 10, 0, 5), ItemOf(plan, "ko_ok").Letters);   // 다섯 쪽의 합
        Assert.Equal(5, ItemOf(plan, "ko_ok").PagesRead);
        Assert.Equal(3, plan.Moves.Count());
        Assert.Equal(before, Directory.GetDirectories(a, "*", SearchOption.AllDirectories).Order());   // 찾기는 아무것도 안 옮김
    }

    [Fact]
    public async Task RunLanguage_MixedUnreadableOrTextless_IsForReview()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "mix"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "bad"), 10, 5);
        MakeFakeBook(Path.Combine(a, "번역", "notext"), 20, 5);
        using var runner = LanguageRunner(t);

        var plan = await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.All(plan.Items, i => Assert.Equal((LanguageAction.Review, null), (i.Action, i.Target)));
        Assert.Equal(5, ItemOf(plan, "bad").PagesFailed);
        Assert.Empty(plan.Moves);
    }

    [Fact]
    public async Task RunLanguage_OnePageThatCannotBeRead_MakesTheBookForReview()
    {
        // 못 읽은 쪽이 있으면 나머지가 뚜렷해도 사용자가 봄
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "ja"), 1, 5);
        using var runner = LanguageRunner(t, path => path.EndsWith("p3.jpg") ? null : new LetterCounts(0, 30, 10, 0));

        var item = Assert.Single((await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None)).Items);

        Assert.Equal(LanguageAction.Review, item.Action);
        Assert.Equal((4, 1), (item.PagesRead, item.PagesFailed));
        Assert.Equal(BookLanguage.Japanese, item.Verdict.Language);   // 읽힌 쪽으로 본 언어는 알려 줌
    }

    [Fact]
    public async Task RunLanguage_BooksTiedToANekoMangaResult_AreHeld_AndNotRead()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        var inside = MakeFakeBook(Path.Combine(a, "미번역", "ja_with_result_inside"), 1, 5);
        MakeFakeResult(inside, Path.Combine(inside, "ja_with_result_inside_neko"), 1, 2);           // 번역 중 (2쪽뿐)
        var far = MakeFakeBook(Path.Combine(a, "번역", "ja_source_of_a_far_result"), 10, 5);
        MakeFakeResult(far, Path.Combine(a, "무검열", "묶음", "x_neko"), 10, 11, 12, 13, 14);        // 끝난 결과가 다른 판 폴더에
        var emptied = MakeFakeBook(Path.Combine(a, "미번역", "ja_with_empty_result"), 20, 5);
        Directory.CreateDirectory(Path.Combine(emptied, "ja_with_empty_result_neko", ".neko"));     // 쪽이 아직 없는 결과 폴더
        MakeFakeBook(Path.Combine(a, "미번역", "ja_free"), 30, 5);
        var read = new List<string>();
        using var runner = LanguageRunner(t, path => { lock (read) read.Add(path); return ByFolderName(path); });

        var plan = await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(LanguageAction.Held, ItemOf(plan, "ja_with_result_inside").Action);
        Assert.Equal(LanguageAction.Held, ItemOf(plan, "ja_source_of_a_far_result").Action);
        Assert.Equal(LanguageAction.Held, ItemOf(plan, "ja_with_empty_result").Action);
        Assert.Equal(LanguageAction.ToLanguageFolder, ItemOf(plan, "ja_free").Action);
        Assert.All(read, p => Assert.Contains("ja_free", p));                                         // 얽힌 작품은 읽지도 않음
        Assert.DoesNotContain(plan.Items, i => i.Book.Name.EndsWith("_neko"));                        // 결과 폴더는 줄이 아님
    }

    [Fact]
    public async Task RunLanguage_AResultWhoseRecordCannotBeRead_HoldsEveryBookOfThatArtist()
    {
        // 결과가 어느 원본의 것인지 모르면 그 작가의 작품은 아무것도 안 건드림 (번역 중인 원본을 옮기지 않게)
        using var t = new TempDir();
        var a = t.At("root", "A");
        var source = MakeFakeBook(Path.Combine(a, "미번역", "ja_source"), 1, 5);
        MakeFakeBook(Path.Combine(a, "미번역", "ja_other"), 10, 5);
        var result = MakeFakeResult(source, Path.Combine(a, "번역", "x_neko"), 1, 2);
        foreach (var owner in Directory.GetFiles(Path.Combine(result, ".neko"))) File.WriteAllText(owner, "{ 깨진");
        MakeFakeBook(t.At("root", "B", "미번역", "ja_free"), 20, 5);
        using var runner = LanguageRunner(t);

        var plan = await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(LanguageAction.Held, ItemOf(plan, "ja_source").Action);
        Assert.Equal(LanguageAction.Held, ItemOf(plan, "ja_other").Action);
        Assert.Equal(LanguageAction.ToLanguageFolder, ItemOf(plan, "ja_free").Action);   // 다른 작가는 그대로 읽음
        Assert.Contains(runner.Problems, p => p.Path == result);
    }

    [Fact]
    public async Task RunLanguage_UncensoredAndTheAppsOwnFolders_AreNotListed()
    {
        using var t = new TempDir();
        var a = t.At("root", "A");
        MakeFakeBook(Path.Combine(a, "미번역", "ja"), 1, 5);
        MakeFakeBook(Path.Combine(a, "무검열", "ko_uncensored"), 10, 5);
        MakeFakeBook(Path.Combine(a, "완료", "ko_done"), 20, 5);
        MakeFakeBook(Path.Combine(a, "중복", "번역", "ko_dup"), 30, 5);
        using var runner = LanguageRunner(t);

        var plan = await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(["ja"], plan.Items.Select(i => i.Book.Name));
    }

    [Fact]
    public async Task RunLanguage_UsesTheArtistsOwnFolderNames_OrTheFirstNameWhenThereIsNone()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "ko_a"), 1, 5);
        MakeFakeBook(t.At("root", "A", "번역완", "ko_keep"), 10, 5);      // 이 작가의 번역 폴더는 "번역완"
        MakeFakeBook(t.At("root", "B", "미번역", "ko_b"), 20, 5);         // 번역 폴더가 아직 없음
        MakeFakeBook(t.At("root", "C", "번역", "ja_c"), 30, 5);           // 미번역 폴더가 아직 없음
        using var runner = LanguageRunner(t);

        var plan = await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(t.At("root", "A", "번역완", "ko_a"), ItemOf(plan, "ko_a").Target);
        Assert.Equal(t.At("root", "B", "번역", "ko_b"), ItemOf(plan, "ko_b").Target);
        Assert.Equal(t.At("root", "C", "미번역", "일본어", "ja_c"), ItemOf(plan, "ja_c").Target);
    }

    [Fact]
    public async Task RunLanguage_ReadsOnlyTheSpreadPages_OfALongBook()
    {
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "ja_long"), 1, 60);
        var read = new List<string>();
        using var runner = LanguageRunner(t, path => { lock (read) read.Add(Path.GetFileName(path)); return new LetterCounts(0, 4, 1, 0); });   // 글이 적어 끝까지 읽음

        var item = Assert.Single((await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None)).Items);

        Assert.Equal(PipelineRunner.PagesToRead, read.Count);
        Assert.Equal(PipelineRunner.PagesToRead, item.PagesRead);
        Assert.DoesNotContain("p1.jpg", read);   // 표지
    }

    [Fact]
    public async Task RunLanguage_StopsReadingABook_OnceTheLanguageIsClear()
    {
        // 한 쪽 읽는 데 몇 초라, 뚜렷해지면 남은 쪽은 안 읽음 (적어도 두 쪽은 읽음)
        using var t = new TempDir();
        MakeFakeBook(t.At("root", "A", "미번역", "ja_long"), 1, 60);
        MakeFakeBook(t.At("root", "A", "미번역", "mix_long"), 100, 60);
        MakeFakeBook(t.At("root", "A", "미번역", "ko_long"), 200, 60);
        var read = new List<string>();
        using var runner = LanguageRunner(t, path =>
        {
            lock (read) read.Add(path);
            if (path.Contains("ja_long")) return new LetterCounts(0, 150, 50, 0);
            return path.Contains("ko_long") ? new LetterCounts(60, 50, 10, 0) : new LetterCounts(0, 50, 10, 60);
        });

        var plan = await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(2, ItemOf(plan, "ja_long").PagesRead);
        Assert.Equal(new LetterCounts(0, 300, 100, 0), ItemOf(plan, "ja_long").Letters);
        Assert.Equal(LanguageAction.ToLanguageFolder, ItemOf(plan, "ja_long").Action);
        // 가나가 섞인 번역본도 한글 쪽이 세 장 모이면 멈춤
        Assert.Equal(3, ItemOf(plan, "ko_long").PagesRead);
        Assert.Equal(LanguageAction.ToTranslated, ItemOf(plan, "ko_long").Action);
        Assert.Equal(PipelineRunner.PagesToRead, ItemOf(plan, "mix_long").PagesRead);   // 섞인 작품은 끝까지 읽고도 확인 필요
        Assert.Equal(LanguageAction.Review, ItemOf(plan, "mix_long").Action);
        // 처음 읽는 두 쪽은 붙어 있지 않음 (앞쪽에 몰린 안내 쪽만 보고 정하지 않게)
        var firstTwo = read.Where(p => p.Contains("ja_long")).Select(p => int.Parse(Path.GetFileNameWithoutExtension(p)[1..])).ToList();
        Assert.True(Math.Abs(firstTwo[0] - firstTwo[1]) >= 10);
    }

    [Fact]
    public async Task RunLanguage_SecondRun_TakesUnchangedBooksFromTheCache()
    {
        using var t = new TempDir();
        var book = MakeFakeBook(t.At("root", "A", "미번역", "ja"), 1, 5);
        LanguagePlan first;
        using (var one = LanguageRunner(t)) first = await one.RunLanguageAsync(new ListProgress(), CancellationToken.None);
        int calls = 0;
        using var two = LanguageRunner(t, _ => { Interlocked.Increment(ref calls); return new LetterCounts(30, 0, 0, 0); });

        var second = await two.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.Equal(0, calls);
        Assert.Equal(first.Items[0].Letters, second.Items[0].Letters);
        // 쪽이 바뀌면 다시 읽음
        File.WriteAllBytes(Path.Combine(book, "p2.jpg"), new byte[77]);
        using var three = LanguageRunner(t, _ => { Interlocked.Increment(ref calls); return new LetterCounts(30, 0, 0, 0); });
        var third = await three.RunLanguageAsync(new ListProgress(), CancellationToken.None);
        Assert.Equal(5, calls);
        Assert.Equal(BookLanguage.Korean, third.Items[0].Verdict.Language);
    }

    [Fact]
    public async Task RunLanguage_SavesWhatItReadEveryFewBooks_NotOnlyAtTheEnd()
    {
        // 읽기가 오래 걸림 → 앱이 강제로 꺼져도 읽은 만큼은 남게 몇 편마다 캐시를 씀
        using var t = new TempDir();
        for (int i = 0; i < 12; i++) MakeFakeBook(t.At("root", "A", "번역", $"ko_{i:00}"), i * 10 + 1, 3);
        var cacheFile = t.At("cache", "languages.json");
        var books = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int onDisk = -1;
        using var runner = LanguageRunner(t, page =>
        {
            // 11번째 작품을 읽기 시작할 때 파일에 적힌 작품 수를 잼
            if (books.Add(Path.GetDirectoryName(page)!) && books.Count == 11)
                onDisk = File.Exists(cacheFile) ? System.Text.Json.JsonDocument.Parse(File.ReadAllText(cacheFile)).RootElement.EnumerateObject().Count() : 0;
            return ByFolderName(page);
        });

        await runner.RunLanguageAsync(new ListProgress(), CancellationToken.None);

        Assert.True(onDisk >= PipelineRunner.LanguageSaveEvery, $"11번째 작품을 읽기 시작할 때 캐시 파일에 {onDisk}편");
    }

    [Fact]
    public async Task RunLanguage_NoCollectionFolder_IsRefused()
    {
        using var t = new TempDir();
        using var runner = Runner(t, new AppSettings { ArtistRoots = "" });
        runner.ReadPageOverride = ByFolderName;

        await Assert.ThrowsAsync<PipelineRefusedException>(() => runner.RunLanguageAsync(new ListProgress(), CancellationToken.None));
    }

    [Fact]
    public async Task RunLanguage_Cancelled_Stops()
    {
        using var t = new TempDir();
        for (int i = 0; i < 6; i++) MakeFakeBook(t.At("root", "A", "미번역", $"ja{i}"), i * 10, 5);
        using var cts = new CancellationTokenSource();
        using var runner = LanguageRunner(t, path => { cts.Cancel(); return ByFolderName(path); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunLanguageAsync(new ListProgress(), cts.Token));
    }
}
