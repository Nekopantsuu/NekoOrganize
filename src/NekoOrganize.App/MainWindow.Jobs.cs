// 긴 작업의 공통 뼈대: 찾기(결과를 창에 채움)와 정리(줄마다 결과를 적음)를 같은 차례로 돌림 — 시작 · 진행 · 멈춤 · 거절 · 오류 · 끝
using NekoOrganize.Core;
using NekoOrganize.Core.Pipeline;

namespace NekoOrganize.App;

public partial class MainWindow
{
    /// <summary>찾기 작업 하나를 돌림 (아무것도 옮기지 않는 작업)</summary>
    /// <param name="settings">작업에 쓸 설정 사본 (도는 중에 바꾼 설정은 다음 작업부터)</param>
    /// <param name="find">러너·진행·취소를 받아 찾기를 돌림</param>
    /// <param name="show">찾은 결과와 러너(훑다가 만난 문제)를 받아 창에 채움</param>
    /// <param name="stoppedText">멈췄을 때 상태 줄의 글</param>
    /// <param name="logName">오류 기록(crash.log)에 적을 작업 이름</param>
    private async Task RunFindAsync<T>(AppSettings settings, Func<PipelineRunner, IProgress<JobProgress>, CancellationToken, Task<T>> find,
        Action<T, PipelineRunner> show, string stoppedText, string logName)
    {
        var job = BeginJob();
        var token = _cts!.Token;
        TxtStatus.Text = Loc.T("찾는 중이다냥… (ฅ'ω'ฅ)");
        using var runner = new PipelineRunner(settings);
        var progress = new Progress<JobProgress>(p =>
        {
            if (!ReferenceEquals(_job, job)) return;   // 끝난 작업의 늦은 보고는 버림 (요약을 덮지 않게)
            Bar.Value = p.Percent;
            TxtStatus.Text = p.Stage;
        });
        try
        {
            var result = await Task.Run(() => find(runner, progress, token));
            _job = null;
            show(result, runner);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _job = null;
            TxtStatus.Text = stoppedText;
        }
        catch (PipelineRefusedException ex)
        {
            // 시작할 수 없음 (폴더·모델이 없음 등): 까닭을 그대로 보임
            _job = null;
            TxtStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _job = null;
            App.LogCrash(logName, ex);
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>정리 작업 하나를 돌림: 줄마다 결과를 그 줄에 적고, 끝나면 요약을 상태 줄에</summary>
    /// <param name="todo">정리할 줄 (사용자가 체크하고 확인 창에서 [예]를 누른 것)</param>
    /// <param name="pathOf">진행 보고의 Item(작품·자리 경로)과 맞출 그 줄의 경로</param>
    /// <param name="apply">러너·진행·취소를 받아 정리를 돌림</param>
    /// <param name="progressText">(정리한 수, 전체)로 진행 글을 지음</param>
    /// <param name="finish">결과를 받아 상태 줄의 글을 지음 (뒤처리가 있으면 여기서)</param>
    /// <param name="stoppedText">(이미 정리한 수)로 멈췄을 때의 글을 지음</param>
    /// <param name="logName">오류 기록(crash.log)에 적을 작업 이름</param>
    private async Task RunApplyAsync<TRow>(List<TRow> todo, Func<TRow, string> pathOf,
        Func<PipelineRunner, IProgress<JobProgress>, CancellationToken, Task<ApplyResult>> apply,
        Func<int, int, string> progressText, Func<ApplyResult, Task<string>> finish, Func<int, string> stoppedText, string logName) where TRow : ResultRow
    {
        var byPath = todo.ToDictionary(pathOf, StringComparer.OrdinalIgnoreCase);
        var job = BeginJob();
        var token = _cts!.Token;
        int done = 0;
        var counted = new HashSet<TRow>();
        using var runner = new PipelineRunner(App.Settings.ShallowClone());
        var progress = new Progress<JobProgress>(p =>
        {
            // 줄의 결과는 늦게 와도 적음 (끝난 뒤에 도착한 보고도 그 줄의 사실임). 기록을 못 쓴 줄은 경고가 한 번 더 옴 → 수는 줄마다 한 번만
            if (p.Item != null && byPath.TryGetValue(p.Item, out var row))
            {
                row.SetResult(p.Error, p.Warning, p.MovedTo);
                if (p.Error == null && counted.Add(row)) done++;
            }
            if (!ReferenceEquals(_job, job)) return;
            Bar.Value = p.Percent;
            TxtStatus.Text = progressText(done, todo.Count);
        });
        try
        {
            var result = await Task.Run(() => apply(runner, progress, token));
            await FlushProgressAsync();
            _job = null;
            TxtStatus.Text = await finish(result);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await FlushProgressAsync();
            _job = null;
            TxtStatus.Text = stoppedText(done);
        }
        catch (PipelineRefusedException ex)
        {
            // 러너가 거절함 (찾은 뒤 설정이 바뀐 옛 목록): 까닭을 그대로 보임
            _job = null;
            TxtStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            await FlushProgressAsync();
            _job = null;
            App.LogCrash(logName, ex);
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }
}
