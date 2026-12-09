// 정리: 체크한 '치움' 작품을 보관 폴더로 옮김 + 보관 폴더 열기
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;

namespace NekoOrganize.App;

public partial class MainWindow
{
    /// <summary>마지막 정리가 쓴 보관 폴더들 ([보관 폴더] 단추가 먼저 엶)</summary>
    private List<string> _lastRunDirs = [];

    /// <summary>[중복 정리] 단추의 글과 켜짐을 지금 고른 줄에 맞춤</summary>
    private void RefreshApplyButton()
    {
        // 그 속성에 글을 넣는 곳은 여기뿐 (언어가 바뀌면 UiText가 다시 지음)
        UiText.Bind(BtnApply, ContentControl.ContentProperty, () =>
        {
            var todo = _rows.Where(r => r.WillRemove).ToList();
            return todo.Count > 0
                ? Loc.F($"🧹 중복 정리 ({todo.Count}편 · {Describe.Bytes(todo.Sum(r => r.Item.Book.Bytes))})")
                : Loc.T("🧹 중복 정리");
        });
        BtnApply.IsEnabled = _cts == null && PlanIsCurrent && _rows.Any(r => r.WillRemove);
        PlanList.Opacity = PlanIsStale ? 0.5 : 1;   // 옛 목록은 흐리게
    }

    /// <summary>지금 목록이 지금의 라이브러리 폴더·설정으로 찾은 것인지</summary>
    private bool PlanIsCurrent => _plan != null && _plan.IsCurrentFor(App.Settings);
    /// <summary>목록은 있는데 그 뒤에 라이브러리 폴더나 판정 설정이 바뀌었는지 (옛 분류로 정한 목록 → 정리할 수 없음)</summary>
    private bool PlanIsStale => _plan != null && !PlanIsCurrent;
    private static string StaleText() => Loc.T("라이브러리 폴더나 설정이 바뀌었다냥 — 지금 목록은 바꾸기 전의 것이라 정리할 수 없다냥. 다시 찾아 줘냥");

    /// <summary>라이브러리 폴더나 판정 설정이 바뀐 뒤: [중복 정리]를 다시 맞추고, 목록이 옛것이 됐으면 알림</summary>
    /// <returns>목록이 옛것이 됐으면 true (상태 줄에 알렸음)</returns>
    private bool AfterInputsChanged()
    {
        RefreshApplyButton();
        if (!PlanIsStale) return false;
        TxtStatus.Text = StaleText();
        return true;
    }

    /// <summary>[중복 정리] 단추: 체크한 '치움' 작품을 묻고 보관 폴더로 옮김</summary>
    private async void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        if (AfterInputsChanged()) return;   // 옛 목록으로는 정리하지 않음 (러너도 거절함)
        var todo = _rows.Where(r => r.WillRemove).ToList();
        if (todo.Count == 0) { TxtStatus.Text = Loc.T("치울 작품이 없다냥"); return; }
        var size = Describe.Bytes(todo.Sum(r => r.Item.Book.Bytes));
        var answer = MessageBox.Show(this,
            Loc.F($"작품 {todo.Count}편 ({size})을 보관 폴더로 옮길까냥?\n\n지우지 않고 라이브러리 폴더 안의 {BookScanner.HoldFolderName} 폴더로 옮긴다냥.\n확인한 뒤 그 폴더를 직접 비우면 된다냥."),
            Loc.T("중복 정리"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) { TxtStatus.Text = Loc.T("그대로 두었다냥"); return; }

        var plan = _plan!;
        var byPath = todo.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        var job = BeginJob();
        var token = _cts!.Token;
        int moved = 0;
        using var runner = new PipelineRunner(App.Settings.ShallowClone());
        var progress = new Progress<JobProgress>(p =>
        {
            // 줄의 결과는 늦게 와도 적음 (끝난 뒤에 도착한 보고도 그 줄의 사실임)
            if (p.Item != null && byPath.TryGetValue(p.Item, out var row))
            {
                row.SetResult(p.Error, p.Warning, p.MovedTo);
                if (p.Error == null) moved++;
            }
            if (!ReferenceEquals(_job, job)) return;
            Bar.Value = p.Percent;
            TxtStatus.Text = Loc.F($"보관 폴더로 옮기는 중이다냥… {moved}/{todo.Count}편");
        });
        try
        {
            var result = await Task.Run(() => runner.ApplyAsync(plan, [.. todo.Select(r => r.Item)], progress, token));
            await FlushProgressAsync();
            _job = null;
            _lastRunDirs = [.. result.RunDirs];
            TxtStatus.Text = result.Failed == 0
                ? Loc.F($"{result.Moved}편을 보관 폴더로 옮겼다냥 ♪ [📂 보관 폴더]에서 확인하고 직접 비우면 된다냥")
                : Loc.F($"{result.Moved}편을 옮기고 {result.Failed}편은 옮기지 못했다냥 — 목록의 까닭을 봐 줘냥");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await FlushProgressAsync();
            _job = null;
            TxtStatus.Text = Loc.F($"멈췄다냥 — {moved}편은 이미 보관 폴더로 옮겼다냥");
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
            App.LogCrash("정리", ex);   // loc:none
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>[보관 폴더] 단추: 치운 작품을 옮겨 둔 폴더를 엶 (여러 개면 고르는 메뉴)</summary>
    private void BtnHold_Click(object sender, RoutedEventArgs e)
    {
        // 방금 정리한 보관 폴더가 있으면 그것, 없으면 라이브러리 폴더마다의 보관 폴더
        var dirs = _lastRunDirs.Where(Directory.Exists).ToList();
        if (dirs.Count == 0)
            dirs = [.. LibraryFolder.Parse(App.Settings.LibraryFolders).Select(f => HoldFolder.RootOf(f.Path)).Where(Directory.Exists)];
        if (dirs.Count == 0) { TxtStatus.Text = Loc.T("아직 보관 폴더가 없다냥 — 정리하면 라이브러리 폴더 안에 생긴다냥"); return; }
        if (dirs.Count == 1) { OpenFolder(dirs[0]); return; }
        var menu = new ContextMenu { PlacementTarget = BtnHold, Placement = PlacementMode.Top };
        foreach (var dir in dirs)
        {
            var item = new MenuItem { Header = dir };
            UiText.SetKeep(item, true);   // 경로는 번역하지 않음
            item.Click += (_, _) => OpenFolder(dir);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
