// 완료 표지 아이콘(시험 중): 표지를 달거나 걷을 작품을 찾아 표지 탭에 보이고(지금 표지·입히면 될 표지 미리보기), 고른 줄에 표지를 입히거나 걷음
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using NekoOrganize.Core;
using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;

namespace NekoOrganize.App;

public partial class MainWindow
{
    /// <summary>표지 목록의 줄들 (찾을 때마다 통째로 갈아 끼움)</summary>
    private List<CoverRow> _coverRows = [];
    /// <summary>표지 찾기가 만난 문제 (건너뛴 작품 탭에 덧붙인 줄 — 다시 찾으면 갈아 끼움)</summary>
    private readonly List<SkipRow> _coverProblems = [];
    /// <summary>표지 찾기의 마지막 계획 (없으면 아직 안 찾음)</summary>
    private CoverPlan? _coverPlan;
    /// <summary>표지 미리보기의 판 (다른 줄을 고르면 앞의 그림 읽기를 버림)</summary>
    private int _coverPreviewVersion;
    /// <summary>코드가 체크를 한꺼번에 바꾸는 중 (바뀔 때마다 단추를 다시 세지 않게)</summary>
    private bool _coverChecksChanging;

    /// <summary>표지 목록의 열을 맞추고 단추를 설정에 맞춤</summary>
    private void InitCovers()
    {
        FillColumn(CoversList, ColCoverTitle, 160);
        RefreshCoversUi();
    }

    /// <summary>지금 표지 목록이 지금의 모음 폴더·설정으로 찾은 것인지</summary>
    private bool CoverPlanIsCurrent => _coverPlan != null && App.Settings.CoverIconsOn && _coverPlan.IsCurrentFor(App.Settings);

    /// <summary>[표지 찾기]·[표지 입히기]·[표지 걷기] 단추와 표지 탭을 설정·목록·작업 상태에 맞춤</summary>
    private void RefreshCoversUi()
    {
        if (_coverChecksChanging) return;
        BtnCovers.Visibility = App.Settings.CoverIconsOn ? Visibility.Visible : Visibility.Collapsed;
        BtnCovers.IsEnabled = _cts == null;
        var shown = _coverPlan != null ? Visibility.Visible : Visibility.Collapsed;
        TabCovers.Visibility = shown;
        BtnApplyCovers.Visibility = shown;
        BtnRemoveCovers.Visibility = shown;
        // 그 속성에 글을 넣는 곳은 여기뿐 (언어가 바뀌면 UiText가 다시 지음)
        int apply = _coverRows.Count(r => r.WillApply), remove = _coverRows.Count(r => r.WillRemove);
        UiText.Bind(BtnApplyCovers, ContentControl.ContentProperty, () => apply > 0 ? Loc.F($"🖼 표지 입히기 ({apply})") : Loc.T("🖼 표지 입히기"));
        UiText.Bind(BtnRemoveCovers, ContentControl.ContentProperty, () => remove > 0 ? Loc.F($"🖼 표지 걷기 ({remove})") : Loc.T("🖼 표지 걷기"));
        UiText.Bind(TabCovers, HeaderedContentControl.HeaderProperty, () => Loc.F($"표지 ({_coverRows.Count})"));
        bool ready = _cts == null && CoverPlanIsCurrent;
        BtnApplyCovers.IsEnabled = ready && apply > 0;
        BtnRemoveCovers.IsEnabled = ready && remove > 0;
        CoversList.Opacity = _coverPlan != null && !CoverPlanIsCurrent ? 0.5 : 1;   // 옛 목록은 흐리게

        // "모두 고르기": 다 골랐으면 체크, 하나도 안 골랐으면 풂, 섞였으면 가운데 상태
        int open = _coverRows.Count(r => r.Open), on = _coverRows.Count(r => r.Open && r.Checked);
        _coverChecksChanging = true;
        ChkCoversAll.IsChecked = on == 0 ? false : on == open ? true : null;
        _coverChecksChanging = false;
        ChkCoversAll.IsEnabled = _cts == null && open > 0;
    }

    /// <summary>"모두 고르기"를 누름: 안 고른 줄이 있으면 고를 수 있는 줄을 다 고르고, 다 골라져 있으면 다 풂</summary>
    /// <remarks>누른 뒤의 상자 상태가 아니라 줄을 보고 정함 (가운데 상태에서 누르면 상자는 풀린 상태로 옴)</remarks>
    private void ChkCoversAll_Changed(object sender, RoutedEventArgs e)
    {
        if (_coverChecksChanging) return;   // 코드가 상자를 줄에 맞추는 중
        var rows = _coverRows.Where(r => r.CanToggle).ToList();
        bool on = rows.Any(r => !r.Checked);
        _coverChecksChanging = true;
        try { foreach (var row in rows) row.Checked = on; }
        finally { _coverChecksChanging = false; }
        RefreshCoversUi();
    }

    /// <summary>[표지 찾기] 단추: 모음 폴더의 작가 폴더마다 표지를 달거나 걷을 작품을 찾음 (아무것도 안 씀)</summary>
    private async void BtnCovers_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        var s = App.Settings.ShallowClone();
        if (ArtistLibrary.ParseRoots(s.ArtistRoots).Count == 0)
        {
            TxtStatus.Text = Loc.T("먼저 모음 폴더 카드에 작가 폴더들이 든 폴더를 넣어 줘냥 (・ω・`)");
            return;
        }
        await RunFindAsync(s, (runner, progress, token) => runner.RunCoversAsync(progress, token), (plan, runner) => ShowCoverPlan(plan, runner.Problems),
            Loc.T("멈췄다냥 — 찾기만 하던 중이라 바뀐 것은 없다냥"), "표지 찾기");   // loc:none
    }

    /// <summary>표지 찾기의 결과를 표지 탭에 채우고 요약을 보임</summary>
    /// <param name="problems">훑다가 만난 문제 (건너뛴 작품 탭에 덧붙임)</param>
    private void ShowCoverPlan(CoverPlan plan, IReadOnlyList<ScanProblem> problems)
    {
        _coverPlan = plan;
        // 표지가 없거나 낡은 줄만 체크 (전에 걷은 작품·걷기만 할 수 있는 줄은 사용자가 고를 때만)
        _coverRows = [.. plan.Items.Select(i => new CoverRow { Item = i, Checked = i.CanApply && !i.NeedsReview, CheckedChanged = RefreshCoversUi })];
        var view = new ListCollectionView(_coverRows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CoverRow.ArtistName)));
        CoversList.ItemsSource = view;
        foreach (var old in _coverProblems) _skipped.Remove(old);
        _coverProblems.Clear();
        foreach (var problem in problems) _coverProblems.Add(new SkipRow { Path = problem.Path, Why = () => Describe.Problem(problem) });
        foreach (var row in _coverProblems) _skipped.Add(row);
        HintPane.Visibility = Visibility.Collapsed;
        Tabs.Visibility = Visibility.Visible;
        RefreshTabHeaders();
        RefreshCoversUi();
        Tabs.SelectedItem = TabCovers;
        CoversList.SelectedItem = _coverRows.FirstOrDefault();
        if (CoversList.SelectedItem == null) ShowCoverPreview(null);
        TxtStatus.Text = Describe.Summary(plan);
        _summaryShown = null;
    }

    /// <summary>[표지 입히기] 단추: 고른 줄 가운데 입힐 수 있는 작품을 묻고 표지를 입힘</summary>
    private async void BtnApplyCovers_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStartCovers()) return;
        var todo = _coverRows.Where(r => r.WillApply).ToList();
        if (todo.Count == 0) { TxtStatus.Text = Loc.T("표지를 입힐 작품이 없다냥"); return; }
        if (!AskCovers(Loc.F($"작품 {todo.Count}편에 표지 아이콘을 입힐까냥?\n\n작품 폴더마다 숨김 파일 둘(.cover.ico · desktop.ini)을 쓰고, 폴더에 시스템 속성을 붙인다냥.\n쪽 그림과 이 앱이 만들지 않은 아이콘은 건드리지 않는다냥.\n아이콘을 단 폴더를 숨기면 이 앱과 탐색기에서 사라지니, 숨기기 전에 표지를 걷어 줘냥."), Loc.T("표지 입히기"))) return;

        var plan = _coverPlan!;
        foreach (var row in todo) row.Removing = false;
        await RunApplyAsync(todo, r => r.Path,
            (runner, progress, token) => runner.ApplyCoversAsync(plan, [.. todo.Select(r => r.Item)], progress, token),
            (done, total) => Loc.F($"표지를 입히는 중이다냥… {done}/{total}편"),
            result => Task.FromResult(result.Failed == 0
                ? Loc.F($"작품 {result.Moved}편에 표지를 입혔다냥 ♪")
                : Loc.F($"작품 {result.Moved}편에 표지를 입히고 {result.Failed}편은 입히지 못했다냥 — 목록의 까닭을 봐 줘냥")),
            done => Loc.F($"멈췄다냥 — 작품 {done}편은 이미 표지를 입혔다냥"), "표지 입히기");   // loc:none
        ShowCoverPreview(CoversList.SelectedItem as CoverRow);   // 입힌 줄의 "지금"을 새 표지로
    }

    /// <summary>[표지 걷기] 단추: 고른 줄 가운데 앱의 표지가 달린 작품을 묻고 표지를 걷음</summary>
    private async void BtnRemoveCovers_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStartCovers()) return;
        var todo = _coverRows.Where(r => r.WillRemove).ToList();
        if (todo.Count == 0) { TxtStatus.Text = Loc.T("걷을 표지가 없다냥"); return; }
        // 걷은 파일의 자리는 디스크의 이름이라 번역하지 않고 자리로 넣음
        var place = System.IO.Path.Combine(PipelineRunner.LanguageRecordFolder, CoverRecords.AsideFolder);
        if (!AskCovers(Loc.F($"표지 아이콘 {todo.Count}개를 걷을까냥?\n\n이 앱이 만든 파일은 지우지 않고 작가 폴더 안의 {place} 폴더로 옮긴다냥.\n폴더의 시스템 속성은 이 앱이 붙인 것만 뗀다냥."), Loc.T("표지 걷기"))) return;

        var plan = _coverPlan!;
        foreach (var row in todo) row.Removing = true;
        await RunApplyAsync(todo, r => r.Path,
            (runner, progress, token) => runner.RemoveCoversAsync(plan, [.. todo.Select(r => r.Item)], progress, token),
            (done, total) => Loc.F($"표지를 걷는 중이다냥… {done}/{total}개"),
            result =>
            {
                if (result.RunDirs.Count > 0) _lastRunDirs = [.. result.RunDirs];   // [보관 폴더]가 걷은 자리를 엶
                return Task.FromResult(result.Failed == 0
                    ? Loc.F($"표지 {result.Moved}개를 걷었다냥 ♪")
                    : Loc.F($"표지 {result.Moved}개를 걷고 {result.Failed}개는 걷지 못했다냥 — 목록의 까닭을 봐 줘냥"));
            },
            done => Loc.F($"멈췄다냥 — 표지 {done}개는 이미 걷었다냥"), "표지 걷기");   // loc:none
        ShowCoverPreview(CoversList.SelectedItem as CoverRow);
    }

    /// <summary>표지를 입히거나 걷기를 시작해도 되는지 (안 되면 까닭을 상태 줄에)</summary>
    private bool CanStartCovers()
    {
        if (_cts != null || _coverPlan == null) return false;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return false; }
        RefreshCoversUi();
        if (CoverPlanIsCurrent) return true;
        TxtStatus.Text = StaleText();   // 옛 목록으로는 하지 않음 (러너도 거절함)
        return false;
    }

    /// <summary>표지를 입히거나 걷기 전에 물음 (기본 단추는 [아니요])</summary>
    /// <returns>[예]를 눌렀으면 true</returns>
    private bool AskCovers(string question, string title)
    {
        if (MessageBox.Show(this, question, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) return true;
        TxtStatus.Text = Loc.T("그대로 두었다냥");
        return false;
    }

    /// <summary>표지 목록에서 줄을 고르면 미리보기를 바꿈</summary>
    private void CoversList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowCoverPreview(CoversList.SelectedItem as CoverRow);

    /// <summary>표지 목록의 줄을 두 번 누르면 그 작품 폴더를 엶</summary>
    private void CoversList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CoversList.SelectedItem is CoverRow row) OpenFolder(row.Path);
    }

    /// <summary>고른 줄의 지금 표지와 입히면 될 표지를 보임 (그림은 뒤에서 채움 — 다른 줄을 고르면 그만둠)</summary>
    private async void ShowCoverPreview(CoverRow? row)
    {
        int version = ++_coverPreviewVersion;
        ImgCoverNow.Source = null;
        ImgCoverAfter.Source = null;
        if (row == null) return;
        // 방금 입혔으면 새로 쓴 아이콘, 방금 걷었으면 없음, 아니면 찾았을 때의 우리 아이콘
        var icon = !row.Moved ? row.Item.IconPath : row.Removing ? null : System.IO.Path.Combine(row.Path, CoverIcon.FileName);
        try
        {
            if (icon != null)
            {
                var now = await Thumbs.LoadIcoAsync(icon, CoverPreviewSide);
                if (version != _coverPreviewVersion) return;
                ImgCoverNow.Source = now;
            }
            // 입힐 수 있거나 이미 입힌 작품만 (이번에 정리한 줄은 볼 것이 없음)
            if (row.Moved || !(row.Item.CanApply || row.Item.State == CoverState.Current)) return;
            var after = await Thumbs.LoadCoverAsync(row.Item.CandidatePaths, CoverPreviewSide);
            if (version != _coverPreviewVersion) return;
            ImgCoverAfter.Source = after;
        }
        catch (Exception ex)
        {
            // 미리보기 그림을 못 만들어도 목록은 그대로 씀
            App.LogCrash("표지 미리보기", ex);   // loc:none
        }
    }

    /// <summary>표지 미리보기 그림의 변</summary>
    private const int CoverPreviewSide = 256;
}
