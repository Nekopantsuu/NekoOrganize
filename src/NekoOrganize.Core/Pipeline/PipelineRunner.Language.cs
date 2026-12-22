using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Runtime;

namespace NekoOrganize.Core.Pipeline;

// 언어로 나누기(시험 중)의 찾기: 작가 폴더의 미번역·번역 작품마다 말풍선의 글을 읽어 갈 자리를 정함 (아무것도 옮기지 않음)
public partial class PipelineRunner
{
    /// <summary>작품마다 글을 읽는 쪽 수 (표지·후기를 피해 고르게 뽑음)</summary>
    public const int PagesToRead = 8;

    /// <summary>읽은 것을 캐시 파일에 쓰는 간격 (작품 수 — 앱이 강제로 꺼져도 그만큼만 잃음)</summary>
    internal const int LanguageSaveEvery = 8;

    /// <summary>시험용: 쪽의 글자 수를 모델 대신 이 함수가 줌 (null을 돌려주면 못 읽은 쪽)</summary>
    internal Func<string, LetterCounts?>? ReadPageOverride { get; set; }

    /// <summary>진단용: 작품 하나를 읽을 때마다 (줄, 걸린 초 — 캐시에서 왔으면 0)를 알림</summary>
    public Action<LanguageItem, double>? LanguageRead { get; set; }

    private OnnxEnv? _onnx;
    private PageTextReader? _textReader;

    /// <summary>설정의 모음 폴더로 언어로 나누기의 찾기를 함</summary>
    public Task<LanguagePlan> RunLanguageAsync(IProgress<JobProgress> progress, CancellationToken ct) =>
        RunLanguageAsync(ArtistLibrary.ParseRoots(settings.ArtistRoots), progress, ct);

    /// <summary>모음 폴더의 작가 폴더마다 미번역·번역 작품의 글을 읽어 계획을 만듦 (아무것도 옮기지 않음)</summary>
    /// <param name="roots">모음 폴더들</param>
    /// <param name="progress">진행 보고</param>
    /// <returns>작품마다 읽은 언어와 갈 자리</returns>
    /// <remarks>시작할 수 없으면(모음 폴더·작가 폴더·모델이 없음) PipelineRefusedException. 사용자 취소는 OperationCanceledException (읽어 둔 것은 캐시에 남음)</remarks>
    public async Task<LanguagePlan> RunLanguageAsync(IReadOnlyList<string> roots, IProgress<JobProgress> progress, CancellationToken ct)
    {
        var languages = LanguageNames.From(settings);
        if (languages.Problem(NameTags.From(settings)) is { } problem) throw new PipelineRefusedException(problem);
        var (cx, artists) = PrepareArtist(roots, progress, ct);
        var read = ReaderOrRefuse();
        var names = ArtistNames.From(settings);
        Report(cx, JobPhase.Scan, Loc.T("작품을 훑는 중이다냥…"), 0);
        var todo = new List<(ArtistFolder Artist, LanguageBook Book)>();
        foreach (var artist in artists)
        {
            ct.ThrowIfCancellationRequested();
            int before = todo.Count;
            foreach (var book in LanguageScanner.Scan(artist, cx.Tags, _problems, found => Report(cx, JobPhase.Scan, Loc.F($"작품을 훑는 중이다냥… {before + found}편"), 0, often: true), ct))
                todo.Add((artist, book));
        }

        var cache = LanguageCache.Load(Path.Combine(CacheDirOverride ?? AppSettings.CacheDir, "languages.json"));   // loc:none
        var items = new List<LanguageItem>();
        try
        {
            await Task.Run(() =>
            {
                for (int n = 0; n < todo.Count; n++)
                {
                    ct.ThrowIfCancellationRequested();
                    var (artist, book) = todo[n];
                    Report(cx, JobPhase.Fingerprint, Loc.F($"말풍선의 글을 읽는 중이다냥… {n + 1}/{todo.Count}편"), 100.0 * n / todo.Count, often: true);
                    items.Add(ReadBook(artist, book, names, languages, read, cache, ct));
                    if ((n + 1) % LanguageSaveEvery == 0) cache.Save();   // 앱이 강제로 꺼져도 읽은 만큼 남김 (끝의 저장은 finally)
                }
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            cache.Save();   // 멈춰도 읽은 만큼은 남김
        }
        var plan = new LanguagePlan(items, LanguagePlan.BasisOf(roots, settings));   // 실제로 훑은 모음 폴더로
        Report(cx, JobPhase.Plan, Loc.F($"다 읽었다냥 — 작품 {items.Count}편, 옮길 작품 {plan.Moves.Count()}편"), 100);
        return plan;
    }

    /// <summary>작품 하나의 글을 읽어 한 줄을 만듦</summary>
    private LanguageItem ReadBook(ArtistFolder artist, LanguageBook book, ArtistNames names, LanguageNames languages, Func<string, LetterCounts?> read, LanguageCache cache, CancellationToken ct)
    {
        // NekoManga 결과가 얽힌 작품은 읽지도 옮기지도 않음
        if (book.Held)
            return new LanguageItem(book.Book, artist.Path, new LetterCounts(), 0, 0, new LanguageVerdict(BookLanguage.Unknown, false), LanguageAction.Held, null);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pages = PagePicker.Spread(book.Book.Pages.Count, PagesToRead);
        var tally = new ReadTally();
        int failed = 0, readCount = 0;
        var known = cache.Get(book.Book, pages);
        bool cached = known != null;
        if (cached) (tally, readCount) = known!.Value;
        else
        {
            foreach (int at in PagePicker.ReadOrder(pages.Count))
            {
                ct.ThrowIfCancellationRequested();
                if (read(book.Book.PagePath(pages[at])) is { } counts) tally = tally.Add(counts);
                else failed++;
                readCount++;
                // 두 쪽 넘게 읽었고 뚜렷하면 남은 쪽은 안 읽음 (쪽 하나에 몇 초)
                if (readCount >= 2 && failed == 0 && LanguageJudge.Clear(tally)) break;
            }
            if (failed == 0) cache.Put(book.Book, pages, tally, readCount);   // 못 읽은 쪽이 있으면 다음에 다시 읽음
        }
        var verdict = LanguageJudge.Judge(tally);
        // 못 읽은 쪽이 있으면 읽힌 쪽이 뚜렷해도 사용자가 봄
        if (failed > 0) verdict = verdict with { Sure = false };
        var rawDir = book.InRaw ? book.Book.Root : FolderOf(artist, BookClass.Raw, names.Raw);
        var translatedDir = book.InRaw ? FolderOf(artist, BookClass.Translated, names.Translated) : book.Book.Root;
        var (action, target) = LanguagePlanner.Decide(book.Book, book.InRaw, verdict, rawDir, translatedDir, languages);
        var item = new LanguageItem(book.Book, artist.Path, tally.Letters, readCount - failed, failed, verdict, action, target);
        LanguageRead?.Invoke(item, cached ? 0 : watch.Elapsed.TotalSeconds);
        return item;
    }

    /// <summary>작가의 그 판 폴더 (있으면 있는 것, 없으면 설정의 첫 이름으로 지은 자리)</summary>
    private static string FolderOf(ArtistFolder artist, BookClass folderClass, IReadOnlyList<string> names) =>
        artist.ClassFolders.FirstOrDefault(f => f.Class == folderClass)?.Path ?? Path.Combine(artist.Path, names[0]);

    /// <summary>쪽의 글을 읽는 함수를 돌려줌 (모델이 없으면 거절)</summary>
    private Func<string, LetterCounts?> ReaderOrRefuse()
    {
        if (ReadPageOverride != null) return ReadPageOverride;
        var dirs = ModelStore.Dirs();
        if (ModelStore.Missing(ModelCatalog.Reading, dirs).Count > 0)
            throw new PipelineRefusedException(Loc.T("글 읽는 모델이 아직 없다냥 — 먼저 모델을 받아 줘냥"));
        _onnx ??= new OnnxEnv(dirs);
        _textReader ??= new PageTextReader(_onnx);
        return _textReader.Read;
    }
}
