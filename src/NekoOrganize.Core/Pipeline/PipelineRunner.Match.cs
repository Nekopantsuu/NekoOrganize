// 맞대기·고르기 단계: 같은 그림을 가진 작품을 묶고 남길 것·치울 것을 정함 (판단은 DedupePlanner)
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>맞대기 단계가 차지하는 진행률 구간 (찾기 전체의 90~99%)</summary>
    private const double MatchFrom = 90, MatchTo = 99;

    /// <summary>지문으로 계획을 만듦</summary>
    private DedupePlan Match(RunContext cx, IReadOnlyList<BookPrint> prints)
    {
        Report(cx, JobPhase.Match, Loc.T("같은 그림을 가진 작품을 찾는 중이다냥…"), MatchFrom);
        var plan = DedupePlanner.Plan(prints, settings.MinSharedPercent, cx.Ct, (done, total) =>
        {
            Report(cx, JobPhase.Match, Loc.F($"같은 그림을 가진 작품을 찾는 중이다냥… {done}/{total}쌍"), MatchFrom + (MatchTo - MatchFrom) * done / total, often: done < total);
        }, PairCompared);
        Report(cx, JobPhase.Plan, Loc.F($"다 찾았다냥 — 묶음 {plan.Groups.Count}개, 치울 작품 {plan.Removals.Count()}편"), 100);
        return plan;
    }
}
