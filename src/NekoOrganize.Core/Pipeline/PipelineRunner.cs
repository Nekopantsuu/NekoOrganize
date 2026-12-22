using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

/// <summary>중복 찾기·정리 파이프라인
///
///   라이브러리 폴더 → [훑기: 작품(그림 폴더)을 찾고 분류를 매김]
///                  → [지문: 쪽마다 그림 지문을 뽑음 (캐시가 있으면 건너뜀)]
///                  → [맞대기: 같은 그림을 가진 작품 쌍을 찾음]
///                  → [고르기: 우선순위로 남길 것·치울 것을 정한 계획]
///   ── 여기까지가 찾기(RunAsync). 아무것도 옮기지 않음 ──
///   (사용자가 계획을 보고 고름) → [정리(ApplyAsync): 치울 작품을 보관 폴더로 옮기고 기록]
///
///   작가 폴더 방식(시험 중): 모음 폴더 → [작가 폴더 찾기] → 작가마다 [훑기: 판 폴더·완료·NekoManga 결과에 역할을 매김]
///                  → [지문] → [맞대기·고르기: 작가 폴더 안에서만, 완료로·중복으로·학습으로·기다림] (RunArtistAsync)
///   (사용자가 고름) → [정리(ApplyArtistAsync): 묶음마다 한 덩어리로 완료·중복·학습에 옮기고 기록]
///
/// 앞 단계의 결과물이 뒤 단계의 재료임. 전부 프로세스 안에서 돌고 모델·서버가 없음.</summary>
/// <remarks>화면 스레드에서 바로 부르지 말 것 (훑기가 첫 await 전에 돎 → Task.Run으로)</remarks>
public partial class PipelineRunner(AppSettings settings) : IDisposable
{
    /// <summary>시험용: 쪽 그림을 읽는 대신 이 함수가 지문을 줌 (그림 파일 없이 러너를 몰 때)</summary>
    internal Func<string, PageHash?>? HashPageOverride { get; set; }
    /// <summary>시험용: 지문 캐시를 설정 폴더 옆 대신 이 폴더에 둠 (사용자 폴더를 안 건드리게)</summary>
    internal string? CacheDirOverride { get; set; }
    /// <summary>시험용: 보관 폴더 이름에 쓰는 지금 시각</summary>
    internal Func<DateTime>? NowOverride { get; set; }
    /// <summary>시험용: 작품을 옮기는 일을 이 함수가 대신함 (옮긴 뒤의 확인을 시험할 때)</summary>
    internal Func<Book, Book, string, DateTime, IEnumerable<string>, MoveRecord>? MoveOverride { get; set; }

    /// <summary>진단용: 맞대 본 작품 쌍마다 (X, Y, X를 Y에 맞댄 결과)를 알림 (--run이 로그에 적음). 여러 스레드에서 불림</summary>
    public Action<Book, Book, PairMatch>? PairCompared { get; set; }

    private readonly List<ScanProblem> _problems = [];

    /// <summary>마지막 찾기에서 만난 문제 (없는 폴더·못 읽은 폴더). 작업은 계속 갔음</summary>
    public IReadOnlyList<ScanProblem> Problems => _problems;

    /// <summary>한 번의 찾기가 같이 쓰는 상태 (Prepare가 채움)</summary>
    private sealed class RunContext
    {
        /// <summary>훑을 폴더들 (지문 캐시를 가지치기할 범위)</summary>
        public required IReadOnlyList<LibraryFolder> Folders;
        /// <summary>이름 낱말 규칙</summary>
        public required NameTags Tags;
        /// <summary>쪽 지문 캐시</summary>
        public required FingerprintCache Cache;
        /// <summary>진행 보고</summary>
        public required IProgress<JobProgress> Progress;
        /// <summary>사용자 취소</summary>
        public CancellationToken Ct;
        /// <summary>지금까지 알린 진행률 (여러 스레드가 알려도 줄지 않게)</summary>
        public double Percent;
        /// <summary>진행 보고를 한 줄로 세우는 자물쇠</summary>
        public readonly object ReportLock = new();
        /// <summary>마지막으로 알린 때 (작품마다 알리면 화면이 밀려서 띄엄띄엄 알림)</summary>
        public readonly System.Diagnostics.Stopwatch SinceReport = System.Diagnostics.Stopwatch.StartNew();
    }

    /// <summary>설정의 라이브러리 폴더에서 중복을 찾음</summary>
    public Task<DedupePlan> RunAsync(IProgress<JobProgress> progress, CancellationToken ct) =>
        RunAsync(LibraryFolder.Parse(settings.LibraryFolders), progress, ct);

    /// <summary>라이브러리 폴더에서 중복을 찾아 계획을 만듦 (아무것도 옮기지 않음)</summary>
    /// <param name="folders">라이브러리 폴더와 분류</param>
    /// <param name="progress">진행 보고</param>
    /// <returns>남길 것·치울 것의 계획</returns>
    /// <remarks>시작할 수 없으면(폴더가 없음) PipelineRefusedException. 사용자 취소는 OperationCanceledException (뽑아 둔 지문은 캐시에 남음)</remarks>
    public async Task<DedupePlan> RunAsync(IReadOnlyList<LibraryFolder> folders, IProgress<JobProgress> progress, CancellationToken ct)
    {
        var cx = Prepare(folders, progress, ct);
        Report(cx, JobPhase.Scan, Loc.T("작품을 훑는 중이다냥…"), 0);
        var books = BookScanner.Scan(cx.Folders, cx.Tags, _problems,
            found => Report(cx, JobPhase.Scan, Loc.F($"작품을 훑는 중이다냥… {found}편"), 0, often: true), ct);
        var prints = await FingerprintAsync(cx, books);
        return Match(cx, prints) with { Basis = DedupePlan.BasisOf(cx.Folders, settings) };
    }

    /// <summary>찾기를 시작할 수 있는지 확인하고 공유 상태를 만듦</summary>
    /// <remarks>준비 실패(폴더가 없음·그림을 읽는 부품이 안 뜸)는 PipelineRefusedException 하나로 올림. 여기서는 아무것도 만들지 않음</remarks>
    private RunContext Prepare(IReadOnlyList<LibraryFolder> folders, IProgress<JobProgress> progress, CancellationToken ct)
    {
        _problems.Clear();
        if (folders.Count == 0)
            throw new PipelineRefusedException(Loc.T("라이브러리 폴더가 없다냥 — 분류 카드에 만화 폴더를 넣어 줘냥"));
        if (!folders.Any(f => Directory.Exists(f.Path)))
            throw new PipelineRefusedException(Loc.T("라이브러리 폴더를 하나도 찾지 못했다냥 — 드라이브가 연결돼 있는지 봐 줘냥"));
        RefuseIfNoImageReader();
        return ContextFor(folders, progress, ct);
    }

    /// <summary>그림을 읽는 부품이 안 뜨면 시작하지 않음 (모든 쪽이 "못 읽은 쪽"이 됨 → 시작하기 전에 까닭을 알림)</summary>
    private void RefuseIfNoImageReader()
    {
        if (HashPageOverride == null && ImgIo.LoadProblem() is { } why)
            throw new PipelineRefusedException(Loc.F($"그림을 읽는 부품을 불러오지 못했다냥 — {why}\nWindows N 에디션이면 '미디어 기능 팩'을 깔아야 한다냥"));
    }

    /// <summary>한 실행의 공유 상태를 만듦</summary>
    /// <param name="folders">훑을 폴더들 (지문 캐시를 가지치기할 범위)</param>
    private RunContext ContextFor(IReadOnlyList<LibraryFolder> folders, IProgress<JobProgress> progress, CancellationToken ct) => new()
    {
        Folders = folders,
        Tags = NameTags.From(settings),
        Cache = FingerprintCache.Load(Path.Combine(CacheDirOverride ?? AppSettings.CacheDir, "pages.bin")),
        Progress = progress,
        Ct = ct,
    };

    /// <summary>진행을 알림 (진행률은 줄지 않게 맞춤)</summary>
    /// <param name="often">자주 불리는 보고인지 (true면 마지막 보고에서 0.1초가 안 지났을 때 건너뜀)</param>
    private static void Report(RunContext cx, JobPhase phase, string stage, double percent, bool often = false)
    {
        lock (cx.ReportLock)
        {
            cx.Percent = Math.Max(cx.Percent, percent);
            if (often && cx.SinceReport.ElapsedMilliseconds < 100) return;
            cx.SinceReport.Restart();
            cx.Progress.Report(new JobProgress(phase, stage, cx.Percent));
        }
    }

    /// <summary>쥐고 있는 것(글 읽는 모델의 세션)을 놓음</summary>
    public void Dispose()
    {
        _onnx?.Dispose();   // 글 읽는 모델의 세션
        GC.SuppressFinalize(this);
    }

    /// <summary>계획을 만든 뒤 설정이 바뀌었으면 정리를 거절함</summary>
    /// <param name="current">계획이 지금 설정과 같은 바탕에서 나왔는지</param>
    private static void RefuseIfStale(bool current)
    {
        if (!current)
            throw new PipelineRefusedException(Loc.T("찾은 뒤에 라이브러리 폴더나 설정이 바뀌었다냥 — 지금 목록으로는 정리하지 않는다냥. 다시 찾아 줘냥"));
    }
}
