using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>설정 창: 이름 낱말·판정 비율·작가 폴더 방식([저장]으로 적음), 화면 언어·테마(고르는 즉시 적용), 정보</summary>
public partial class SettingsWindow
{
    /// <summary>창을 짓고 칸을 지금 설정으로 채움</summary>
    public SettingsWindow()
    {
        InitializeComponent();
        UiText.Apply(this);   // XAML 글을 화면 언어로 (창이 뜨기 전에)
        Loc.Changed += OnLanguageChanged;

        var s = App.Settings;
        SwNameTags.IsChecked = s.UseNameTags;
        TxtTagsUncensored.Text = s.TagsUncensored;
        TxtTagsTranslated.Text = s.TagsTranslated;
        TxtTagsIgnore.Text = s.TagsIgnore;
        SldShared.Value = s.MinSharedPercent;
        TxtSharedValue.Text = $"{s.MinSharedPercent}%";
        SwDeleteRemoved.IsChecked = s.DeleteRemovedBooks;
        SwArtistMode.IsChecked = s.UseArtistMode;
        TxtArtistRaw.Text = s.ArtistRawNames;
        TxtArtistTranslated.Text = s.ArtistTranslatedNames;
        TxtArtistUncensored.Text = s.ArtistUncensoredNames;
        SwTrainingPairs.IsChecked = s.CollectTrainingPairs;
        SwLanguageSort.IsChecked = s.UseLanguageSort;
        SwSeriesMerge.IsChecked = s.UseSeriesMerge;
        SwCoverIcons.IsChecked = s.UseCoverIcons;
        TxtLanguageJapanese.Text = s.LanguageJapaneseName;
        TxtLanguageChinese.Text = s.LanguageChineseName;
        TxtLanguageEnglish.Text = s.LanguageEnglishName;
        UiText.FillLanguagePicker(CmbUiLanguage);
        (s.Theme == "Dark" ? RbThemeDark : RbThemeLight).IsChecked = true;
        TxtAboutVersion.Text = Loc.F($"버전 v{new UpdateService().CurrentVersion}");
    }

    /// <summary>칸의 값을 설정에 적고 저장함</summary>
    /// <returns>저장됐으면 true (못 쓰면 아래 줄에 까닭을 적고 false)</returns>
    private bool Save()
    {
        // 판 폴더 이름 칸이 쓸 수 없으면 저장하지 않고 까닭을 알림 (빈 칸·특수 폴더 이름·두 칸에 같은 낱말)
        if (ArtistNames.Problem(TxtArtistRaw.Text, TxtArtistTranslated.Text, TxtArtistUncensored.Text) is { } problem)
        {
            TxtNote.Text = problem;
            return false;
        }
        // 언어 폴더 이름도 같음 (빈 이름·같은 이름·이 앱의 폴더·이름 낱말이 든 이름)
        var languages = new LanguageNames(TxtLanguageJapanese.Text.Trim(), TxtLanguageChinese.Text.Trim(), TxtLanguageEnglish.Text.Trim());
        var tags = SwNameTags.IsChecked == true
            ? new NameTags(NameTags.Split(TxtTagsUncensored.Text), NameTags.Split(TxtTagsTranslated.Text), NameTags.Split(TxtTagsIgnore.Text))
            : NameTags.None;
        if (languages.Problem(tags) is { } languageProblem)
        {
            TxtNote.Text = languageProblem;
            return false;
        }
        var s = App.Settings;
        s.UseNameTags = SwNameTags.IsChecked == true;
        s.TagsUncensored = TxtTagsUncensored.Text.Trim();
        s.TagsTranslated = TxtTagsTranslated.Text.Trim();
        s.TagsIgnore = TxtTagsIgnore.Text.Trim();
        s.MinSharedPercent = Math.Clamp((int)Math.Round(SldShared.Value), 50, 100);
        s.DeleteRemovedBooks = SwDeleteRemoved.IsChecked == true;
        s.UseArtistMode = SwArtistMode.IsChecked == true;
        s.ArtistRawNames = TxtArtistRaw.Text.Trim();
        s.ArtistTranslatedNames = TxtArtistTranslated.Text.Trim();
        s.ArtistUncensoredNames = TxtArtistUncensored.Text.Trim();
        s.CollectTrainingPairs = SwTrainingPairs.IsChecked == true;
        s.UseLanguageSort = SwLanguageSort.IsChecked == true;
        s.UseSeriesMerge = SwSeriesMerge.IsChecked == true;
        s.UseCoverIcons = SwCoverIcons.IsChecked == true;
        s.LanguageJapaneseName = languages.Japanese;
        s.LanguageChineseName = languages.Chinese;
        s.LanguageEnglishName = languages.English;
        try
        {
            s.Save();
            return true;
        }
        catch (Exception ex)
        {
            TxtNote.Text = Loc.F($"설정을 저장하지 못했다냥 — {ex.Message}");
            return false;
        }
    }

    /// <summary>[저장] 단추: 저장되면 닫음 (실패하면 그대로 둠)</summary>
    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (Save()) Close();
    }

    /// <summary>[닫기] 단추: 이름 낱말·판정 칸의 고친 것은 버리고 닫음</summary>
    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>[기본 낱말로 되돌리기] 단추: 세 낱말 칸을 기본값으로 채움 (저장은 [저장]을 눌러야)</summary>
    private void BtnDefaultTags_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        TxtTagsUncensored.Text = defaults.TagsUncensored;
        TxtTagsTranslated.Text = defaults.TagsTranslated;
        TxtTagsIgnore.Text = defaults.TagsIgnore;
    }


    /// <summary>[기본 이름으로 되돌리기] 단추: 판 폴더 이름 세 칸을 기본값으로 채움 (저장은 [저장]을 눌러야)</summary>
    private void BtnDefaultArtistNames_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        TxtArtistRaw.Text = defaults.ArtistRawNames;
        TxtArtistTranslated.Text = defaults.ArtistTranslatedNames;
        TxtArtistUncensored.Text = defaults.ArtistUncensoredNames;
    }

    /// <summary>같은 쪽 비율을 끌면 옆의 숫자를 맞춤</summary>
    private void SldShared_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtSharedValue != null) TxtSharedValue.Text = $"{(int)Math.Round(e.NewValue)}%";
    }

    /// <summary>화면 언어 칸에서 고르면 바로 저장·적용</summary>
    private void UiLanguage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UiText.ApplyPicked(CmbUiLanguage, save: true);
    }

    /// <summary>테마를 고르면 바로 저장하고 열린 창 전부에 적용</summary>
    private void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        var theme = RbThemeDark.IsChecked == true ? "Dark" : "Light";
        App.Settings.Theme = theme;
        try { App.Settings.Save(); } catch { /* 못 써도 이번 실행은 바뀜 */ }
        AppTheme.Apply(theme);       // 열린 모든 창에 즉시 반영
        MangaTextures.Refresh();     // 격자·톤망점도 새 테마 색으로
        AppTheme.RefreshLogo();      // 로고는 스냅샷 브러시라 새로 그려야 함
    }

    /// <summary>[데이터 폴더 열기] 단추: 설정·캐시·오류 기록이 있는 폴더를 엶</summary>
    private void BtnDataDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            Process.Start(new ProcessStartInfo { FileName = AppSettings.DataDir, UseShellExecute = true });
        }
        catch (Exception ex) { TxtNote.Text = Loc.F($"폴더를 열지 못했다냥 — {ex.Message}"); }
    }

    /// <summary>[GitHub 열기] 단추: 저장소 쪽을 브라우저로 엶</summary>
    private void BtnGitHub_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo { FileName = UpdateService.RepoUrl, UseShellExecute = true }); }
        catch (Exception ex) { TxtNote.Text = Loc.F($"쪽을 열지 못했다냥 — {ex.Message}"); }
    }

    /// <summary>화면 언어가 바뀌면 코드가 채운 글을 다시 채움 (XAML 글은 UiText 담당)</summary>
    private void OnLanguageChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(OnLanguageChanged); return; }
        TxtAboutVersion.Text = Loc.F($"버전 v{new UpdateService().CurrentVersion}");
        TxtNote.Text = "";
    }

    /// <summary>닫히면 화면 언어 변경 구독을 뗌</summary>
    protected override void OnClosed(EventArgs e)
    {
        Loc.Changed -= OnLanguageChanged;   // 정적 이벤트라 안 떼면 닫힌 창이 남음
        base.OnClosed(e);
    }
}
