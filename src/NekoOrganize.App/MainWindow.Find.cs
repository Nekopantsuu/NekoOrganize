// 찾기: 러너로 계획을 받아 결과 목록(중복 묶음)과 건너뛴 작품 목록을 채움
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;

namespace NekoOrganize.App;

public partial class MainWindow
{
    private readonly ObservableCollection<PlanRow> _rows = [];
    private readonly ObservableCollection<SkipRow> _skipped = [];
    /// <summary>마지막 찾기의 계획 (없으면 아직 안 찾음)</summary>
    private DedupePlan? _plan;
    /// <summary>작가 폴더 방식으로 찾은 마지막 계획 (_plan과 둘 중 하나만 있음)</summary>
    private ArtistPlan? _artistPlan;
    /// <summary>상태 줄에 마지막으로 넣은 찾기 요약 (언어가 바뀔 때 상태 줄이 아직 이 글이면 새 언어로 바꿈)</summary>
    private string? _summaryShown;

    /// <summary>결과 목록들을 창에 걸고 처음 상태 글을 넣음</summary>
    private void InitResults()
    {
        PlanList.ItemsSource = _rows;
        SkipList.ItemsSource = _skipped;
        PreviewPairs.ItemsSource = _pairs;
        TxtStatus.Text = _idleStatus = IdleStatus();
        RefreshTabHeaders();
        RefreshApplyButton();
        ShowPreview(null);
    }

    /// <summary>[중복 찾기] 단추: 라이브러리 폴더를 훑어 같은 그림을 가진 작품을 찾음 (아무것도 옮기지 않음)</summary>
    private async void BtnFind_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        // 작업은 지금 설정의 사본으로 돎 (도는 중에 바꾼 설정은 다음 작업부터)
        var s = App.Settings.ShallowClone();
        bool artistMode = s.UseArtistMode;
        if (artistMode && ArtistLibrary.ParseRoots(s.ArtistRoots).Count == 0)
        {
            TxtStatus.Text = Loc.T("먼저 모음 폴더 카드에 작가 폴더들이 든 폴더를 넣어 줘냥 (・ω・`)");
            return;
        }
        if (!artistMode && LibraryFolder.Parse(s.LibraryFolders).Count == 0)
        {
            TxtStatus.Text = Loc.T("먼저 분류 카드에 만화 폴더를 넣어 줘냥 (・ω・`)");
            return;
        }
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
            if (artistMode)
            {
                var artistPlan = await Task.Run(() => runner.RunArtistAsync(progress, token));
                _job = null;
                ShowArtistPlan(artistPlan, runner.Problems);
            }
            else
            {
                var plan = await Task.Run(() => runner.RunAsync(progress, token));
                _job = null;
                ShowPlan(plan, runner.Problems);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _job = null;
            TxtStatus.Text = Loc.T("멈췄다냥 — 뽑아 둔 그림 지문은 남아 있어 다음엔 더 빨리 끝난다냥");
        }
        catch (PipelineRefusedException ex)
        {
            // 시작할 수 없음 (폴더가 없음 등): 까닭을 그대로 보임
            _job = null;
            TxtStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _job = null;
            App.LogCrash("찾기", ex);   // loc:none
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>찾기의 결과를 목록에 채우고 요약을 보임</summary>
    /// <param name="plan">계획</param>
    /// <param name="problems">훑다가 만난 문제 (없는 폴더·못 읽은 폴더)</param>
    private void ShowPlan(DedupePlan plan, IReadOnlyList<ScanProblem> problems)
    {
        _plan = plan;
        _artistPlan = null;
        _lastRunDirs = [];
        _rows.Clear();
        _skipped.Clear();
        _languageProblems.Clear();
        GroupByArtist(false);
        for (int g = 0; g < plan.Groups.Count; g++)
        {
            var items = plan.Groups[g].Items;
            for (int i = 0; i < items.Count; i++)
                // 이 작품에만 있는 쪽이 여럿인 치움 줄은 체크를 풀어 둠 (사용자가 미리보기로 보고 고름)
                _rows.Add(new PlanRow { Item = items[i], Group = g + 1, FirstInGroup = i == 0, Checked = items[i].Action == PlanAction.Remove && !items[i].NeedsReview, CheckedChanged = RefreshApplyButton });
        }
        foreach (var problem in problems) _skipped.Add(new SkipRow { Path = problem.Path, Why = () => problem.Message });
        foreach (var skipped in plan.Skipped) _skipped.Add(new SkipRow { Path = skipped.Book.Path, Why = () => Describe.Skip(skipped.Reason) });

        HintPane.Visibility = Visibility.Collapsed;
        Tabs.Visibility = Visibility.Visible;
        // 묶음이 없고 건너뛴 것만 있으면 그 탭을 먼저 보임
        Tabs.SelectedItem = _rows.Count == 0 && _skipped.Count > 0 ? TabSkipped : TabGroups;
        RefreshTabHeaders();
        RefreshApplyButton();
        PlanList.SelectedItem = _rows.FirstOrDefault(r => r.IsRemove) ?? _rows.FirstOrDefault();
        if (PlanList.SelectedItem == null) ShowPreview(null);
        TxtStatus.Text = _summaryShown = Describe.Summary(plan);
        _summaryIsLanguage = false;
    }


    /// <summary>작가 폴더 방식의 찾기 결과를 목록에 채우고 요약을 보임</summary>
    /// <param name="plan">계획</param>
    /// <param name="problems">훑다가 만난 문제 (없는 폴더·모르는 폴더·못 읽은 결과)</param>
    private void ShowArtistPlan(ArtistPlan plan, IReadOnlyList<ScanProblem> problems)
    {
        _plan = null;
        _artistPlan = plan;
        _lastRunDirs = [];
        _rows.Clear();
        _skipped.Clear();
        _languageProblems.Clear();
        // 목록은 작가 → 묶음 → 줄 (작가 이름표와 작가마다의 묶음 번호는 계획이 정함)
        var listing = plan.Listing();
        for (int g = 0; g < plan.Groups.Count; g++)
        {
            var items = plan.Groups[g].Items;
            for (int i = 0; i < items.Count; i++)
                // 옮기는 줄만 체크, "확인 필요" 줄은 체크를 풀어 둠 (사용자가 미리보기로 보고 고름)
                _rows.Add(new PlanRow { Item = items[i].AsPlanItem(), Artist = items[i], Group = listing[g].Number, ArtistName = listing[g].Artist, FirstInGroup = i == 0,
                    Checked = items[i].Moves && !items[i].NeedsReview, CheckedChanged = RefreshApplyButton });
        }
        GroupByArtist(true);
        foreach (var problem in problems) _skipped.Add(new SkipRow { Path = problem.Path, Why = () => problem.Message });
        foreach (var skipped in plan.Skipped) _skipped.Add(new SkipRow { Path = skipped.Book.Path, Why = () => Describe.Skip(skipped.Reason) });

        HintPane.Visibility = Visibility.Collapsed;
        Tabs.Visibility = Visibility.Visible;
        Tabs.SelectedItem = _rows.Count == 0 && _skipped.Count > 0 ? TabSkipped : TabGroups;
        RefreshTabHeaders();
        RefreshApplyButton();
        PlanList.SelectedItem = _rows.FirstOrDefault(r => r.IsRemove) ?? _rows.FirstOrDefault();
        if (PlanList.SelectedItem == null) ShowPreview(null);
        TxtStatus.Text = _summaryShown = Describe.Summary(plan);
        _summaryIsLanguage = false;
    }

    /// <summary>결과 목록을 작가로 묶거나 풂 (작가 폴더 방식에서만 묶음)</summary>
    private void GroupByArtist(bool on)
    {
        var view = CollectionViewSource.GetDefaultView(_rows);
        view.GroupDescriptions.Clear();
        if (on) view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PlanRow.ArtistName)));
    }

    /// <summary>탭 이름에 줄 수를 붙임 (작가 폴더 방식은 혼자인 작품도 묶음이라 "작품 묶음")</summary>
    private void RefreshTabHeaders()
    {
        TabGroups.Header = _artistPlan != null
            ? Loc.F($"작품 묶음 ({_artistPlan.Groups.Count})")
            : Loc.F($"중복 묶음 ({_plan?.Groups.Count ?? 0})");
        TabSkipped.Header = Loc.F($"건너뛴 작품 ({_skipped.Count})");
    }

    /// <summary>결과 목록의 줄을 두 번 누르면 그 작품의 폴더를 엶</summary>
    private void PlanList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // 옮긴 줄은 보관 폴더의 옮긴 자리를 엶
        if (PlanList.SelectedItem is PlanRow row) OpenFolder(row.MovedTo ?? row.Path);
    }

    /// <summary>건너뛴 작품의 줄을 두 번 누르면 그 폴더를 엶</summary>
    private void SkipList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SkipList.SelectedItem is SkipRow row) OpenFolder(row.Path);
    }

    /// <summary>결과 목록에서 줄을 고르면 미리보기를 바꿈</summary>
    private void PlanList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowPreview(PlanList.SelectedItem as PlanRow);
}
