// 정리: 체크한 '치움' 작품을 보관 폴더로 (작가 폴더 방식이면 완료·중복·학습으로) 옮김 + 보관 폴더 열기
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
        RefreshLanguageUi();
        RefreshSeriesUi();
    }

    /// <summary>지금 목록이 지금의 라이브러리 폴더·설정으로 찾은 것인지</summary>
    /// <remarks>작가 폴더 방식의 목록은 그 방식이 켜져 있을 때만 지금 것 (방식을 바꾸면 옛 목록)</remarks>
    private bool PlanIsCurrent =>
        (_plan != null && !App.Settings.UseArtistMode && _plan.IsCurrentFor(App.Settings))
        || (_artistPlan != null && App.Settings.UseArtistMode && _artistPlan.IsCurrentFor(App.Settings));
    /// <summary>목록은 있는데 그 뒤에 라이브러리 폴더나 판정 설정이 바뀌었는지 (옛 분류로 정한 목록 → 정리할 수 없음)</summary>
    private bool PlanIsStale => (_plan != null || _artistPlan != null) && !PlanIsCurrent;
    private static string StaleText() => Loc.T("라이브러리 폴더나 설정이 바뀌었다냥 — 지금 목록은 바꾸기 전의 것이라 정리할 수 없다냥. 다시 찾아 줘냥");

    /// <summary>라이브러리 폴더나 판정 설정이 바뀐 뒤: [중복 정리]를 다시 맞추고, 목록이 옛것이 됐으면 알림</summary>
    /// <returns>목록이 옛것이 됐으면 true (상태 줄에 알렸음)</returns>
    private bool AfterInputsChanged()
    {
        RefreshApplyButton();
        // 언어 목록만 옛것이 돼도 알림 (그 목록의 단추는 꺼져 있음)
        if (!PlanIsStale && !(_languagePlan != null && !LanguagePlanIsCurrent)) return false;
        TxtStatus.Text = StaleText();
        return PlanIsStale;
    }

    /// <summary>[중복 정리] 단추: 체크한 '치움' 작품을 묻고 보관 폴더로 옮김</summary>
    private async void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        if (AfterInputsChanged()) return;   // 옛 목록으로는 정리하지 않음 (러너도 거절함)
        var todo = _rows.Where(r => r.WillRemove).ToList();
        if (todo.Count == 0) { TxtStatus.Text = _artistPlan != null ? Loc.T("옮길 작품이 없다냥") : Loc.T("치울 작품이 없다냥"); return; }
        if (_artistPlan != null) { await ApplyArtistRowsAsync(_artistPlan, todo); return; }
        var size = Describe.Bytes(todo.Sum(r => r.Item.Book.Bytes));
        // 설정에서 "바로 지우기"를 켰으면 보관 폴더를 거친 뒤 이번에 옮긴 것을 영구 삭제함 (되살릴 수 없어 기본 단추는 [아니요])
        bool deleteNow = App.Settings.DeleteRemovedBooks;
        var answer = deleteNow
            ? MessageBox.Show(this,
                Loc.F($"작품 {todo.Count}편 ({size})을 영구 삭제할까냥?\n\n설정에서 '보관하지 않고 바로 지운다'를 켜 두었다냥.\n휴지통으로 가지 않아 되살릴 수 없다냥."),
                Loc.T("중복 정리"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(this,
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
            if (deleteNow && result.Moved > 0)
            {
                // 옮기기까지 끝난 것(남길 작품이 그대로인지 본 것)만 지움
                TxtStatus.Text = Loc.T("치운 작품을 지우는 중이다냥…");
                var (_, undeleted) = await Task.Run(() => HoldFolder.DeleteRuns(result.RunDirs, CancellationToken.None));
                if (undeleted.Count == 0) _lastRunDirs = [];
                TxtStatus.Text = undeleted.Count > 0
                    ? Loc.F($"{result.Moved}편을 치웠지만 일부는 지우지 못해 보관 폴더에 남았다냥 — {undeleted[0]}")
                    : result.Failed == 0
                        ? Loc.F($"{result.Moved}편을 영구 삭제했다냥")
                        : Loc.F($"{result.Moved}편을 영구 삭제하고 {result.Failed}편은 옮기지 못했다냥 — 목록의 까닭을 봐 줘냥");
            }
            else TxtStatus.Text = result.Failed == 0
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


    /// <summary>작가 폴더 방식: 체크한 줄을 묻고 완료·중복·학습으로 옮김</summary>
    /// <param name="plan">작가 폴더 방식의 계획</param>
    /// <param name="todo">체크한 옮기는 줄</param>
    private async Task ApplyArtistRowsAsync(ArtistPlan plan, List<PlanRow> todo)
    {
        int Count(ArtistAction action) => todo.Count(r => r.Artist!.Action == action);
        int waiting = plan.Waiting;
        // 폴더 이름은 디스크의 이름 그대로 (번역하지 않는 값)
        var answer = MessageBox.Show(this,
            Loc.F($"{ArtistNames.DoneFolder} 폴더로 {Count(ArtistAction.ToDone)}편, {ArtistNames.DuplicateFolder} 폴더로 {Count(ArtistAction.ToDuplicate)}편, {ArtistNames.TrainingFolder} 폴더로 {Count(ArtistAction.ToTraining)}편을 옮긴다냥. 기다리는 {waiting}편은 그대로 둔다냥.\n지우지는 않는다냥 — 할까냥?"),
            Loc.T("중복 정리"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) { TxtStatus.Text = Loc.T("그대로 두었다냥"); return; }

        var byPath = todo.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        var job = BeginJob();
        var token = _cts!.Token;
        int moved = 0;
        var counted = new HashSet<PlanRow>();
        using var runner = new PipelineRunner(App.Settings.ShallowClone());
        var progress = new Progress<JobProgress>(p =>
        {
            // 줄의 결과는 늦게 와도 적음 (끝난 뒤에 도착한 보고도 그 줄의 사실임). 기록을 못 쓴 줄은 경고가 한 번 더 옴 → 옮긴 수는 줄마다 한 번만
            if (p.Item != null && byPath.TryGetValue(p.Item, out var row))
            {
                row.SetResult(p.Error, p.Warning, p.MovedTo);
                if (p.Error == null && counted.Add(row)) moved++;
            }
            if (!ReferenceEquals(_job, job)) return;
            Bar.Value = p.Percent;
            TxtStatus.Text = Loc.F($"옮기는 중이다냥… {moved}/{todo.Count}편");
        });
        try
        {
            var result = await Task.Run(() => runner.ApplyArtistAsync(plan, [.. todo.Select(r => r.Artist!)], progress, token));
            await FlushProgressAsync();
            _job = null;
            _lastRunDirs = [.. result.RunDirs];
            TxtStatus.Text = result.Failed == 0
                ? Loc.F($"{result.Moved}편을 옮겼다냥 ♪ [📂 보관 폴더]에서 작가 폴더의 {ArtistNames.DoneFolder}·{ArtistNames.DuplicateFolder}·{ArtistNames.TrainingFolder} 폴더를 열 수 있다냥")
                : Loc.F($"{result.Moved}편을 옮기고 {result.Failed}편은 옮기지 못했다냥 — 목록의 까닭을 봐 줘냥");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await FlushProgressAsync();
            _job = null;
            TxtStatus.Text = Loc.F($"멈췄다냥 — {moved}편은 이미 옮겼다냥");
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
    private async void BtnHold_Click(object sender, RoutedEventArgs e)
    {
        if (_holdLooking) return;   // 폴더를 찾는 중
        // 방금 정리한 보관 폴더가 있으면 그것, 없으면 라이브러리 폴더마다의 보관 폴더
        var dirs = _lastRunDirs.Where(Directory.Exists).ToList();
        var s = App.Settings.ShallowClone();
        if (dirs.Count == 0)
        {
            // 모음 폴더 아래를 나열하는 일은 UI 스레드 밖에서 (NAS·OneDrive에서 창이 멈칫하지 않게)
            _holdLooking = true;
            try { dirs = await Task.Run(() => HoldDirsOf(s)); }
            finally { _holdLooking = false; }
        }
        if (dirs.Count == 0)
        {
            TxtStatus.Text = s.UseArtistMode
                ? Loc.F($"아직 {ArtistNames.DoneFolder}·{ArtistNames.DuplicateFolder}·{ArtistNames.TrainingFolder} 폴더가 없다냥 — 정리하면 작가 폴더 안에 생긴다냥")
                : Loc.T("아직 보관 폴더가 없다냥 — 정리하면 라이브러리 폴더 안에 생긴다냥");
            return;
        }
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

    /// <summary>[보관 폴더 비우기] 단추: 라이브러리 폴더들의 보관 폴더에 든 양을 알리고 물은 뒤 영구 삭제함 (기존 방식에서만)</summary>
    private async void BtnEmptyHold_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null || App.Settings.UseArtistMode) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        var folders = LibraryFolder.Parse(App.Settings.LibraryFolders).Select(f => f.Path).ToList();
        var job = BeginJob();
        var token = _cts!.Token;
        try
        {
            TxtStatus.Text = Loc.T("보관 폴더를 살펴보는 중이다냥…");
            var usage = await Task.Run(() => HoldFolder.Usage(folders));
            if (usage.Folders == 0) { TxtStatus.Text = Loc.T("비울 보관 폴더가 없다냥"); return; }
            var places = string.Join("\n", folders.Select(HoldFolder.RootOf).Where(Directory.Exists));
            // 되살릴 수 없는 일이라 기본 단추는 [아니요]
            var answer = MessageBox.Show(this,
                Loc.F($"보관 폴더 {usage.Folders}곳의 파일 {usage.Files}개({Describe.Bytes(usage.Bytes)})를 영구 삭제할까냥?\n\n{places}\n\n휴지통으로 가지 않아 되살릴 수 없다냥. 라이브러리의 작품은 건드리지 않는다냥."),
                Loc.T("보관 폴더 비우기"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) { TxtStatus.Text = Loc.T("그대로 두었다냥"); return; }
            TxtStatus.Text = Loc.T("보관 폴더를 비우는 중이다냥…");
            var (deleted, failed) = await Task.Run(() => HoldFolder.Empty(folders, token));
            _lastRunDirs = [];
            TxtStatus.Text = failed.Count == 0
                ? Loc.F($"보관 폴더를 비웠다냥 — 파일 {deleted}개 ({Describe.Bytes(usage.Bytes)})")
                : Loc.F($"파일 {deleted}개를 지우고 {failed.Count}개는 지우지 못했다냥 — {failed[0]}");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            TxtStatus.Text = Loc.T("멈췄다냥 — 그때까지 지운 것은 되살릴 수 없다냥");
        }
        catch (Exception ex)
        {
            App.LogCrash("보관 폴더 비우기", ex);   // loc:none
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>[보관 폴더] 단추가 [보관 폴더] 찾기를 도는 중인지 (두 번 눌러도 한 번만)</summary>
    private bool _holdLooking;

    /// <summary>설정의 라이브러리·모음 폴더에서 열 수 있는 보관 폴더를 찾음</summary>
    /// <returns>있는 보관 폴더들 (작가 폴더 방식이면 작가마다의 완료·중복·학습)</returns>
    private static List<string> HoldDirsOf(AppSettings s) => s.UseArtistMode
        ? [.. ArtistLibrary.Find(ArtistLibrary.ParseRoots(s.ArtistRoots), ArtistNames.From(s), new List<ScanProblem>())
              .SelectMany(a => a.SpecialPaths).Where(Directory.Exists)]
        : [.. LibraryFolder.Parse(s.LibraryFolders).Select(f => HoldFolder.RootOf(f.Path)).Where(Directory.Exists)];
}
