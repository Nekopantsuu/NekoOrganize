// 완료 표지 아이콘(시험 중)의 찾기: 작가 폴더마다 완료 작품과 앱의 표지가 달린 폴더를 훑어 표지 줄을 정함 (아무것도 안 씀)
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>설정의 모음 폴더에서 표지를 달거나 걷을 작품을 찾음</summary>
    public Task<CoverPlan> RunCoversAsync(IProgress<JobProgress> progress, CancellationToken ct) =>
        RunCoversAsync(ArtistLibrary.ParseRoots(settings.ArtistRoots), progress, ct);

    /// <summary>모음 폴더의 작가 폴더마다 표지 줄을 정함 (아무것도 옮기거나 쓰지 않음)</summary>
    /// <param name="roots">모음 폴더들</param>
    /// <param name="progress">진행 보고</param>
    /// <returns>완료 작품과 앱의 표지가 남은 폴더마다 한 줄 (작가 차례, 그 안에서 경로 순)</returns>
    /// <remarks>시작할 수 없으면(모음 폴더·작가 폴더가 없음) PipelineRefusedException. 사용자 취소는 OperationCanceledException</remarks>
    public Task<CoverPlan> RunCoversAsync(IReadOnlyList<string> roots, IProgress<JobProgress> progress, CancellationToken ct)
    {
        var (cx, artists) = PrepareArtist(roots, progress, ct);
        Report(cx, JobPhase.Scan, Loc.T("작품을 훑는 중이다냥…"), 0);
        var items = new List<CoverItem>();
        var paths = artists.Select(a => a.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int scanned = 0;
        foreach (var artist in artists)
        {
            ct.ThrowIfCancellationRequested();
            items.AddRange(CoverPlanner.Plan(CoverScanner.Scan(artist, walkMarkers: true, _problems, ct, paths)));
            Report(cx, JobPhase.Scan, Loc.F($"작품을 훑는 중이다냥… {items.Count}편"), 100.0 * ++scanned / artists.Count, often: true);
        }
        var plan = new CoverPlan(items, CoverPlan.BasisOf(roots, settings));   // 실제로 훑은 모음 폴더로
        Report(cx, JobPhase.Plan, Describe.Summary(plan), 100);
        return Task.FromResult(plan);
    }
}
