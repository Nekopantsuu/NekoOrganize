// 언어로 나누기(시험 중): 말풍선의 글을 읽어 작품이 갈 자리를 찾고(언어 탭의 목록), 체크한 줄을 묻고 옮김 + 처음 쓸 때 모델 받기
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using NekoOrganize.Core.Runtime;

namespace NekoOrganize.App;

public partial class MainWindow
{
    private readonly ObservableCollection<LangRow> _langRows = [];
    /// <summary>언어로 나누기의 마지막 계획 (없으면 아직 안 찾음 — 중복 찾기의 계획과 따로 듦)</summary>
    private LanguagePlan? _languagePlan;
    /// <summary>지난 언어 찾기가 건너뛴 작품 탭에 더한 줄 (다시 찾으면 먼저 뺌)</summary>
    private readonly List<SkipRow> _languageProblems = [];
    /// <summary>상태 줄의 요약이 언어 찾기의 것인지 (화면 언어가 바뀔 때 그 요약으로 다시 지음)</summary>
    private bool _summaryIsLanguage;

    /// <summary>언어 목록을 창에 걸고(작가로 묶음) 단추를 설정에 맞춤</summary>
    private void InitLanguage()
    {
        LangList.ItemsSource = _langRows;
        CollectionViewSource.GetDefaultView(_langRows).GroupDescriptions.Add(new PropertyGroupDescription(nameof(LangRow.ArtistName)));
        RefreshLanguageUi();
    }

    /// <summary>지금 언어 목록이 지금의 모음 폴더·설정으로 찾은 것인지</summary>
    private bool LanguagePlanIsCurrent => _languagePlan != null && App.Settings.LanguageSortOn && _languagePlan.IsCurrentFor(App.Settings);

    /// <summary>[언어로 나누기]·[언어 정리] 단추와 언어 탭을 설정·목록·작업 상태에 맞춤</summary>
    private void RefreshLanguageUi()
    {
        BtnLanguage.Visibility = App.Settings.LanguageSortOn ? Visibility.Visible : Visibility.Collapsed;
        BtnLanguage.IsEnabled = _cts == null;
        var shown = _languagePlan != null ? Visibility.Visible : Visibility.Collapsed;
        TabLanguage.Visibility = shown;
        BtnApplyLanguage.Visibility = shown;
        // 그 속성에 글을 넣는 곳은 여기뿐 (언어가 바뀌면 UiText가 다시 지음)
        UiText.Bind(BtnApplyLanguage, ContentControl.ContentProperty, () =>
        {
            int todo = _langRows.Count(r => r.WillMove);
            return todo > 0 ? Loc.F($"🌐 언어 정리 ({todo}편)") : Loc.T("🌐 언어 정리");
        });
        UiText.Bind(TabLanguage, HeaderedContentControl.HeaderProperty, () => Loc.F($"언어 ({_langRows.Count})"));
        BtnApplyLanguage.IsEnabled = _cts == null && LanguagePlanIsCurrent && _langRows.Any(r => r.WillMove);
        LangList.Opacity = _languagePlan != null && !LanguagePlanIsCurrent ? 0.5 : 1;   // 옛 목록은 흐리게
    }

    /// <summary>[언어로 나누기] 단추: 모음 폴더의 미번역·번역 작품마다 말풍선의 글을 읽음 (아무것도 옮기지 않음)</summary>
    private async void BtnLanguage_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        var s = App.Settings.ShallowClone();
        if (ArtistLibrary.ParseRoots(s.ArtistRoots).Count == 0)
        {
            TxtStatus.Text = Loc.T("먼저 모음 폴더 카드에 작가 폴더들이 든 폴더를 넣어 줘냥 (・ω・`)");
            return;
        }
        if (!await EnsureReadingModelsAsync()) return;
        var job = BeginJob();
        var token = _cts!.Token;
        TxtStatus.Text = Loc.T("찾는 중이다냥… (ฅ'ω'ฅ)");
        using var runner = new PipelineRunner(s);
        var progress = new Progress<JobProgress>(p =>
        {
            if (!ReferenceEquals(_job, job)) return;   // 끝난 작업의 늦은 보고는 버림 (요약을 덮지 않게)
            Bar.Value = p.Percent;
            TxtStatus.Text = p.Stage;
        });
        try
        {
            var plan = await Task.Run(() => runner.RunLanguageAsync(progress, token));
            _job = null;
            ShowLanguagePlan(plan, runner.Problems);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _job = null;
            TxtStatus.Text = Loc.T("멈췄다냥 — 읽어 둔 작품은 남아 있어 다음엔 더 빨리 끝난다냥");
        }
        catch (PipelineRefusedException ex)
        {
            _job = null;
            TxtStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _job = null;
            App.LogCrash("언어 찾기", ex);   // loc:none
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>글 읽는 모델이 없으면 크기를 알리고 물어본 뒤 받음</summary>
    /// <returns>모델이 다 있으면 true (안 받겠다고 했거나 받다 실패·멈췄으면 false — 상태 줄에 알림)</returns>
    private async Task<bool> EnsureReadingModelsAsync()
    {
        var missing = ModelStore.Missing(ModelCatalog.Reading, ModelStore.Dirs());
        if (missing.Count == 0) return true;
        long mb = missing.Sum(m => m.Bytes) / 1_000_000;
        var answer = MessageBox.Show(this,
            Loc.F($"말풍선의 글을 읽으려면 모델 파일 {missing.Count}개({mb}MB)를 받아야 한다냥.\n\n지금 받을까냥?"),
            Loc.T("언어로 나누기"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) { TxtStatus.Text = Loc.T("그대로 두었다냥"); return false; }

        var job = BeginJob();
        var token = _cts!.Token;
        long total = missing.Sum(m => m.Bytes), before = 0;
        string? name = null;
        var progress = new Progress<ModelProgress>(p =>
        {
            if (!ReferenceEquals(_job, job)) return;
            // 파일이 바뀌면 앞 파일의 크기를 다 받은 것으로 더함
            if (name != null && name != p.Name) before += missing.First(m => m.Name == name).Bytes;
            name = p.Name;
            long done = Math.Min(total, before + p.Done);
            Bar.Value = 100.0 * done / Math.Max(1, total);
            TxtStatus.Text = Loc.F($"글 읽는 모델을 받는 중이다냥… {done / 1_000_000}/{total / 1_000_000}MB");
        });
        try
        {
            await Task.Run(() => new ModelInstaller().InstallAsync(missing, AppSettings.ModelsDir, progress, token));
            _job = null;
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _job = null;
            TxtStatus.Text = Loc.T("모델 받기를 멈췄다냥");
            return false;
        }
        catch (Exception ex)
        {
            _job = null;
            TxtStatus.Text = Loc.F($"모델을 받지 못했다냥 — {ex.Message}");
            return false;
        }
        finally { EndJob(); }
    }

    /// <summary>언어로 나누기의 결과를 언어 탭에 채우고 요약을 보임</summary>
    /// <param name="plan">계획</param>
    /// <param name="problems">훑다가 만난 문제 (건너뛴 작품 탭에 덧붙임)</param>
    private void ShowLanguagePlan(LanguagePlan plan, IReadOnlyList<ScanProblem> problems)
    {
        _languagePlan = plan;
        _langRows.Clear();
        // 옮기는 줄만 체크 (확인 필요·그대로 줄은 체크 상자가 없음)
        foreach (var item in plan.Items) _langRows.Add(new LangRow { Item = item, Checked = item.Moves, CheckedChanged = RefreshLanguageUi });
        foreach (var old in _languageProblems) _skipped.Remove(old);
        _languageProblems.Clear();
        foreach (var problem in problems) _languageProblems.Add(new SkipRow { Path = problem.Path, Why = () => problem.Message });
        foreach (var row in _languageProblems) _skipped.Add(row);

        HintPane.Visibility = Visibility.Collapsed;
        Tabs.Visibility = Visibility.Visible;
        RefreshTabHeaders();
        RefreshLanguageUi();
        Tabs.SelectedItem = TabLanguage;
        LangList.SelectedItem = _langRows.FirstOrDefault(r => r.IsMove) ?? _langRows.FirstOrDefault();
        TxtStatus.Text = _summaryShown = Describe.Summary(plan);
        _summaryIsLanguage = true;
    }

    /// <summary>[언어 정리] 단추: 체크한 줄의 작품을 묻고 읽은 언어의 폴더로 옮김</summary>
    private async void BtnApplyLanguage_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null || _languagePlan == null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        RefreshLanguageUi();
        if (!LanguagePlanIsCurrent) { TxtStatus.Text = StaleText(); return; }   // 옛 목록으로는 정리하지 않음 (러너도 거절함)
        var todo = _langRows.Where(r => r.WillMove).ToList();
        if (todo.Count == 0) { TxtStatus.Text = Loc.T("옮길 작품이 없다냥"); return; }
        int translated = todo.Count(r => r.Item.Action == LanguageAction.ToTranslated);
        var answer = MessageBox.Show(this,
            Loc.F($"번역 폴더로 {translated}편, 미번역 폴더 아래 언어 폴더로 {todo.Count - translated}편을 옮긴다냥.\n지우지도 덮지도 않는다냥 — 할까냥?"),
            Loc.T("언어 정리"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) { TxtStatus.Text = Loc.T("그대로 두었다냥"); return; }

        var plan = _languagePlan;
        var byPath = todo.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        var job = BeginJob();
        var token = _cts!.Token;
        int moved = 0;
        var counted = new HashSet<LangRow>();
        using var runner = new PipelineRunner(App.Settings.ShallowClone());
        var progress = new Progress<JobProgress>(p =>
        {
            // 줄의 결과는 늦게 와도 적음. 기록을 못 쓴 줄은 경고가 한 번 더 옴 → 옮긴 수는 줄마다 한 번만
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
            var result = await Task.Run(() => runner.ApplyLanguageAsync(plan, [.. todo.Select(r => r.Item)], progress, token));
            await FlushProgressAsync();
            _job = null;
            TxtStatus.Text = result.Failed == 0
                ? Loc.F($"{result.Moved}편을 읽은 언어의 폴더로 옮겼다냥 ♪")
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
            _job = null;
            TxtStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            await FlushProgressAsync();
            _job = null;
            App.LogCrash("언어 정리", ex);   // loc:none
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>언어 목록의 줄을 두 번 누르면 그 작품의 폴더를 엶 (옮긴 줄은 옮긴 자리)</summary>
    private void LangList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LangList.SelectedItem is LangRow row) OpenFolder(row.MovedTo ?? row.Path);
    }
}
