// 시리즈 합치기(시험 중): 같은 폴더 안의 같은 제목의 권들을 찾아 시리즈 탭에 보이고(권마다 앞쪽 그림 미리보기), 체크한 시리즈를 묻고 한 폴더로 합침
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
    private readonly ObservableCollection<SeriesRow> _seriesRows = [];
    private readonly ObservableCollection<SeriesVolumeView> _seriesVolumes = [];
    /// <summary>시리즈 합치기의 마지막 계획 (없으면 아직 안 찾음)</summary>
    private SeriesPlan? _seriesPlan;
    /// <summary>시리즈 미리보기의 판 (다른 줄을 고르면 앞의 그림 읽기를 버림)</summary>
    private int _seriesPreviewVersion;

    /// <summary>시리즈 목록을 창에 걸고(작가로 묶음) 단추를 설정에 맞춤</summary>
    private void InitSeries()
    {
        SeriesList.ItemsSource = _seriesRows;
        SeriesVolumes.ItemsSource = _seriesVolumes;
        CollectionViewSource.GetDefaultView(_seriesRows).GroupDescriptions.Add(new PropertyGroupDescription(nameof(SeriesRow.ArtistName)));
        RefreshSeriesUi();
    }

    /// <summary>지금 시리즈 목록이 지금의 모음 폴더·설정으로 찾은 것인지</summary>
    private bool SeriesPlanIsCurrent => _seriesPlan != null && App.Settings.SeriesMergeOn && _seriesPlan.IsCurrentFor(App.Settings);

    /// <summary>[시리즈 찾기]·[시리즈 합치기] 단추와 시리즈 탭을 설정·목록·작업 상태에 맞춤</summary>
    private void RefreshSeriesUi()
    {
        BtnSeries.Visibility = App.Settings.SeriesMergeOn ? Visibility.Visible : Visibility.Collapsed;
        BtnSeries.IsEnabled = _cts == null;
        var shown = _seriesPlan != null ? Visibility.Visible : Visibility.Collapsed;
        TabSeries.Visibility = shown;
        BtnApplySeries.Visibility = shown;
        // 그 속성에 글을 넣는 곳은 여기뿐 (언어가 바뀌면 UiText가 다시 지음)
        UiText.Bind(BtnApplySeries, ContentControl.ContentProperty, () =>
        {
            int todo = _seriesRows.Count(r => r.WillMerge);
            return todo > 0 ? Loc.F($"📚 시리즈 합치기 ({todo}개)") : Loc.T("📚 시리즈 합치기");
        });
        UiText.Bind(TabSeries, HeaderedContentControl.HeaderProperty, () => Loc.F($"시리즈 ({_seriesRows.Count})"));
        BtnApplySeries.IsEnabled = _cts == null && SeriesPlanIsCurrent && _seriesRows.Any(r => r.WillMerge);
        SeriesList.Opacity = _seriesPlan != null && !SeriesPlanIsCurrent ? 0.5 : 1;   // 옛 목록은 흐리게
    }

    /// <summary>[시리즈 찾기] 단추: 모음 폴더의 작가 폴더마다 시리즈 후보를 찾음 (아무것도 옮기지 않음)</summary>
    private async void BtnSeries_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        var s = App.Settings.ShallowClone();
        if (ArtistLibrary.ParseRoots(s.ArtistRoots).Count == 0)
        {
            TxtStatus.Text = Loc.T("먼저 모음 폴더 카드에 작가 폴더들이 든 폴더를 넣어 줘냥 (・ω・`)");
            return;
        }
        var job = BeginJob();
        var token = _cts!.Token;
        TxtStatus.Text = Loc.T("찾는 중이다냥… (ฅ'ω'ฅ)");
        using var runner = new PipelineRunner(s);
        var progress = new Progress<JobProgress>(p =>
        {
            if (!ReferenceEquals(_job, job)) return;   // 끝난 작업의 늦은 보고는 버림
            Bar.Value = p.Percent;
            TxtStatus.Text = p.Stage;
        });
        try
        {
            var plan = await Task.Run(() => runner.RunSeriesAsync(progress, token));
            _job = null;
            ShowSeriesPlan(plan);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _job = null;
            TxtStatus.Text = Loc.T("멈췄다냥 — 뽑아 둔 그림 지문은 남아 있어 다음엔 더 빨리 끝난다냥");
        }
        catch (PipelineRefusedException ex)
        {
            _job = null;
            TxtStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _job = null;
            App.LogCrash("시리즈 찾기", ex);   // loc:none
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>시리즈 찾기의 결과를 시리즈 탭에 채우고 요약을 보임</summary>
    private void ShowSeriesPlan(SeriesPlan plan)
    {
        _seriesPlan = plan;
        _seriesRows.Clear();
        // 걸리는 것이 없는 후보만 체크 (확인 필요는 체크를 풀어 둠)
        foreach (var group in plan.Groups) _seriesRows.Add(new SeriesRow { Group = group, Checked = !group.NeedsReview, CheckedChanged = RefreshSeriesUi });
        HintPane.Visibility = Visibility.Collapsed;
        Tabs.Visibility = Visibility.Visible;
        RefreshTabHeaders();
        RefreshSeriesUi();
        Tabs.SelectedItem = TabSeries;
        SeriesList.SelectedItem = _seriesRows.FirstOrDefault();
        if (SeriesList.SelectedItem == null) ShowSeriesPreview(null);
        TxtStatus.Text = Describe.Summary(plan);
        _summaryShown = null;
    }

    /// <summary>[시리즈 합치기] 단추: 체크한 시리즈를 묻고 권들의 쪽을 한 폴더로 옮김</summary>
    private async void BtnApplySeries_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null || _seriesPlan == null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        RefreshSeriesUi();
        if (!SeriesPlanIsCurrent) { TxtStatus.Text = StaleText(); return; }   // 옛 목록으로는 합치지 않음 (러너도 거절함)
        var todo = _seriesRows.Where(r => r.WillMerge).ToList();
        if (todo.Count == 0) { TxtStatus.Text = Loc.T("합칠 시리즈가 없다냥"); return; }
        // 합치면 권 폴더가 없어지고 쪽 이름이 바뀜 → 기본 단추는 [아니요]
        var answer = MessageBox.Show(this,
            Loc.F($"시리즈 {todo.Count}개(권 {todo.Sum(r => r.Volumes)}개 · {todo.Sum(r => r.Pages)}쪽)를 시리즈마다 한 폴더로 합칠까냥?\n\n쪽 이름이 '권-쪽' 번호로 바뀌고 빈 권 폴더는 없어진다냥.\n그림은 지우지 않고, 원래 자리는 기록해 둔다냥."),
            Loc.T("시리즈 합치기"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) { TxtStatus.Text = Loc.T("그대로 두었다냥"); return; }

        var plan = _seriesPlan;
        var byPath = todo.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        var job = BeginJob();
        var token = _cts!.Token;
        int merged = 0;
        var counted = new HashSet<SeriesRow>();
        using var runner = new PipelineRunner(App.Settings.ShallowClone());
        var progress = new Progress<JobProgress>(p =>
        {
            // 줄의 결과는 늦게 와도 적음. 기록을 못 쓴 줄은 경고가 한 번 더 옴 → 합친 수는 줄마다 한 번만
            if (p.Item != null && byPath.TryGetValue(p.Item, out var row))
            {
                row.SetResult(p.Error, p.Warning);
                if (p.Error == null && counted.Add(row)) merged++;
            }
            if (!ReferenceEquals(_job, job)) return;
            Bar.Value = p.Percent;
            TxtStatus.Text = Loc.F($"합치는 중이다냥… {merged}/{todo.Count}개");
        });
        try
        {
            var result = await Task.Run(() => runner.ApplySeriesAsync(plan, [.. todo.Select(r => r.Group)], progress, token));
            await FlushProgressAsync();
            _job = null;
            TxtStatus.Text = result.Failed == 0
                ? Loc.F($"시리즈 {result.Moved}개를 합쳤다냥 ♪")
                : Loc.F($"시리즈 {result.Moved}개를 합치고 {result.Failed}개는 합치지 못했다냥 — 목록의 까닭을 봐 줘냥");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await FlushProgressAsync();
            _job = null;
            TxtStatus.Text = Loc.F($"멈췄다냥 — 시리즈 {merged}개는 이미 합쳤다냥");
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
            App.LogCrash("시리즈 합치기", ex);   // loc:none
            TxtStatus.Text = Loc.F($"오류: {ex.Message}");
        }
        finally { EndJob(); }
    }

    /// <summary>시리즈 목록에서 줄을 고르면 그 권들의 미리보기를 바꿈</summary>
    private void SeriesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSeriesPreview(SeriesList.SelectedItem as SeriesRow);

    /// <summary>시리즈 목록의 줄을 두 번 누르면 합친 폴더(합치기 전이면 첫 권의 폴더)를 엶</summary>
    private void SeriesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SeriesList.SelectedItem is SeriesRow row) OpenFolder(row.Moved ? row.Path : row.Group.Volumes[0].Book.Path);
    }

    /// <summary>고른 시리즈의 권마다 이름표와 앞쪽 세 장을 보임 (그림은 뒤에서 채움 — 다른 줄을 고르면 그만둠)</summary>
    private async void ShowSeriesPreview(SeriesRow? row)
    {
        int version = ++_seriesPreviewVersion;
        _seriesVolumes.Clear();
        if (row == null || row.Moved) return;
        var views = new List<(SeriesVolume Volume, SeriesVolumeView View)>();
        for (int i = 0; i < row.Group.Volumes.Count; i++)
        {
            var volume = row.Group.Volumes[i];
            var view = new SeriesVolumeView { Label = Describe.Volume(volume, i + 1), Path = volume.Book.Path };
            views.Add((volume, view));
            _seriesVolumes.Add(view);
        }
        try
        {
            foreach (var (volume, view) in views)
                for (int p = 0; p < Math.Min(3, volume.Book.Pages.Count); p++)
                {
                    var thumb = await Thumbs.LoadAsync(volume.Book.PagePath(p), 180);
                    if (version != _seriesPreviewVersion) return;
                    if (p == 0) view.First = thumb;
                    else if (p == 1) view.Second = thumb;
                    else view.Third = thumb;
                }
        }
        catch (Exception ex)
        {
            // 미리보기 그림을 못 만들어도 목록은 그대로 씀
            App.LogCrash("시리즈 미리보기", ex);   // loc:none
        }
    }
}
