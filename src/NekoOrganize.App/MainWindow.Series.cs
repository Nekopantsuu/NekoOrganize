// 시리즈 합치기(시험 중): 같은 폴더 안의 같은 제목의 권들을 찾아 시리즈 탭에 보이고(권마다 앞쪽 그림 미리보기), 체크한 시리즈를 묻고 한 폴더로 합침
// + 시리즈 풀기: 기록에서 찾은 합친 시리즈를 같은 탭에 풀기 줄(체크 풂)로 보이고, 체크한 것을 기록대로 되돌림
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
    private readonly ObservableCollection<ResultRow> _seriesRows = [];   // 합치기 줄(SeriesRow)과 풀기 줄(SeriesUndoRow)
    private readonly ObservableCollection<SeriesVolumeView> _seriesVolumes = [];
    /// <summary>시리즈 찾기가 만난 문제 (건너뛴 작품 탭에 덧붙인 줄 — 다시 찾으면 갈아 끼움)</summary>
    private readonly List<SkipRow> _seriesProblems = [];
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

    /// <summary>지금 체크된 합치기 줄과 풀기 줄</summary>
    private (List<SeriesRow> Merge, List<SeriesUndoRow> Undo) SeriesTodo() =>
        ([.. _seriesRows.OfType<SeriesRow>().Where(r => r.WillMerge)], [.. _seriesRows.OfType<SeriesUndoRow>().Where(r => r.WillUndo)]);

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
            var (merge, undo) = SeriesTodo();
            if (undo.Count == 0) return merge.Count > 0 ? Loc.F($"📚 시리즈 합치기 ({merge.Count}개)") : Loc.T("📚 시리즈 합치기");
            return merge.Count == 0 ? Loc.F($"📚 시리즈 풀기 ({undo.Count}개)") : Loc.F($"📚 합치기 {merge.Count} · 풀기 {undo.Count}");
        });
        UiText.Bind(TabSeries, HeaderedContentControl.HeaderProperty, () => Loc.F($"시리즈 ({_seriesRows.Count})"));
        var (merging, undoing) = SeriesTodo();
        BtnApplySeries.IsEnabled = _cts == null && SeriesPlanIsCurrent && merging.Count + undoing.Count > 0;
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
        await RunFindAsync(s, (runner, progress, token) => runner.RunSeriesAsync(progress, token), (plan, runner) => ShowSeriesPlan(plan, runner.Problems),
            Loc.T("멈췄다냥 — 뽑아 둔 그림 지문은 남아 있어 다음엔 더 빨리 끝난다냥"), "시리즈 찾기");   // loc:none
    }

    /// <summary>시리즈 찾기의 결과를 시리즈 탭에 채우고 요약을 보임</summary>
    /// <param name="problems">훑다가 만난 문제 (기록 파일을 못 읽음 등 — 건너뛴 작품 탭에 덧붙임)</param>
    private void ShowSeriesPlan(SeriesPlan plan, IReadOnlyList<ScanProblem> problems)
    {
        _seriesPlan = plan;
        _seriesRows.Clear();
        // 걸리는 것이 없는 후보만 체크 (확인 필요는 체크를 풀어 둠)
        foreach (var group in plan.Groups) _seriesRows.Add(new SeriesRow { Group = group, Checked = !group.NeedsReview, CheckedChanged = RefreshSeriesUi });
        // 기록에서 찾은 합친 시리즈는 체크를 풀어 둠 (풀기는 사용자가 고를 때만)
        foreach (var undo in plan.Undos) _seriesRows.Add(new SeriesUndoRow { Undo = undo, CheckedChanged = RefreshSeriesUi });
        foreach (var old in _seriesProblems) _skipped.Remove(old);
        _seriesProblems.Clear();
        foreach (var problem in problems) _seriesProblems.Add(new SkipRow { Path = problem.Path, Why = () => Describe.Problem(problem) });
        foreach (var row in _seriesProblems) _skipped.Add(row);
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

    /// <summary>[시리즈 합치기] 단추: 체크한 시리즈를 묻고 권들의 쪽을 한 폴더로 옮김 (풀기 줄을 체크했으면 그것을 먼저 기록대로 되돌림)</summary>
    private async void BtnApplySeries_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null || _seriesPlan == null) return;
        if (_updating) { TxtStatus.Text = Loc.T("업데이트를 받는 중이다냥 — 곧 앱이 다시 시작된다냥"); return; }
        RefreshSeriesUi();
        if (!SeriesPlanIsCurrent) { TxtStatus.Text = StaleText(); return; }   // 옛 목록으로는 정리하지 않음 (러너도 거절함)
        var (merge, undo) = SeriesTodo();
        if (merge.Count + undo.Count == 0) { TxtStatus.Text = Loc.T("합치거나 풀 시리즈가 없다냥"); return; }
        // 합치면 권 폴더가 없어지고 쪽 이름이 바뀜, 풀면 기록대로 돌아감 → 기본 단추는 [아니요]
        var (question, title) = undo.Count == 0
            ? (Loc.F($"시리즈 {merge.Count}개(권 {merge.Sum(r => r.Volumes)}개 · {merge.Sum(r => r.Pages)}쪽)를 시리즈마다 한 폴더로 합칠까냥?\n\n쪽 이름이 '권-쪽' 번호로 바뀌고 빈 권 폴더는 없어진다냥.\n그림은 지우지 않고, 원래 자리는 기록해 둔다냥."), Loc.T("시리즈 합치기"))
            : merge.Count == 0
                ? (Loc.F($"합친 시리즈 {undo.Count}개(쪽 {undo.Sum(r => r.Pages)}장)를 기록대로 원래 권 폴더·원래 쪽 이름으로 되돌릴까냥?\n\n원래 자리에 같은 이름이 다시 생긴 시리즈는 그대로 둔다냥.\n그림은 지우지 않고, 푼 기록은 따로 남겨 둔다냥."), Loc.T("시리즈 풀기"))
                : (Loc.F($"시리즈 {merge.Count}개를 합치고, 합친 시리즈 {undo.Count}개를 원래대로 풀까냥?\n\n합치면 쪽 이름이 '권-쪽' 번호로 바뀌고 빈 권 폴더는 없어진다냥.\n풀면 기록대로 원래 권 폴더·원래 쪽 이름으로 돌아간다냥.\n그림은 지우지 않고, 원래 자리는 기록해 둔다냥."), Loc.T("시리즈 정리"));
        var answer = MessageBox.Show(this, question, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) { TxtStatus.Text = Loc.T("그대로 두었다냥"); return; }

        var plan = _seriesPlan;
        bool mergeOnly = undo.Count == 0;
        List<ResultRow> todo = [.. merge, .. undo];
        await RunApplyAsync(todo, r => r is SeriesUndoRow u ? u.Path : ((SeriesRow)r).Path,
            (runner, progress, token) => runner.ApplySeriesAsync(plan, [.. merge.Select(r => r.Group)], [.. undo.Select(r => r.Undo)], progress, token),
            (done, total) => mergeOnly ? Loc.F($"합치는 중이다냥… {done}/{total}개") : Loc.F($"시리즈를 정리하는 중이다냥… {done}/{total}개"),
            result => Task.FromResult(SeriesFinishText(result, merge, undo)),
            done => mergeOnly ? Loc.F($"멈췄다냥 — 시리즈 {done}개는 이미 합쳤다냥") : Loc.F($"멈췄다냥 — 시리즈 {done}개는 이미 정리했다냥"), "시리즈 합치기");   // loc:none
    }

    /// <summary>시리즈 정리가 끝났을 때 상태 줄의 글</summary>
    /// <remarks>합치기만이면 러너가 센 수로, 풀기가 있으면 줄의 결과로 셈 (줄은 끝 글보다 먼저 결과를 받음)</remarks>
    private static string SeriesFinishText(ApplyResult result, List<SeriesRow> merge, List<SeriesUndoRow> undo)
    {
        // 합치기만
        if (undo.Count == 0)
            return result.Failed == 0
                ? Loc.F($"시리즈 {result.Moved}개를 합쳤다냥 ♪")
                : Loc.F($"시리즈 {result.Moved}개를 합치고 {result.Failed}개는 합치지 못했다냥 — 목록의 까닭을 봐 줘냥");
        if (result.Failed > 0) return Loc.F($"{result.Moved}개는 정리하고 {result.Failed}개는 못 했다냥 — 목록의 까닭을 봐 줘냥");
        int merged = merge.Count(r => r.Moved), undone = undo.Count(r => r.Moved);
        return merge.Count == 0 ? Loc.F($"합친 시리즈 {undone}개를 풀었다냥 ♪") : Loc.F($"시리즈 {merged}개를 합치고 {undone}개를 풀었다냥 ♪");
    }

    /// <summary>시리즈 목록에서 줄을 고르면 그 권들의 미리보기를 바꿈</summary>
    private void SeriesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSeriesPreview(SeriesList.SelectedItem as ResultRow);

    /// <summary>시리즈 목록의 줄을 두 번 누르면 그 폴더를 엶 (합치기 줄: 합친 폴더·합치기 전이면 첫 권, 풀기 줄: 합친 폴더·푼 뒤면 첫 권)</summary>
    private void SeriesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SeriesList.SelectedItem is SeriesRow row) OpenFolder(row.Moved ? row.Path : row.Group.Volumes[0].Book.Path);
        else if (SeriesList.SelectedItem is SeriesUndoRow undo) OpenFolder(undo.Moved ? undo.MovedTo ?? undo.Undo.Volumes[0].Path : undo.Path);   // 푼 뒤에는 첫 권 폴더
    }

    /// <summary>고른 줄의 권마다 이름표와 앞쪽 세 장을 보임 (그림은 뒤에서 채움 — 다른 줄을 고르면 그만둠)</summary>
    private async void ShowSeriesPreview(ResultRow? selected)
    {
        int version = ++_seriesPreviewVersion;
        _seriesVolumes.Clear();
        if (selected == null || selected.Moved) return;
        // 권마다 이름표와 앞쪽 세 장 (풀기 줄은 합친 폴더 안의 그 권 쪽)
        var volumes = new List<(string Label, string Path, List<string> Pages)>();
        if (selected is SeriesRow row)
            for (int i = 0; i < row.Group.Volumes.Count; i++)
            {
                var book = row.Group.Volumes[i].Book;
                volumes.Add((Describe.Volume(row.Group.Volumes[i], i + 1), book.Path, [.. Enumerable.Range(0, Math.Min(3, book.Pages.Count)).Select(book.PagePath)]));
            }
        else if (selected is SeriesUndoRow undo)
            for (int i = 0; i < undo.Undo.Volumes.Count; i++)
            {
                var volume = undo.Undo.Volumes[i];
                volumes.Add((Describe.UndoVolume(volume, i + 1), volume.Path, [.. volume.Files.Take(3).Select(f => System.IO.Path.Combine(undo.Undo.Target, f.Name))]));
            }
        var views = new List<(List<string> Pages, SeriesVolumeView View)>();
        foreach (var (label, path, pages) in volumes)
        {
            var view = new SeriesVolumeView { Label = label, Path = path };
            views.Add((pages, view));
            _seriesVolumes.Add(view);
        }
        try
        {
            foreach (var (pages, view) in views)
                for (int p = 0; p < pages.Count; p++)
                {
                    var thumb = await Thumbs.LoadAsync(pages[p], 180);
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
