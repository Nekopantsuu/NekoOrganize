using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;
using Velopack;

namespace NekoOrganize.App;

/// <summary>메인 창의 뼈대: 시작·닫기, 작업 중 상태, 화면 언어, 설정 창, 업데이트</summary>
/// <remarks>일마다 partial로 나눔: Library(분류 카드) · Artist(모음 폴더 카드·방식 바꾸기) · Find(찾기·결과 목록) · Apply(정리·보관 폴더) · Preview(미리보기) · Language(언어로 나누기) · Series(시리즈 합치기) · Covers(표지 아이콘)</remarks>
public partial class MainWindow
{
    private readonly UpdateService _update = new();
    private UpdateInfo? _pendingUpdate;
    /// <summary>도는 작업의 취소 손잡이 (null이면 도는 작업이 없음)</summary>
    private CancellationTokenSource? _cts;
    /// <summary>도는 작업이 끝났음을 알림 (닫을 때 기다림)</summary>
    private TaskCompletionSource? _jobDone;
    /// <summary>지금 도는 작업의 표지 (끝난 작업의 늦은 진행 보고를 버림)</summary>
    private object? _job;
    private bool _closeAsking, _closeAfterStop;

    /// <summary>창을 짓고 카드·목록·단추를 설정에 맞춰 채움 (뜨면 --demo-find 처리와 업데이트 확인)</summary>
    public MainWindow()
    {
        InitializeComponent();
        UiText.Apply(this);   // XAML 글을 화면 언어로 (창이 뜨기 전에)
        Loc.Changed += OnLanguageChanged;

        TxtVersion.Text = $"v{_update.CurrentVersion}";
        InitLibrary();
        InitArtistRoots();
        InitResults();
        InitLanguage();
        InitSeries();
        InitCovers();
        FillColumn(SeriesList, ColSeriesTitle, 160);
        FillColumn(PlanList, ColPlanName, 110);
        FillColumn(LangList, ColLangName, 160);
        FillColumn(SkipList, ColSkipPlace, 200);
        Loaded += async (_, _) =>
        {
            if (((App)Application.Current).DemoFind) BtnFind_Click(this, new RoutedEventArgs());   // --demo-find: UI 확인용
            await CheckUpdateAsync();
        };
    }

    /// <summary>목록의 한 열이 남는 너비를 채우게 함 (창을 키우면 그 열이 넓어지고, 가로 막대가 안 생김)</summary>
    /// <param name="list">목록</param>
    /// <param name="fill">남는 너비를 받을 열</param>
    /// <param name="min">그 열의 가장 좁은 너비</param>
    private static void FillColumn(ListView list, GridViewColumn fill, double min)
    {
        void Fit()
        {
            if (list.View is not GridView view || list.ActualWidth <= 0) return;
            // 다른 열의 너비 + 세로 막대·테두리 몫을 뺀 나머지
            double others = view.Columns.Where(c => !ReferenceEquals(c, fill)).Sum(c => double.IsNaN(c.Width) ? c.ActualWidth : c.Width);
            fill.Width = Math.Max(min, list.ActualWidth - others - 34);
        }
        list.SizeChanged += (_, _) => Fit();
        list.Loaded += (_, _) => Fit();
    }

    /// <summary>작업([중복 찾기]·[중복 정리])이 도는 중인지</summary>
    internal bool IsJobRunning => _cts != null;

    /// <summary>작업을 시작함: 취소 손잡이·끝 알림을 만들고 겹치면 안 되는 단추를 막음</summary>
    /// <returns>이 작업의 표지 (진행 보고가 제 작업의 것인지 가림)</returns>
    private object BeginJob()
    {
        _cts = new CancellationTokenSource();
        _jobDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetBusy(true);
        return _job = new object();
    }

    /// <summary>작업이 끝남 (finally에서 부름)</summary>
    private void EndJob()
    {
        var done = _jobDone;
        _cts?.Dispose();
        _cts = null;
        _job = null;
        SetBusy(false);
        done?.TrySetResult();
    }

    /// <summary>작업 중에는 겹치면 안 되는 단추·카드를 막고 진행 막대를 보임</summary>
    private void SetBusy(bool busy)
    {
        CardsPaneEnabled(!busy);
        BtnFind.IsEnabled = !busy;
        BtnStop.IsEnabled = busy;
        BtnSettings.IsEnabled = !busy;
        BtnEmptyHold.IsEnabled = !busy;
        Bar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) Bar.Value = 0;
        foreach (var row in _rows) row.Locked = busy;   // 도는 중에는 체크를 못 바꿈 (이미 넘긴 줄은 풀어도 옮겨짐)
        foreach (var row in _langRows) row.Locked = busy;
        foreach (var row in _seriesRows) row.Locked = busy;
        foreach (var row in _coverRows) row.Locked = busy;
        RefreshApplyButton();
    }

    /// <summary>이미 넘겨진 진행 보고가 다 처리될 때까지 기다림 (Progress는 화면 스레드로 넘겨 받아 늦게 옴)</summary>
    private async Task FlushProgressAsync() => await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

    /// <summary>[멈추기] 단추: 도는 작업을 취소함</summary>
    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        if (_cts != null) TxtStatus.Text = Loc.T("멈추는 중이다냥…");
    }

    /// <summary>작업이 도는 중이면 묻고, 멈춘 뒤 닫음</summary>
    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_cts == null || _closeAfterStop) { base.OnClosing(e); return; }
        e.Cancel = true;            // 첫 await 전에 해야 함 (그 뒤엔 창이 이미 닫힘)
        if (_closeAsking) return;   // 이미 묻는 중이거나 멈추는 중
        _closeAsking = true;
        try
        {
            var answer = MessageBox.Show(this, Loc.T("작업이 도는 중이다냥. 멈추고 닫을까냥?\n\n이미 옮긴 작품은 보관 폴더에 그대로 있고, 뽑아 둔 그림 지문도 남는다냥."), "NekoOrganize",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (_cts == null)
            {
                // 묻는 동안 작업이 끝났으면 멈출 것이 없음: '예'면 그대로 닫히게 둠 (여기서 Close()를 또 부르면 닫히는 중의 창을 다시 닫아 WPF가 던짐)
                if (answer == MessageBoxResult.Yes) { e.Cancel = false; base.OnClosing(e); }
                return;
            }
            if (answer != MessageBoxResult.Yes) return;
            var done = _jobDone?.Task;
            _cts.Cancel();
            TxtStatus.Text = Loc.T("멈추는 중이다냥 — 곧 닫힌다냥");
            IsEnabled = false;
            // 멈춤은 작품과 작품 사이에서 걸림, 15초 안에 안 끝나면 기다리지 않고 닫음
            if (done != null) await Task.WhenAny(done, Task.Delay(TimeSpan.FromSeconds(15)));
            IsEnabled = true;   // 닫기가 안 돼도 꺼진 창으로 안 남게
            _closeAfterStop = true;
            Close();
        }
        finally { _closeAsking = false; }
    }

    /// <summary>창이 닫힐 때 언어 변경 구독을 뗌</summary>
    protected override void OnClosed(EventArgs e)
    {
        Loc.Changed -= OnLanguageChanged;   // 정적 이벤트라 안 떼면 닫힌 창이 남음
        base.OnClosed(e);
    }

    /// <summary>'준비됨' 상태 글</summary>
    private static string IdleStatus() => Loc.T("준비 완료다냥 ♪");
    /// <summary>상태 줄에 마지막으로 넣은 '준비됨' 글 (언어가 바뀔 때 상태 줄이 아직 이 글이면 새 언어로 바꿈)</summary>
    private string? _idleStatus;

    /// <summary>화면 언어가 바뀌면 코드가 채운 글(목록의 줄·요약·미리보기 이름표)을 새 언어로 다시 채움</summary>
    /// <remarks>XAML 글·Bind 글은 UiText가 바꿈. 도는 작업의 진행 글은 덮지 않음</remarks>
    private void OnLanguageChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(OnLanguageChanged); return; }
        foreach (var row in _rows) row.Refresh();
        foreach (var row in _langRows) row.Refresh();
        foreach (var row in _seriesRows) row.Refresh();
        ShowSeriesPreview(SeriesList.SelectedItem as ResultRow);
        foreach (var row in _coverRows) row.Refresh();   // 미리보기의 글도 줄에서 옴
        SkipList.Items.Refresh();
        if (_cts == null && TxtStatus.Text == _summaryShown)
        {
            // 마지막으로 보인 요약을 새 언어로
            if (_summaryIsLanguage && _languagePlan != null) TxtStatus.Text = _summaryShown = Describe.Summary(_languagePlan);
            else if (_plan != null) TxtStatus.Text = _summaryShown = Describe.Summary(_plan);
            else if (_artistPlan != null) TxtStatus.Text = _summaryShown = Describe.Summary(_artistPlan);
        }
        RefreshTabHeaders();
        if (TxtStatus.Text == _idleStatus) TxtStatus.Text = _idleStatus = IdleStatus();
        ShowPreview(PlanList.SelectedItem as PlanRow);
    }

    /// <summary>폴더를 탐색기로 엶 (없으면 상태 줄에 알림)</summary>
    private void OpenFolder(string path)
    {
        try
        {
            if (!Directory.Exists(path)) { TxtStatus.Text = Loc.F($"폴더가 없다냥: {path}"); return; }
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex) { TxtStatus.Text = Loc.F($"폴더를 열지 못했다냥 — {ex.Message}"); }
    }

    /// <summary>[설정] 단추: 설정 창을 열고, 닫으면 바뀐 설정을 알림</summary>
    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        new SettingsWindow { Owner = this }.ShowDialog();
        ApplyModeLayout();   // 작가 폴더 방식을 켜고 끄면 카드를 바꿔 보임
        // 판정에 드는 설정이 바뀌었으면 지금 목록은 옛 설정의 것 → 정리를 막고 알림
        AfterInputsChanged();
    }

    // 업데이트
    private bool _updating;   // 업데이트를 받는 중 (다 받으면 앱이 바로 다시 시작되므로 그사이 작업을 못 시작하게)

    /// <summary>새 버전이 있으면 [새 버전!] 단추를 보임</summary>
    private async Task CheckUpdateAsync()
    {
        try
        {
            _pendingUpdate = await _update.CheckAsync();
            if (_pendingUpdate != null)
            {
                BtnUpdate.Visibility = Visibility.Visible;
                var version = _pendingUpdate.TargetFullRelease.Version;
                UiText.Bind(BtnUpdate, ContentControl.ContentProperty, () => Loc.F($"🎀 v{version} 업데이트!"));
            }
        }
        catch { /* 오프라인 등은 무시 */ }
    }

    /// <summary>[새 버전!] 단추: 받아서 적용하고 앱을 다시 시작함 (작업 중이면 거절)</summary>
    private async void BtnUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        // 적용하면 앱이 곧장 꺼졌다 켜져서 도는 작업이 말없이 끊김
        if (_cts != null) { TxtStatus.Text = Loc.T("작업이 도는 중이다냥 — 업데이트는 끝난 뒤에 해 줘냥 (앱이 다시 시작된다냥)"); return; }
        BtnUpdate.IsEnabled = false;
        _updating = true;
        try
        {
            await _update.DownloadAndApplyAsync(_pendingUpdate,
                p => Dispatcher.Invoke(() => TxtStatus.Text = Loc.F($"업데이트 다운로드 {p}%")));
        }
        catch (Exception ex)
        {
            TxtStatus.Text = Loc.F($"업데이트 실패: {ex.Message}");
            BtnUpdate.IsEnabled = true;
        }
        finally { _updating = false; }
    }
}
