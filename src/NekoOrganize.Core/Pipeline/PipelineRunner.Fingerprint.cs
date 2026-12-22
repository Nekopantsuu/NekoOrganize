// 지문 단계: 작품마다 쪽 그림을 읽어 지문을 뽑음 (캐시에 있으면 안 읽음)
using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>지문 단계가 차지하는 진행률 구간 (찾기 전체의 5~90%)</summary>
    private const double FingerprintFrom = 5, FingerprintTo = 90;

    /// <summary>한꺼번에 읽는 작품 수</summary>
    private static int Workers => Math.Clamp(Environment.ProcessorCount, 2, 8);

    /// <summary>작품들의 쪽 지문을 뽑음</summary>
    /// <returns>작품과 쪽 지문 (작품 차례 그대로, 못 읽은 쪽은 null)</returns>
    /// <remarks>멈추거나 실패해도 그때까지 뽑은 지문은 캐시에 씀 (다음 실행이 이어서 함)</remarks>
    private async Task<List<BookPrint>> FingerprintAsync(RunContext cx, IReadOnlyList<Book> books)
    {
        var prints = new BookPrint[books.Count];
        int done = 0;
        Report(cx, JobPhase.Fingerprint, Loc.F($"그림 지문을 뽑는 중이다냥… {0}/{books.Count}편"), FingerprintFrom);
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, books.Count),
                new ParallelOptions { MaxDegreeOfParallelism = Workers, CancellationToken = cx.Ct }, (i, token) =>
                {
                    prints[i] = Fingerprint(cx, books[i], token);
                    int now = Interlocked.Increment(ref done);
                    Report(cx, JobPhase.Fingerprint, Loc.F($"그림 지문을 뽑는 중이다냥… {now}/{books.Count}편"),
                        FingerprintFrom + (FingerprintTo - FingerprintFrom) * now / books.Count, often: now < books.Count);
                    return ValueTask.CompletedTask;
                });
            // 훑은 폴더 아래인데 이번에 안 보인 작품의 지문은 지움 (끝까지 돌았을 때만)
            cx.Cache.Prune(PrunableRoots(cx.Folders, _problems), books.Select(b => b.Path).ToHashSet(StringComparer.OrdinalIgnoreCase));
        }
        finally
        {
            try { cx.Cache.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // 캐시를 못 써도 찾기는 계속 감 (다음 실행이 다시 뽑을 뿐) → 문제로 알림
                _problems.Add(new ScanProblem(CacheDirOverride ?? AppSettings.CacheDir, Loc.F($"지문 캐시를 쓰지 못했다냥 — {ex.Message}")));
            }
        }
        return [.. prints];
    }

    /// <summary>지문을 가지치기해도 되는 라이브러리 폴더 (있는 폴더이고, 그 아래에서 문제가 없었던 것)</summary>
    /// <remarks>없는 폴더(뺀 드라이브)나 못 읽은 하위 폴더가 있는 폴더는 "안 보인 작품"이 없어진 것이 아닐 수 있음 → 지문을 두면 다음에 다시 안 읽음</remarks>
    internal static List<string> PrunableRoots(IEnumerable<LibraryFolder> folders, IEnumerable<ScanProblem> problems)
    {
        var troubled = problems.Select(p => Trimmed(p.Path)).ToList();
        return [.. folders.Select(f => Trimmed(f.Path)).Where(root => Directory.Exists(root) && !troubled.Any(p => SameOrUnder(p, root)))];

        static string Trimmed(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        static bool SameOrUnder(string path, string folder) =>
            path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>지문 캐시 파일의 자리 (설정 폴더 옆 cache\pages.bin)</summary>
    private string PrintsPath => Path.Combine(CacheDirOverride ?? AppSettings.CacheDir, "pages.bin");

    /// <summary>정리가 옮겨 적은 지문을 씀</summary>
    /// <remarks>못 쓰면 다음 찾기가 그 쪽들을 다시 뽑을 뿐이라 정리 결과는 그대로 둠</remarks>
    private static void SaveMovedPrints(FingerprintCache prints)
    {
        try { prints.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    /// <summary>작품 하나의 쪽 지문을 뽑고 캐시에 적어 둠</summary>
    private BookPrint Fingerprint(RunContext cx, Book book, CancellationToken token)
    {
        var hashes = new PageHash?[book.Pages.Count];
        var read = new List<(BookPage Page, PageHash Hash)>(book.Pages.Count);
        for (int p = 0; p < book.Pages.Count; p++)
        {
            token.ThrowIfCancellationRequested();
            var page = book.Pages[p];
            if (!ImgIo.IsImageFile(page.Name)) continue;   // 못 읽는 형식은 읽어 보지도 않음 (그 쪽은 null → 작품이 판정에서 빠짐)
            var hash = cx.Cache.Find(book.Path, page) ?? HashPage(book.PagePath(p));
            hashes[p] = hash;
            if (hash != null) read.Add((page, hash));
        }
        cx.Cache.Store(book.Path, read);
        return new BookPrint(book, hashes);
    }

    /// <summary>쪽 그림 파일의 지문을 뽑음 (시험은 대역을 꽂음)</summary>
    private PageHash? HashPage(string path) => HashPageOverride != null ? HashPageOverride(path) : PageHash.Read(path);
}
