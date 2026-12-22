using System.Text.Json;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests;

/// <summary>AppSettings — 기본값, settings.json 저장·읽기, 유효값 맞춤(Load 안의 MigrateLegacy).
/// Load/Save는 NEKOORG_SETTINGS로 임시 폴더의 파일을 가리킨 상태에서만 부른다 — 사용자의 %AppData% 설정을 건드리지 않게.</summary>
[Collection(EnvCollection.Name)]
public class AppSettingsTests
{
    private static AppSettings LoadFrom(string path) => SettingsTestHelpers.WithEnv("NEKOORG_SETTINGS", path, AppSettings.Load);

    private static void SaveTo(AppSettings s, string path) => SettingsTestHelpers.WithEnv("NEKOORG_SETTINGS", path, s.Save);

    /// <summary>사용자가 settings.json을 손으로 고친 것처럼 JSON을 그대로 써 두고 읽는다.</summary>
    private static AppSettings LoadJson(TempDir t, string json)
    {
        var path = t.At("settings.json");
        File.WriteAllText(path, json);
        return LoadFrom(path);
    }

    private static object? Value(AppSettings s, string property) => typeof(AppSettings).GetProperty(property)!.GetValue(s);

    // ── 기본값 ──

    [Fact]
    public void Defaults_LightTheme_LanguageNotChosenYet()
    {
        var s = new AppSettings();

        Assert.Equal("Light", s.Theme);
        Assert.Equal("", s.UiLanguage);   // 안 고름 = Windows 화면 언어를 따른다
        Assert.Equal(0, s.SettingsVersion);
    }

    [Fact]
    public void Defaults_Library_NoFolders_NameTagsOn_NinetyPercent()
    {
        var s = new AppSettings();

        Assert.Equal("", s.LibraryFolders);
        Assert.True(s.UseNameTags);
        Assert.Equal(90, s.MinSharedPercent);   // 치울 작품의 쪽 가운데 남길 작품에 있어야 하는 비율 — 낮추면 더 많이 치워진다
        Assert.Contains("무검열", NameTags.Split(s.TagsUncensored));
        Assert.Contains("uncensored", NameTags.Split(s.TagsUncensored));
        Assert.Contains("번역완료", NameTags.Split(s.TagsTranslated));
        Assert.Contains("korean", NameTags.Split(s.TagsTranslated));
        Assert.Contains("미번역", NameTags.Split(s.TagsIgnore));
    }

    [Fact]
    public void Defaults_TagWords_DoNotLiftAnUntranslatedFolderName()
    {
        // 기본 낱말끼리 물리면 안 된다 — "미번역" 폴더가 번역본으로 올라가면 원본이 번역본을 이긴다
        var tags = NameTags.From(new AppSettings());

        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["미번역", "제목"]).Class);
        // "식자"(번역 낱말)가 든 "아직 안 한" 표시들: 원본이 번역본으로 올라가면 진짜 번역본과 같은 줄에 서서 그것을 밀어낼 수 있다
        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["[미식자] 제목"]).Class);
        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["제목 (식자 전)"]).Class);
        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["제목 식자전"]).Class);
        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["Title [Untranslated]"]).Class);
        Assert.Equal(BookClass.Translated, tags.Classify(BookClass.Raw, ["제목 [식자 완료]"]).Class);
        Assert.Equal(BookClass.Translated, tags.Classify(BookClass.Raw, ["번역완료", "제목"]).Class);
        Assert.Equal(BookClass.Uncensored, tags.Classify(BookClass.Raw, ["제목 [무검열]"]).Class);
    }

    [Fact]
    public void Defaults_ArtistMode_IsOffAndFolderNamesMatchTheLibrary()
    {
        // 작가 폴더 방식은 시험 중이라 기본 끔 — 끈 동안은 지금 동작이 그대로다
        var s = new AppSettings();

        Assert.False(s.UseArtistMode);
        Assert.True(s.CollectTrainingPairs);
        Assert.Equal("", s.ArtistRoots);
        Assert.Equal("미번역", s.ArtistRawNames);
        Assert.Equal("번역, 번역완, 번역완료", s.ArtistTranslatedNames);
        Assert.Equal("무검열, 무삭제, 무수정", s.ArtistUncensoredNames);
    }

    [Fact]
    public void Defaults_DeleteRemovedBooks_IsOff()
    {
        // 바로 지우기는 되살릴 수 없어 사용자가 켰을 때만
        Assert.False(new AppSettings().DeleteRemovedBooks);
    }

    [Fact]
    public void Defaults_CoverIcons_IsOff()
    {
        // 표지 아이콘은 시험 중이라 기본 끔 — 작가 폴더 방식과 둘 다 켜야 실제로 켜짐
        Assert.False(new AppSettings().UseCoverIcons);
        Assert.False(new AppSettings().CoverIconsOn);
        Assert.False(new AppSettings { UseCoverIcons = true }.CoverIconsOn);
        Assert.False(new AppSettings { UseArtistMode = true }.CoverIconsOn);
        Assert.True(new AppSettings { UseArtistMode = true, UseCoverIcons = true }.CoverIconsOn);
    }

    [Fact]
    public void Defaults_LanguageSort_IsOff_AndTheFolderNamesAreKorean()
    {
        // 언어로 나누기는 시험 중이라 기본 끔
        var s = new AppSettings();

        Assert.False(s.UseLanguageSort);
        Assert.Equal(("일본어", "중국어", "영어"), (s.LanguageJapaneseName, s.LanguageChineseName, s.LanguageEnglishName));
    }

    [Fact]
    public void Load_BlankLanguageFolderName_GoesBackToTheDefault()
    {
        using var t = new TempDir();
        var s = LoadJson(t, JsonSerializer.Serialize(new { LanguageJapaneseName = "  ", LanguageEnglishName = "English" }));

        Assert.Equal(("일본어", "중국어", "English"), (s.LanguageJapaneseName, s.LanguageChineseName, s.LanguageEnglishName));
    }

    [Fact]
    public void NameTagsFrom_SwitchedOff_UsesTheFolderClassOnly()
    {
        var tags = NameTags.From(new AppSettings { UseNameTags = false });

        Assert.Same(NameTags.None, tags);
        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["제목 [무검열] 번역완료"]).Class);
    }

    [Fact]
    public void CacheDir_SitsNextToTheSettingsFile()
    {
        // 설정 자리를 바꾸면(확인·시험) 캐시도 따라간다 — 사용자의 캐시를 건드리지 않는다
        using var t = new TempDir();
        var path = t.At("사본", "settings.json");

        var dir = SettingsTestHelpers.WithEnv("NEKOORG_SETTINGS", path, () => AppSettings.CacheDir);
        var usual = SettingsTestHelpers.WithEnv("NEKOORG_SETTINGS", null, () => AppSettings.CacheDir);

        Assert.Equal(t.At("사본", "cache"), dir);
        Assert.Equal(Path.Combine(AppSettings.DataDir, "cache"), usual);
    }

    // ── 읽기 ──

    [Theory]
    [InlineData("49", 50)]
    [InlineData("0", 50)]
    [InlineData("-5", 50)]
    [InlineData("50", 50)]
    [InlineData("75", 75)]
    [InlineData("100", 100)]
    [InlineData("101", 100)]
    [InlineData("1000", 100)]
    public void Load_MinSharedPercent_ClampedBetween50And100(string json, int expected)
    {
        using var t = new TempDir();

        var s = LoadJson(t, $"{{\"MinSharedPercent\": {json}}}");

        Assert.Equal(expected, s.MinSharedPercent);
    }

    [Fact]
    public void Load_LibraryFolders_DropsLinesItCannotTrust_AndTidiesTheRest()
    {
        using var t = new TempDir();

        var s = LoadJson(t, "{\"LibraryFolders\": \"Censored|D:\\\\a\\nraw|D:\\\\만화\\\\원본\\\\\\nUncensored|\\nTranslated|E:/번역\"}");

        Assert.Equal("Raw|D:\\만화\\원본\nTranslated|E:\\번역", s.LibraryFolders);
    }

    [Fact]
    public void Load_ArtistRoots_DropsBlankAndDuplicateLines_AndTidiesTheRest()
    {
        using var t = new TempDir();

        var s = LoadJson(t, JsonSerializer.Serialize(new { ArtistRoots = " D:/만화/ \n\nE:\\받은\\\nd:\\만화" }));

        Assert.Equal("D:\\만화\nE:\\받은", s.ArtistRoots);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaultsWithoutCreatingIt()
    {
        using var t = new TempDir();
        var path = t.At("아직 없는 설정.json");

        var s = LoadFrom(path);

        // 첫 실행은 기본값으로 시작하고, 읽기만으로는 파일을 만들지 않는다
        Assert.Empty(SettingsTestHelpers.Differences(new AppSettings(), s));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("설정 파일 아님")]
    [InlineData("{\"SettingsVersion\": \"많이\"}")]
    public void Load_CorruptFile_FallsBackToDefaults(string content)
    {
        using var t = new TempDir();

        var s = LoadJson(t, content);

        // 손상된 설정 때문에 앱이 켜지지 않는 일이 없게 — 통째로 기본값
        Assert.Empty(SettingsTestHelpers.Differences(new AppSettings(), s));
    }

    [Theory]
    [InlineData(nameof(AppSettings.Theme), "\"Purple\"", "Light")]
    [InlineData(nameof(AppSettings.Theme), "\"dark\"", "Light")]        // 대소문자까지 같아야 한다
    [InlineData(nameof(AppSettings.Theme), "null", "Light")]
    [InlineData(nameof(AppSettings.UiLanguage), "\"fr\"", "")]
    [InlineData(nameof(AppSettings.UiLanguage), "\"KO\"", "")]
    [InlineData(nameof(AppSettings.UiLanguage), "null", "")]
    public void Load_InvalidValue_FallsBackToDefault(string property, string json, string expected)
    {
        using var t = new TempDir();

        var s = LoadJson(t, $"{{\"{property}\": {json}}}");

        Assert.Equal(expected, Value(s, property));
    }

    [Theory]
    [InlineData(nameof(AppSettings.Theme), "Light")]
    [InlineData(nameof(AppSettings.Theme), "Dark")]
    [InlineData(nameof(AppSettings.UiLanguage), "")]
    [InlineData(nameof(AppSettings.UiLanguage), "ko")]
    [InlineData(nameof(AppSettings.UiLanguage), "en")]
    [InlineData(nameof(AppSettings.UiLanguage), "ja")]
    public void Load_DocumentedChoice_IsKept(string property, string choice)
    {
        using var t = new TempDir();

        var s = LoadJson(t, $"{{\"{property}\": \"{choice}\"}}");

        Assert.Equal(choice, Value(s, property));
    }

    [Fact]
    public void Load_NullStrings_NeverStayNull()
    {
        using var t = new TempDir();
        var json = "{" + string.Join(", ", SettingsTestHelpers.PersistedProperties.Where(p => p.PropertyType == typeof(string)).Select(p => $"\"{p.Name}\": null")) + "}";

        var s = LoadJson(t, json);

        // json의 null이 문자열 속성에 남으면 .Trim()·.Contains()에서 앱이 죽는다
        Assert.All(SettingsTestHelpers.PersistedProperties.Where(p => p.PropertyType == typeof(string)), p => Assert.NotNull(p.GetValue(s)));
    }

    [Fact]
    public void Load_ObsoleteKeys_IgnoredAndOtherValuesKept()
    {
        using var t = new TempDir();

        var s = LoadJson(t, "{\"없어진 칸\": 3, \"Theme\": \"Dark\", \"OldToggle\": true}");

        Assert.Equal("Dark", s.Theme);
    }

    // ── 저장 ──

    [Fact]
    public void SaveThenLoad_DefaultSettings_ComeBackUnchanged()
    {
        using var t = new TempDir();
        var path = t.At("settings.json");
        var d = new AppSettings();

        SaveTo(d, path);

        // 기본값이 Load의 유효값·범위 안에 있어야 한다 — 아니면 처음 저장한 설정이 다음 실행에서 다른 값으로 바뀐다
        Assert.Empty(SettingsTestHelpers.Differences(d, LoadFrom(path)));
    }

    [Fact]
    public void SaveThenLoad_EveryPersistedValue_RoundTrips()
    {
        using var t = new TempDir();
        var path = t.At("settings.json");
        var s = SettingsTestHelpers.NonDefaultSettings();
        // 전부 기본값과 다르게 채워야 '저장되지 않고 기본값으로 돌아온 속성'을 잡을 수 있다
        Assert.Equal(SettingsTestHelpers.PersistedProperties.Count, SettingsTestHelpers.Differences(new AppSettings(), s).Count);

        SaveTo(s, path);

        Assert.Empty(SettingsTestHelpers.Differences(s, LoadFrom(path)));
    }

    [Fact]
    public void Save_StampsTheCurrentSettingsVersion()
    {
        using var t = new TempDir();
        var path = t.At("settings.json");
        var s = new AppSettings();

        SaveTo(s, path);

        // 판은 저장할 때 찍는다 — 읽기(MigrateLegacy)는 찍지 않는다
        Assert.Equal(AppSettings.CurrentSettingsVersion, s.SettingsVersion);
        Assert.Equal(AppSettings.CurrentSettingsVersion, LoadFrom(path).SettingsVersion);
        File.WriteAllText(path, "{\"Theme\": \"Dark\"}");
        Assert.Equal(0, LoadFrom(path).SettingsVersion);
    }

    [Fact]
    public void Save_MissingFolders_CreatedBeforeWriting()
    {
        using var t = new TempDir();
        var path = t.At("설정 폴더", "하위 テスト", "settings copy.json");

        SaveTo(new AppSettings { Theme = "Dark" }, path);

        Assert.True(File.Exists(path));
        Assert.Equal("Dark", LoadFrom(path).Theme);
    }

    [Fact]
    public void Save_RelativeSettingsPath_WrittenUnderCurrentFolder()
    {
        using var t = new TempDir();
        var cwd = Environment.CurrentDirectory;
        Environment.CurrentDirectory = t.Root;
        try
        {
            // 폴더 없는 상대 파일 이름 — 경로의 폴더 부분이 빈 글이어도 저장이 던지지 않아야 한다
            SaveTo(new AppSettings { Theme = "Dark" }, "neko settings.json");

            Assert.True(File.Exists(t.At("neko settings.json")));
            Assert.Equal("Dark", LoadFrom("neko settings.json").Theme);
        }
        finally { Environment.CurrentDirectory = cwd; }
    }

    [Fact]
    public void Save_WritesHandEditableJsonWithoutComputedValues()
    {
        using var t = new TempDir();
        var path = t.At("settings.json");

        SaveTo(new AppSettings(), path);

        // 저장 키 = 저장 속성 — DataDir 같은 계산값은 적지 않는다
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(SettingsTestHelpers.PersistedProperties.Select(p => p.Name).Order(StringComparer.Ordinal),
                     doc.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Contains("\n", File.ReadAllText(path));   // 사람이 열어 고칠 수 있게 줄을 나눠 쓴다
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

    [Fact]
    public void Save_ReplacesTheFileInsteadOfRewritingItInPlace()
    {
        // 제자리 쓰기는 파일을 비운 뒤 채운다 — 그 사이에 앱이 꺼지면 잘린 설정이 남는다. 임시 파일에 다 쓴 뒤 바꿔치기하면 옛 파일은 끝까지 온전하다.
        // 바꿔치기인지는 하드 링크로 본다: 저장 전의 파일에 이름을 하나 더 걸어 두면, 제자리 쓰기는 그 이름으로도 새 내용이 읽히고 바꿔치기는 옛 내용이 그대로 읽힌다
        using var t = new TempDir();
        var path = t.At("settings.json");
        SaveTo(new AppSettings { Theme = "Light" }, path);
        var before = File.ReadAllText(path);
        var oldFile = t.At("저장 전의 파일");
        Assert.True(CreateHardLink(oldFile, path, IntPtr.Zero), "전제: 임시 폴더가 하드 링크를 지원한다(NTFS)");

        SaveTo(new AppSettings { Theme = "Dark" }, path);

        Assert.Equal(before, File.ReadAllText(oldFile));
        Assert.Equal("Dark", LoadFrom(path).Theme);
        Assert.DoesNotContain(Leftovers(t), f => f.EndsWith(".part", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ShallowClone_CopiesValuesAndStaysIndependent()
    {
        var original = SettingsTestHelpers.NonDefaultSettings();
        var snapshot = SettingsTestHelpers.NonDefaultSettings();   // 같은 규칙으로 만든 비교용 사본

        var clone = original.ShallowClone();

        Assert.NotSame(original, clone);
        Assert.Empty(SettingsTestHelpers.Differences(original, clone));
        // 작업은 사본으로 돈다 — 사본을 바꿔도 살아 있는 설정으로 새면 안 된다
        clone.Theme = "Light";
        clone.UiLanguage = "en";
        Assert.Empty(SettingsTestHelpers.Differences(snapshot, original));
    }

    // ── 설정을 못 읽을 때: 기본값으로 덮지 않는다 ──

    private static string[] Leftovers(TempDir t) => [.. Directory.GetFiles(t.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];

    [Fact]
    public void Load_ReadableFile_KeepsACopyAsBackup_AndReportsNoProblem()
    {
        using var t = new TempDir();
        var path = t.At("settings.json");
        SaveTo(new AppSettings { Theme = "Dark", UiLanguage = "ja" }, path);

        var s = LoadFrom(path);

        Assert.Equal("Dark", s.Theme);
        Assert.Null(AppSettings.LoadProblem);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(path + ".bak"));
    }

    [Theory]
    [InlineData("cut")]      // 쓰다 끊긴 파일
    [InlineData("empty")]    // 0바이트
    [InlineData("null")]     // 내용이 null 한 낱말
    public void Load_UnreadableFile_ComesBackFromTheBackup_AndTheBrokenFileIsKept(string how)
    {
        using var t = new TempDir();
        var path = t.At("settings.json");
        SaveTo(new AppSettings { Theme = "Dark", UiLanguage = "ja" }, path);
        LoadFrom(path);   // 읽힌 설정의 사본이 남는다
        var good = File.ReadAllText(path);
        var broken = how == "cut" ? good[..(good.Length / 2)] : how == "empty" ? "" : "null";
        File.WriteAllText(path, broken);

        var s = LoadFrom(path);

        Assert.Equal(("Dark", "ja"), (s.Theme, s.UiLanguage));
        Assert.NotNull(AppSettings.LoadProblem);
        Assert.Contains("백업", AppSettings.LoadProblem);
        var kept = Assert.Single(Directory.GetFiles(t.Root, "settings.json.broken-*"));
        Assert.Equal(broken, File.ReadAllText(kept));
        Assert.Contains(Path.GetFileName(kept), AppSettings.LoadProblem);   // 어디에 남겼는지 알려 준다
        Assert.Equal(good, File.ReadAllText(path + ".bak"));                // 못 읽은 파일이 백업을 덮지 않았다

        // 앱은 시작하면서 읽은 설정을 다시 저장한다 — 그 뒤에는 멀쩡한 파일이고, 다시 읽으면 문제가 없다
        SaveTo(s, path);
        Assert.Equal("Dark", LoadFrom(path).Theme);
        Assert.Null(AppSettings.LoadProblem);
    }

    [Fact]
    public void Load_UnreadableFileWithoutBackup_StartsFromDefaults_ButKeepsTheBrokenFile()
    {
        using var t = new TempDir();
        var path = t.At("settings.json");
        File.WriteAllText(path, "{ \"Theme\": \"Dark\", \"UiLanguage\": \"j");   // 백업이 생기기 전에 깨진 파일 — 손으로 고치면 되살릴 수 있는 내용이 들어 있다

        var s = LoadFrom(path);

        Assert.Equal(new AppSettings().Theme, s.Theme);
        Assert.NotNull(AppSettings.LoadProblem);
        Assert.Contains("기본값", AppSettings.LoadProblem);
        var kept = Assert.Single(Directory.GetFiles(t.Root, "settings.json.broken-*"));
        Assert.Contains("\"Dark\"", File.ReadAllText(kept));
        Assert.False(File.Exists(path + ".bak"));   // 깨진 파일을 백업으로 삼지 않는다
    }

    [Fact]
    public void Load_FileHeldByAnotherProgram_IsNotTreatedAsBroken_AndIsNeverOverwrittenInThatRun()
    {
        // 잠깐 못 읽은 것은 깨진 것이 아니다 — '깨짐'으로 다루면 백업(지난 세션을 시작할 때의 값)으로 되살린 뒤 앱이 시작하면서 저장해, 잠금이 풀린 멀쩡한 원본을 옛 값으로 덮는다.
        // 그 실행에서는 저장하지 않는다
        using var t = new TempDir();
        var path = t.At("settings.json");
        SaveTo(new AppSettings { UiLanguage = "ja" }, path);
        LoadFrom(path);                                         // 백업 = ja
        SaveTo(new AppSettings { UiLanguage = "en" }, path);    // 그 뒤에 바꾼 설정(백업에는 없다)
        var current = File.ReadAllBytes(path);

        AppSettings s;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            s = LoadFrom(path);

        Assert.Equal("ja", s.UiLanguage);                        // 이번 실행은 백업으로 돈다
        Assert.NotNull(AppSettings.LoadProblem);
        Assert.Contains("쥐고", AppSettings.LoadProblem);
        Assert.Empty(Directory.GetFiles(t.Root, "settings.json.broken-*"));
        SaveTo(s, path);                                         // 앱이 시작하면서 하는 저장
        Assert.Equal(current, File.ReadAllBytes(path));          // 원본은 그대로다

        Assert.Equal("en", LoadFrom(path).UiLanguage);           // 다음 실행(잠금이 풀림)은 원본을 읽고
        Assert.Null(AppSettings.LoadProblem);
        SaveTo(new AppSettings { UiLanguage = "ko" }, path);     // 저장도 다시 된다
        Assert.Equal("ko", LoadFrom(path).UiLanguage);
    }

    [Fact]
    public void Load_MissingFile_IsNotAProblem()
    {
        using var t = new TempDir();
        LoadFrom(t.At("settings.json"));
        Assert.Null(AppSettings.LoadProblem);
        Assert.Empty(Leftovers(t));
    }
}
