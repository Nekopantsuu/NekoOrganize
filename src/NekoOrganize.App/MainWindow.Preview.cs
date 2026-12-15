// 미리보기: 고른 줄의 작품(왼쪽)과 그 근거가 된 남는 작품(오른쪽)의 짝이 된 쪽을 나란히 보임 (어느 쪽을 보일지는 PreviewPicker)
using System.Collections.ObjectModel;
using System.Windows;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

public partial class MainWindow
{
    /// <summary>미리보기에 보일 쪽 쌍의 수</summary>
    private const int PreviewSamples = 6;
    /// <summary>미리보기 그림의 세로 한도 (화면에는 250까지 보이지만 배율이 큰 화면을 생각해 넉넉히)</summary>
    private const int ThumbHeight = 420;

    private readonly ObservableCollection<PreviewPair> _pairs = [];
    /// <summary>미리보기를 바꿀 때마다 올림 (늦게 끝난 옛 그림 읽기가 새 미리보기를 덮지 않게)</summary>
    private int _previewVersion;
    private string? _previewLeftPath, _previewRightPath;

    /// <summary>고른 줄의 미리보기를 채움</summary>
    /// <param name="row">고른 줄 (null이면 비움)</param>
    private async void ShowPreview(PlanRow? row)
    {
        int version = ++_previewVersion;
        _pairs.Clear();
        _previewLeftPath = row?.Path;
        _previewRightPath = row?.Item.Keeper?.Path;
        BtnOpenLeft.IsEnabled = _previewLeftPath != null;
        BtnOpenRight.IsEnabled = _previewRightPath != null;
        if (row == null)
        {
            TxtPreviewTitle.Text = Loc.T("미리보기");
            TxtPreviewLeft.Text = TxtPreviewRight.Text = "";
            return;
        }

        var book = row.Item.Book;
        var keeper = row.Item.Keeper;
        TxtPreviewTitle.Text = row.Name;
        // 작가 폴더 방식: 옮길 판(중복·학습) · 완료로 갈 판 · 그대로 둘 판과 그 근거가 된 남는 판
        TxtPreviewLeft.Text = row.Artist is { } line
            ? line.Leaves ? Loc.F($"옮길 판 · {book.Name}") : line.Action == ArtistAction.ToDone ? Loc.F($"완료로 갈 판 · {book.Name}") : Loc.F($"그대로 둘 판 · {book.Name}")
            : row.IsRemove ? Loc.F($"치울 작품 · {book.Name}") : Loc.F($"남길 작품 · {book.Name}");
        TxtPreviewRight.Text = keeper == null ? ""
            : row.Artist != null ? Loc.F($"남는 판 · {keeper.Name}")
            : row.IsRemove ? Loc.F($"남길 작품 · {keeper.Name}") : Loc.F($"견준 작품 · {keeper.Name}");

        // 이 작품에만 있는 쪽(오른쪽에 짝이 없음)과 짝이 된 쪽을 섞어 보임
        var samples = PreviewPicker.Pick(row.Item, PreviewSamples);
        var pairs = new List<PreviewPair>();
        foreach (var (x, y) in samples)
        {
            var pair = new PreviewPair
            {
                LeftLabel = Loc.F($"{x + 1}쪽 · {book.Pages[x].Name}"),
                RightLabel = keeper == null ? "" : y >= 0 ? Loc.F($"{y + 1}쪽 · {keeper.Pages[y].Name}") : Loc.T("이 작품에만 있는 쪽"),
            };
            pairs.Add(pair);
            _pairs.Add(pair);
        }

        // 그림은 뒤에서 채움 (그사이 다른 줄을 고르면 그만둠)
        try
        {
            for (int i = 0; i < samples.Count; i++)
            {
                var (x, y) = samples[i];
                var left = await Thumbs.LoadAsync(book.PagePath(x), ThumbHeight);
                if (version != _previewVersion) return;
                pairs[i].Left = left;
                if (y < 0 || keeper == null) continue;
                var right = await Thumbs.LoadAsync(keeper.PagePath(y), ThumbHeight);
                if (version != _previewVersion) return;
                pairs[i].Right = right;
            }
        }
        catch (Exception ex)
        {
            // 미리보기 그림을 못 만들어도 목록은 그대로 씀
            App.LogCrash("미리보기", ex);   // loc:none
        }
    }

    /// <summary>미리보기 왼쪽 작품의 폴더를 엶</summary>
    private void BtnOpenLeft_Click(object sender, RoutedEventArgs e)
    {
        if (_previewLeftPath != null) OpenFolder(_previewLeftPath);
    }

    /// <summary>미리보기 오른쪽 작품의 폴더를 엶</summary>
    private void BtnOpenRight_Click(object sender, RoutedEventArgs e)
    {
        if (_previewRightPath != null) OpenFolder(_previewRightPath);
    }
}
