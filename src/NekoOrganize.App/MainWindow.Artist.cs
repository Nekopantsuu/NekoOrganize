// 모음 폴더 카드: 작가 폴더 방식(시험 중)의 모음 폴더를 넣고 뺌 (바뀌면 바로 저장) + 방식에 따라 카드를 바꿔 보임
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

public partial class MainWindow
{
    /// <summary>모음 폴더들 (카드의 목록이 이것을 보임)</summary>
    private readonly ObservableCollection<FolderItem> _artistRoots = [];

    /// <summary>모음 폴더 카드를 설정으로 채우고 방식에 맞는 카드를 보임</summary>
    private void InitArtistRoots()
    {
        LstArtistRoots.ItemsSource = _artistRoots;
        foreach (var root in ArtistLibrary.ParseRoots(App.Settings.ArtistRoots)) _artistRoots.Add(new FolderItem(root));
        RefreshArtistHint();
        ApplyModeLayout();
    }

    /// <summary>설정의 방식에 맞춰 분류 카드 넷 또는 모음 폴더 카드와 처음 화면의 안내 글을 보임</summary>
    private void ApplyModeLayout()
    {
        bool artist = App.Settings.UseArtistMode;
        foreach (var card in CardsPane.Children.OfType<Border>())
            card.Visibility = ReferenceEquals(card, ArtistCard) == artist ? Visibility.Visible : Visibility.Collapsed;
        // 비우기는 보관 폴더(_nekoorg)만 — 작가 폴더 방식의 완료·중복·학습은 지우는 대상이 아님
        BtnEmptyHold.Visibility = artist ? Visibility.Collapsed : Visibility.Visible;
        // 그 속성에 글을 넣는 곳은 여기뿐 (언어가 바뀌면 UiText가 다시 지음)
        UiText.Bind(TxtHintTitle, TextBlock.TextProperty, () => artist
            ? Loc.T("모음 폴더 카드에 작가 폴더들이 든 폴더를 넣고 [중복 찾기]를 누르라냥")
            : Loc.T("분류 카드에 만화 폴더를 넣고 [중복 찾기]를 누르라냥"));
        UiText.Bind(TxtHintBody1, TextBlock.TextProperty, () => artist
            ? Loc.T("작가 폴더마다 같은 작품의 판을 묶어 가장 좋은 판은 완료로, 밀려난 판은 중복·학습으로 고른다냥")
            : Loc.T("만화를 열어 그림이 같은 작품끼리 묶고, 분류가 낮은 쪽을 치울 것으로 고른다냥"));
        UiText.Bind(TxtHintBody2, TextBlock.TextProperty, () => artist
            ? Loc.T("찾기는 아무것도 옮기지 않는다냥. 목록을 보고 [중복 정리]를 눌러야 옮긴다냥")
            : Loc.T("찾기는 아무것도 옮기지 않는다냥. 목록을 보고 [중복 정리]를 눌러야 보관 폴더로 옮긴다냥"));
        UiText.Bind(BtnHold, ToolTipProperty, () => artist
            ? Loc.F($"작가 폴더마다의 {ArtistNames.DoneFolder}·{ArtistNames.DuplicateFolder}·{ArtistNames.TrainingFolder} 폴더를 연다냥")
            : Loc.T("치운 작품을 옮겨 둔 폴더를 연다냥. 확인한 뒤 직접 비우면 된다냥"));
        UiText.Bind(BtnApply, ToolTipProperty, () => artist
            ? Loc.F($"체크한 줄의 작품을 {ArtistNames.DoneFolder}·{ArtistNames.DuplicateFolder}·{ArtistNames.TrainingFolder} 폴더로 옮긴다냥. 지우지는 않는다냥")
            : Loc.T("체크한 '치움' 작품을 보관 폴더로 옮긴다냥. 지우지는 않는다냥"));
    }

    /// <summary>모음 폴더가 없을 때만 안내 글을 보임</summary>
    private void RefreshArtistHint() => HintArtistRoots.Visibility = _artistRoots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>폴더들을 모음 폴더로 넣음</summary>
    private void AddArtistRoots(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var raw in paths)
        {
            var path = LibraryFolder.Normalize(raw);
            if (path.Length == 0 || !Directory.Exists(path) || Find(_artistRoots, path) != null) continue;   // 파일·이미 있는 폴더는 안 받음
            _artistRoots.Add(new FolderItem(path));
            added++;
        }
        if (added == 0) { TxtStatus.Text = Loc.T("넣을 폴더가 없다냥 — 작가 폴더들이 든 폴더를 넣어 줘냥"); return; }
        if (!SaveArtistRoots() || AfterInputsChanged()) return;
        TxtStatus.Text = Loc.F($"모음 폴더 {added}개를 넣었다냥");
    }

    /// <summary>목록에서 고른 모음 폴더를 뺌 (폴더 자체는 그대로)</summary>
    private void RemoveSelectedArtistRoots()
    {
        var picked = LstArtistRoots.SelectedItems.Cast<FolderItem>().ToList();
        if (picked.Count == 0) { TxtStatus.Text = Loc.T("뺄 폴더를 먼저 골라 줘냥"); return; }
        foreach (var item in picked) _artistRoots.Remove(item);
        if (!SaveArtistRoots() || AfterInputsChanged()) return;
        TxtStatus.Text = Loc.F($"폴더 {picked.Count}개를 목록에서 뺐다냥 (폴더는 그대로다냥)");
    }

    /// <summary>모음 폴더 목록을 설정에 적고 저장함</summary>
    /// <returns>저장됐으면 true (못 쓰면 상태 줄에 까닭)</returns>
    private bool SaveArtistRoots()
    {
        RefreshArtistHint();
        App.Settings.ArtistRoots = ArtistLibrary.FormatRoots(_artistRoots.Select(f => f.Path));
        try { App.Settings.Save(); return true; }
        catch (Exception ex)
        {
            TxtStatus.Text = Loc.F($"설정을 저장하지 못했다냥 — {ex.Message}");
            return false;
        }
    }

    /// <summary>모음 폴더 카드에 폴더를 놓으면 넣음</summary>
    private void ArtistCard_Drop(object sender, DragEventArgs e)
    {
        if (_cts != null || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        AddArtistRoots(paths);
        e.Handled = true;
    }

    /// <summary>[＋] 단추: 모음 폴더를 골라 넣음</summary>
    private void BtnAddArtistRoot_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = Loc.T("작가 폴더들이 든 모음 폴더를 골라 줘냥") };
        if (dialog.ShowDialog(this) == true) AddArtistRoots(dialog.FolderNames);
    }

    /// <summary>[－] 단추: 고른 모음 폴더를 목록에서 뺌</summary>
    private void BtnRemoveArtistRoot_Click(object sender, RoutedEventArgs e) => RemoveSelectedArtistRoots();

    /// <summary>모음 폴더 목록에서 Delete 키: 고른 폴더를 뺌</summary>
    private void ArtistRootList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        RemoveSelectedArtistRoots();
        e.Handled = true;
    }
}
