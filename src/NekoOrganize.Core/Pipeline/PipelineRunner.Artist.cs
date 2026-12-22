// 작가 폴더 방식의 찾기: 모음 폴더의 작가 폴더마다 훑고 지문을 뽑아 완료·중복·학습·기다림의 계획을 만듦 (아무것도 옮기지 않음)
// + 작가 폴더를 준비하고(PrepareArtist) 정리 직전에 다시 훑는(ArtistRescanner) 도우미 — 언어로 나누기·시리즈 합치기도 같이 씀
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>시험용: NekoManga 결과의 원본 쪽 지문을 파일 대신 이 함수가 줌</summary>
    internal Func<string, string>? SourceHashOverride { get; set; }

    /// <summary>설정의 모음 폴더로 작가 폴더 방식의 찾기를 함</summary>
    public Task<ArtistPlan> RunArtistAsync(IProgress<JobProgress> progress, CancellationToken ct) =>
        RunArtistAsync(ArtistLibrary.ParseRoots(settings.ArtistRoots), progress, ct);

    /// <summary>모음 폴더의 작가 폴더마다 찾아 계획을 만듦 (아무것도 옮기지 않음)</summary>
    /// <param name="roots">모음 폴더들</param>
    /// <param name="progress">진행 보고</param>
    /// <returns>완료로·중복으로·학습으로·기다림의 계획</returns>
    /// <remarks>시작할 수 없으면(모음 폴더·작가 폴더가 없음) PipelineRefusedException. 사용자 취소는 OperationCanceledException (뽑아 둔 지문은 캐시에 남음)</remarks>
    public async Task<ArtistPlan> RunArtistAsync(IReadOnlyList<string> roots, IProgress<JobProgress> progress, CancellationToken ct)
    {
        var (cx, artists) = PrepareArtist(roots, progress, ct);
        Report(cx, JobPhase.Scan, Loc.T("작품을 훑는 중이다냥…"), 0);
        var shelf = new List<ShelfItem>();
        foreach (var artist in artists)
        {
            ct.ThrowIfCancellationRequested();
            int before = shelf.Count;
            shelf.AddRange(ArtistScanner.Scan(artist, cx.Tags, _problems, SourceHashOverride,
                found => Report(cx, JobPhase.Scan, Loc.F($"작품을 훑는 중이다냥… {before + found}편"), 0, often: true), ct, settings.UseLanguageSort ? LanguageNames.From(settings) : null));
        }
        var prints = await FingerprintAsync(cx, [.. shelf.Select(s => s.Book)]);
        Report(cx, JobPhase.Match, Loc.T("같은 그림을 가진 작품을 찾는 중이다냥…"), MatchFrom);
        var plan = ArtistPlanner.Plan([.. shelf.Select((s, i) => (s, prints[i]))], settings.MinSharedPercent, settings.CollectTrainingPairs, ct, (done, total) =>
        {
            Report(cx, JobPhase.Match, Loc.F($"같은 그림을 가진 작품을 찾는 중이다냥… {done}/{total}쌍"), MatchFrom + (MatchTo - MatchFrom) * done / total, often: done < total);
        }, PairCompared);
        Report(cx, JobPhase.Plan, Loc.F($"다 찾았다냥 — 묶음 {plan.Groups.Count}개, 옮길 작품 {plan.Moves.Count()}편"), 100);
        return plan with { Basis = ArtistPlan.BasisOf(roots, settings) };   // 실제로 훑은 모음 폴더로 (설정과 다르면 그 설정으로는 정리 못 함)
    }

    /// <summary>작가 폴더 방식의 찾기를 시작할 수 있는지 확인하고 공유 상태를 만듦</summary>
    /// <returns>공유 상태(지문 캐시를 가지치기할 범위 = 모든 판 폴더와 완료 폴더)와 작가 폴더들</returns>
    /// <remarks>모음 폴더가 없음·하나도 못 찾음·그림 부품이 안 뜸·작가 폴더가 없음은 PipelineRefusedException</remarks>
    private (RunContext Context, IReadOnlyList<ArtistFolder> Artists) PrepareArtist(IReadOnlyList<string> roots, IProgress<JobProgress> progress, CancellationToken ct)
    {
        _problems.Clear();
        if (roots.Count == 0)
            throw new PipelineRefusedException(Loc.T("모음 폴더가 없다냥 — 모음 폴더 카드에 만화 폴더를 넣어 줘냥"));
        if (!roots.Any(Directory.Exists))
            throw new PipelineRefusedException(Loc.T("모음 폴더를 하나도 찾지 못했다냥 — 드라이브가 연결돼 있는지 봐 줘냥"));
        RefuseIfNoImageReader();
        var artists = ArtistLibrary.Find(roots, ArtistNames.From(settings), _problems, guess: true);   // 문제 줄을 보이는 찾기만 짐작함
        if (artists.Count == 0)
            throw new PipelineRefusedException(Loc.T("작가 폴더를 찾지 못했다냥 — 모음 폴더 바로 아래에 미번역·번역·무검열 폴더가 든 작가 폴더가 있어야 한다냥"));
        var folders = artists.SelectMany(a => a.ClassFolders.Append(new LibraryFolder(BookClass.UncensoredTranslated, a.DonePath))).ToList();
        return (ContextFor(folders, progress, ct), artists);
    }

    /// <summary>정리 직전에 작가 폴더를 다시 훑는 함수를 만듦 (언어로 나누기·시리즈 합치기의 정리가 씀)</summary>
    /// <param name="everyClass">무검열 판 폴더의 작품도 넣을지</param>
    /// <returns>작가 폴더 경로 → 지금의 작품들 (경로가 열쇠). 그 작가 폴더를 못 찾으면 null — 그 작가의 줄은 전부 실패로</returns>
    private Func<string, CancellationToken, Dictionary<string, LanguageBook>?> ArtistRescanner(bool everyClass)
    {
        var problems = new List<ScanProblem>();
        var tags = NameTags.From(settings);
        var artists = CurrentArtists(problems);
        return (artistPath, ct) => artists.TryGetValue(artistPath, out var artist)
            ? LanguageScanner.Scan(artist, tags, problems, null, ct, everyClass).ToDictionary(b => b.Book.Path, StringComparer.OrdinalIgnoreCase)
            : null;
    }

    /// <summary>지금 설정의 모음 폴더에 있는 작가 폴더들 (정리 직전에 다시 볼 때 씀)</summary>
    /// <param name="problems">못 읽은 폴더를 여기에 더함</param>
    /// <returns>작가 폴더 경로가 열쇠</returns>
    private Dictionary<string, ArtistFolder> CurrentArtists(ICollection<ScanProblem> problems) =>
        ArtistLibrary.Find(ArtistLibrary.ParseRoots(settings.ArtistRoots), ArtistNames.From(settings), problems)
            .GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
}
