// 정리 단계: 계획에서 치우기로 한 작품을 보관 폴더로 옮김 (옮기는 일은 HoldFolder)
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>계획에서 사용자가 고른 치움 줄을 보관 폴더로 옮김</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="removals">그 계획의 치움 줄 가운데 사용자가 고른 것 (남김 줄·그 계획에 없는 줄은 섞여 와도 건너뜀)</param>
    /// <param name="progress">작품 하나가 끝날 때마다 알림</param>
    /// <returns>옮긴 수·못 옮긴 수·쓴 보관 폴더</returns>
    /// <remarks>계획을 만든 뒤 라이브러리 폴더나 판정 설정이 바뀌었으면 PipelineRefusedException — 옛 분류로 정한 "치움"을 옮기면 더 좋은 판이 치워질 수 있음</remarks>
    public Task<ApplyResult> ApplyAsync(DedupePlan plan, IReadOnlyList<PlanItem> removals, IProgress<JobProgress> progress, CancellationToken ct)
    {
        if (!plan.IsCurrentFor(settings))
            throw new PipelineRefusedException(Loc.T("찾은 뒤에 라이브러리 폴더나 설정이 바뀌었다냥 — 지금 목록으로는 정리하지 않는다냥. 다시 찾아 줘냥"));
        var planned = plan.Removals.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return ApplyAsync([.. removals.Where(planned.Contains)], progress, ct);
    }

    /// <summary>치울 작품들을 보관 폴더로 옮김 (계획이 지금 것인지는 위의 문이 봄)</summary>
    /// <param name="removals">계획의 치움 줄 가운데 사용자가 남겨 둔 것 (남김 줄은 섞여 와도 건너뜀)</param>
    /// <param name="progress">작품 하나가 끝날 때마다 알림 (Item = 작품 폴더, Error = 못 옮긴 까닭)</param>
    /// <returns>옮긴 수·못 옮긴 수·쓴 보관 폴더</returns>
    /// <remarks>
    /// 작품 하나의 실패는 그 작품의 Error이고 다음 작품으로 감. 사용자 취소는 작품과 작품 사이에서만 먹음.
    /// 옮기기 직전에 치울 작품과 근거(남길 작품)가 찾았을 때 그대로인지 다시 보고, 옮긴 뒤에도 남길 작품이 그대로인지 봄 (아니면 되돌림)
    /// </remarks>
    internal Task<ApplyResult> ApplyAsync(IReadOnlyList<PlanItem> removals, IProgress<JobProgress> progress, CancellationToken ct)
    {
        var started = NowOverride?.Invoke() ?? DateTime.Now;
        var todo = removals.Where(i => i is { Action: PlanAction.Remove, Keeper: not null }).ToList();
        var runDirs = new List<string>();
        // 다른 라이브러리 폴더가 치울 작품의 폴더 안에 있으면 딸려 가지 않게 함
        var roots = LibraryFolder.Parse(settings.LibraryFolders).Select(f => f.Path).ToList();
        int moved = 0, failed = 0;
        for (int i = 0; i < todo.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = todo[i];
            double percent = 100.0 * (i + 1) / todo.Count;
            try
            {
                if (!HoldFolder.Unchanged(item.Book))
                    throw new InvalidOperationException(Loc.T("찾은 뒤에 작품이 바뀌었다냥 — 다시 찾아 줘냥"));
                if (!HoldFolder.Unchanged(item.Keeper!))
                    throw new InvalidOperationException(Loc.T("남길 작품이 바뀌었거나 없어졌다냥 — 다시 찾아 줘냥"));
                if (FolderIdentity.Same(item.Book.Path, item.Keeper!.Path))
                    throw new InvalidOperationException(Loc.T("남길 작품과 같은 폴더다냥 (경로만 다르다냥) — 옮기지 않는다냥"));
                var runDir = HoldFolder.RunDir(item.Book.Root, started);
                var now = NowOverride?.Invoke() ?? DateTime.Now;
                var record = MoveOverride != null ? MoveOverride(item.Book, item.Keeper!, runDir, now, roots) : HoldFolder.Move(item.Book, item.Keeper!, runDir, now, roots);
                // 옮기고 보니 남길 작품이 같이 없어졌으면 되돌림 (미리 알아내지 못한, 경로만 다른 같은 폴더)
                if (!HoldFolder.Unchanged(item.Keeper!))
                    throw new InvalidOperationException(HoldFolder.Undo(record, item.Book)
                        ? Loc.T("옮기고 보니 남길 작품이 같이 없어져서 되돌렸다냥 (경로만 다른 같은 폴더로 보인다냥)")
                        : Loc.F($"옮기고 보니 남길 작품이 같이 없어졌는데 되돌리지 못했다냥 — {record.To} 에서 직접 되돌려 줘냥"));
                moved++;
                if (!runDirs.Contains(runDir, StringComparer.OrdinalIgnoreCase)) runDirs.Add(runDir);
                string? warning = null;
                try { HoldFolder.AppendRecord(runDir, record); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // 옮긴 것은 됐음 → 기록만 못 쓴 것을 알림
                    warning = Loc.F($"옮겼지만 기록을 쓰지 못했다냥 — {ex.Message}");
                }
                progress.Report(new JobProgress(JobPhase.Apply, Loc.T("보관 폴더로 옮겼다냥"), percent, item.Book.Path, Done: true, Warning: warning, MovedTo: record.To));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
            {
                // 이 작품만 실패로 두고 다음으로
                failed++;
                progress.Report(new JobProgress(JobPhase.Apply, Loc.T("옮기지 못했다냥"), percent, item.Book.Path, Done: true, Error: ex.Message));
            }
        }
        return Task.FromResult(new ApplyResult(moved, failed, runDirs));
    }
}
