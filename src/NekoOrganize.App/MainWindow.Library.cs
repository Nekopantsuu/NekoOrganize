// 분류 카드: 라이브러리 폴더를 분류마다 넣고 뺌 (바뀌면 바로 저장)
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>분류 카드의 폴더 한 줄</summary>
/// <param name="Path">폴더의 전체 경로</param>
public sealed record FolderItem(string Path)
{
    /// <summary>카드에 보일 글 (긴 경로는 끝쪽 조각만)</summary>
    public string Display => Describe.ShortPath(Path);
}

public partial class MainWindow
{
    /// <summary>분류마다의 라이브러리 폴더 (카드의 목록이 이것을 보임)</summary>
    private readonly Dictionary<BookClass, ObservableCollection<FolderItem>> _folders = [];

    /// <summary>그 분류 카드의 폴더 목록</summary>
    private ListBox ListOf(BookClass c) => c switch
    {
        BookClass.UncensoredTranslated => LstUncensoredTranslated,
        BookClass.Uncensored => LstUncensored,
        BookClass.Translated => LstTranslated,
        _ => LstRaw,
    };

    /// <summary>그 분류 카드의 안내 글 (폴더가 없을 때만 보임)</summary>
    private TextBlock HintOf(BookClass c) => c switch
    {
        BookClass.UncensoredTranslated => HintUncensoredTranslated,
        BookClass.Uncensored => HintUncensored,
        BookClass.Translated => HintTranslated,
        _ => HintRaw,
    };

    /// <summary>카드의 목록을 설정의 라이브러리 폴더로 채움</summary>
    private void InitLibrary()
    {
        foreach (var c in BookClasses.All)
        {
            _folders[c] = [];
            ListOf(c).ItemsSource = _folders[c];
        }
        foreach (var folder in LibraryFolder.Parse(App.Settings.LibraryFolders)) _folders[folder.Class].Add(new FolderItem(folder.Path));
        RefreshFolderHints();
    }

    /// <summary>카드들을 켜거나 막음 (작업 중에는 폴더를 못 바꾸게)</summary>
    private void CardsPaneEnabled(bool on)
    {
        foreach (var card in CardsPane.Children.OfType<Border>()) card.IsEnabled = on;
    }

    /// <summary>폴더가 없는 카드에만 안내 글을 보임</summary>
    private void RefreshFolderHints()
    {
        foreach (var c in BookClasses.All) HintOf(c).Visibility = _folders[c].Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>단추·카드의 Tag에서 분류를 읽음</summary>
    private static BookClass ClassOf(object sender) =>
        BookClasses.TryParse((sender as FrameworkElement)?.Tag as string, out var c) ? c : BookClass.Raw;

    /// <summary>그 경로의 줄을 찾음 (대소문자 무시)</summary>
    private static FolderItem? Find(IEnumerable<FolderItem> list, string path) =>
        list.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>폴더들을 그 분류에 넣음. 다른 분류에 있던 폴더는 이쪽으로 옮김 (한 폴더에 분류는 하나)</summary>
    private void AddFolders(BookClass c, IEnumerable<string> paths)
    {
        int added = 0;
        bool loose = false;
        foreach (var raw in paths)
        {
            var path = LibraryFolder.Normalize(raw);
            if (path.Length == 0 || !Directory.Exists(path)) continue;   // 파일은 안 받음
            if (Find(_folders[c], path) != null) continue;               // 이미 이 분류에 있음
            foreach (var list in _folders.Values)
                if (Find(list, path) is { } elsewhere) list.Remove(elsewhere);
            _folders[c].Add(new FolderItem(path));
            added++;
            loose |= HasPagesDirectly(path);
        }
        if (added == 0) { TxtStatus.Text = Loc.T("넣을 폴더가 없다냥 — 만화 폴더들이 든 폴더를 넣어 줘냥"); return; }
        if (!SaveLibrary() || AfterInputsChanged()) return;
        // 작품 폴더 하나하나를 넣으면 폴더 이름의 낱말이 안 먹고 보관 폴더가 작품마다 생김 → 윗폴더를 권함
        TxtStatus.Text = loose
            ? Loc.F($"{BookClasses.Name(c)} 분류에 폴더 {added}개를 넣었다냥 — 그림이 바로 든 폴더가 있다냥. 작품 폴더들이 들어 있는 윗폴더를 넣는 쪽을 권한다냥")
            : Loc.F($"{BookClasses.Name(c)} 분류에 폴더 {added}개를 넣었다냥");
    }

    /// <summary>폴더 바로 아래에 쪽 그림이 있는지 (작품 폴더 자체를 넣은 것인지)</summary>
    private static bool HasPagesDirectly(string folder)
    {
        try { return BookScanner.ListPages(folder).Count > 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    /// <summary>카드의 목록에서 고른 폴더를 뺌 (폴더 자체는 그대로)</summary>
    private void RemoveSelectedFolders(BookClass c)
    {
        var picked = ListOf(c).SelectedItems.Cast<FolderItem>().ToList();
        if (picked.Count == 0) { TxtStatus.Text = Loc.T("뺄 폴더를 먼저 골라 줘냥"); return; }
        foreach (var item in picked) _folders[c].Remove(item);
        if (!SaveLibrary() || AfterInputsChanged()) return;
        TxtStatus.Text = Loc.F($"폴더 {picked.Count}개를 목록에서 뺐다냥 (폴더는 그대로다냥)");
    }

    /// <summary>카드의 폴더 목록을 설정에 적고 저장함</summary>
    /// <returns>저장됐으면 true (못 쓰면 상태 줄에 까닭)</returns>
    private bool SaveLibrary()
    {
        RefreshFolderHints();
        App.Settings.LibraryFolders = LibraryFolder.Format(BookClasses.All.SelectMany(c => _folders[c].Select(f => new LibraryFolder(c, f.Path))));
        try { App.Settings.Save(); return true; }
        catch (Exception ex)
        {
            TxtStatus.Text = Loc.F($"설정을 저장하지 못했다냥 — {ex.Message}");
            return false;
        }
    }

    /// <summary>카드 위로 폴더를 끌어 오면 복사 커서를 보임 (작업 중이면 막음)</summary>
    private void Card_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _cts == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>카드에 폴더를 놓으면 그 분류로 넣음</summary>
    private void Card_Drop(object sender, DragEventArgs e)
    {
        if (_cts != null || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        AddFolders(ClassOf(sender), paths);
        e.Handled = true;
    }

    /// <summary>[＋] 단추: 폴더를 골라 그 분류에 넣음</summary>
    private void BtnAddFolder_Click(object sender, RoutedEventArgs e)
    {
        var c = ClassOf(sender);
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = Loc.F($"{BookClasses.Name(c)} 만화가 든 폴더를 골라 줘냥") };
        if (dialog.ShowDialog(this) == true) AddFolders(c, dialog.FolderNames);
    }

    /// <summary>[－] 단추: 고른 폴더를 목록에서 뺌</summary>
    private void BtnRemoveFolder_Click(object sender, RoutedEventArgs e) => RemoveSelectedFolders(ClassOf(sender));

    /// <summary>폴더 목록에서 Delete 키: 고른 폴더를 뺌</summary>
    private void FolderList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        RemoveSelectedFolders(ClassOf(sender));
        e.Handled = true;
    }
}
