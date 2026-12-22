using System.Text.Json;
using System.Text.Json.Serialization;

namespace NekoOrganize.Core;

/// <summary>앱 전체 설정. %AppData%\NekoOrganize\settings.json에 저장됨</summary>
public class AppSettings
{
    // ── 라이브러리 ────────────────────────────────────────────
    /// <summary>라이브러리 폴더와 그 분류. 한 줄에 하나 "분류코드|경로" (LibraryFolder.Parse)</summary>
    /// <remarks>분류코드: UncensoredTranslated | Uncensored | Translated | Raw. 모르는 코드·빈 경로 줄은 읽을 때 버림</remarks>
    public string LibraryFolders { get; set; } = "";
    /// <summary>폴더 이름의 낱말로 분류를 덧붙임 (폴더에 지정한 분류가 기본, 낱말은 성질을 켜기만 함)</summary>
    public bool UseNameTags { get; set; } = true;
    /// <summary>무검열 낱말 (쉼표로 가름, 대소문자 무시)</summary>
    public string TagsUncensored { get; set; } = "무검열, 무수정, 노모자이크, uncensored, decensored, 無修正";   // loc:none
    /// <summary>번역 낱말 (쉼표로 가름, 대소문자 무시)</summary>
    public string TagsTranslated { get; set; } = "번역완료, 번역본, 한글, 한국어, korean, 식자";   // loc:none
    /// <summary>이름에서 먼저 지우는 낱말 ("미번역"의 "번역", "미식자"의 "식자"에 안 걸리게)</summary>
    public string TagsIgnore { get; set; } = "미번역, 미식자, 식자 전, 식자전, untranslated";   // loc:none

    // ── 작가 폴더 방식 (시험 중) ──────────────────────────────
    /// <summary>작가 폴더 방식을 씀 (시험 중). 끄면 라이브러리 폴더 방식 그대로</summary>
    public bool UseArtistMode { get; set; } = false;
    /// <summary>작가 폴더들이 든 모음 폴더. 한 줄에 하나 (ArtistLibrary.ParseRoots)</summary>
    public string ArtistRoots { get; set; } = "";
    /// <summary>미번역 판 폴더의 이름 (쉼표로 가름, 대소문자 무시)</summary>
    public string ArtistRawNames { get; set; } = "미번역";   // loc:none
    /// <summary>번역 판 폴더의 이름 (쉼표로 가름, 대소문자 무시)</summary>
    public string ArtistTranslatedNames { get; set; } = "번역, 번역완, 번역완료";   // loc:none
    /// <summary>무검열 판 폴더의 이름 (쉼표로 가름, 대소문자 무시)</summary>
    public string ArtistUncensoredNames { get; set; } = "무검열, 무삭제, 무수정";   // loc:none
    /// <summary>무검열·검열 짝을 학습 폴더에 모음 (작가 폴더 방식 안에서만. 끄면 그 판들은 중복 폴더로 감)</summary>
    public bool CollectTrainingPairs { get; set; } = true;

    // ── 언어로 나누기 (시험 중) ──────────────────────────────
    /// <summary>언어로 나누기를 씀 (시험 중). 모음 폴더와 판 폴더 이름은 작가 폴더 방식의 칸을 같이 씀</summary>
    public bool UseLanguageSort { get; set; } = false;
    /// <summary>언어로 나누기가 실제로 켜졌는지 (모음 폴더 카드가 작가 폴더 방식에서만 나오므로 그 방식 안에서만 씀)</summary>
    [JsonIgnore]
    public bool LanguageSortOn => UseArtistMode && UseLanguageSort;
    /// <summary>미번역 아래 일본어 작품 폴더의 이름</summary>
    public string LanguageJapaneseName { get; set; } = "일본어";   // loc:none
    /// <summary>미번역 아래 중국어 작품 폴더의 이름</summary>
    public string LanguageChineseName { get; set; } = "중국어";   // loc:none
    /// <summary>미번역 아래 영어 작품 폴더의 이름</summary>
    public string LanguageEnglishName { get; set; } = "영어";   // loc:none

    // ── 시리즈 합치기 (시험 중) ──────────────────────────────
    /// <summary>시리즈 합치기를 씀 (시험 중). 모음 폴더와 판 폴더 이름은 작가 폴더 방식의 칸을 같이 씀</summary>
    public bool UseSeriesMerge { get; set; } = false;
    /// <summary>시리즈 합치기가 실제로 켜졌는지 (작가 폴더 방식 안에서만 씀)</summary>
    [JsonIgnore]
    public bool SeriesMergeOn => UseArtistMode && UseSeriesMerge;

    // ── 표지 아이콘 (시험 중) ──────────────────────────────
    /// <summary>완료 작품 폴더에 표지 아이콘을 입힘 (시험 중). 모음 폴더와 판 폴더 이름은 작가 폴더 방식의 칸을 같이 씀</summary>
    public bool UseCoverIcons { get; set; } = false;
    /// <summary>표지 아이콘이 실제로 켜졌는지 (작가 폴더 방식 안에서만 씀)</summary>
    [JsonIgnore]
    public bool CoverIconsOn => UseArtistMode && UseCoverIcons;

    // ── 정리 ──────────────────────────────────────────────────
    /// <summary>[중복 정리]가 치운 작품을 보관 폴더에 두지 않고 바로 영구 삭제함 (기존 방식에서만. 되살릴 수 없어 기본 끔)</summary>
    public bool DeleteRemovedBooks { get; set; } = false;

    // ── 판정 ──────────────────────────────────────────────────
    /// <summary>치울 작품의 쪽 가운데 남길 작품에 있어야 하는 비율 (%, 50~100)</summary>
    /// <remarks>낮추면 더 많이 치워짐. 식자 크레딧·광고처럼 한쪽에만 있는 쪽을 봐주는 여유</remarks>
    public int MinSharedPercent { get; set; } = 90;

    // ── 화면 ──────────────────────────────────────────────────
    /// <summary>테마: "Light"(기본, 종이 흰색) | "Dark"(반전)</summary>
    public string Theme { get; set; } = "Light";
    /// <summary>화면 언어: ""(안 고름 → Windows 화면 언어) | "ko" | "en" | "ja"</summary>
    public string UiLanguage { get; set; } = "";

    // ── 저장/로드 ──────────────────────────────────────────────
    /// <summary>이 파일을 저장한 앱의 설정 판. 0 = 아직 저장하지 않은 새 설정</summary>
    /// <remarks>Save가 CurrentSettingsVersion으로 찍음. 기본값이 바뀐 칸은 어느 판이 저장했는지로 옛 기본값과 고른 값을 가름 (MigrateLegacy)</remarks>
    public int SettingsVersion { get; set; } = 0;

    /// <summary>지금 앱의 설정 판. 기본값을 바꾸고 옛 파일의 값을 옮겨야 할 때 1 올리고 MigrateLegacy에 그 판의 규칙을 더함</summary>
    public const int CurrentSettingsVersion = 1;

    /// <summary>앱 자료 폴더 (%AppData%\NekoOrganize — 설정·캐시·모델·오류 기록)</summary>
    [JsonIgnore]
    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NekoOrganize");

    /// <summary>설정 파일 경로 (없으면 %AppData%\NekoOrganize\settings.json)</summary>
    /// <remarks>환경변수 NEKOORG_SETTINGS로 바꿀 수 있음 (시험·확인이 사용자 설정을 안 건드리게)</remarks>
    private static string SettingsPath =>
        Environment.GetEnvironmentVariable("NEKOORG_SETTINGS") is { Length: > 0 } ov ? ov : Path.Combine(DataDir, "settings.json");

    /// <summary>지문 캐시 폴더 (설정 파일 옆의 cache)</summary>
    /// <remarks>설정 자리를 바꾸면 따라감 (확인·시험이 사용자의 캐시를 안 건드림)</remarks>
    [JsonIgnore]
    public static string CacheDir =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(SettingsPath)) ?? DataDir, "cache");

    /// <summary>받은 모델 파일을 두는 폴더 (늘 앱 자료 폴더 아래 — 수백 MB라 설정 사본으로 돌 때도 같은 것을 씀. 사용자 자료가 아님)</summary>
    public static string ModelsDir => Path.Combine(DataDir, "models");   // loc:none

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>얕은 복사 (문자열·숫자뿐이라 충분)</summary>
    /// <returns>복사본</returns>
    /// <remarks>작업은 시작할 때의 사본으로 돎 (도는 중에 바꾼 설정은 다음 작업부터)</remarks>
    public AppSettings ShallowClone() => (AppSettings)MemberwiseClone();

    /// <summary>마지막 Load가 설정 파일을 못 읽었을 때의 처리 내용. 문제가 없었으면 null</summary>
    /// <remarks>백업에서 되살렸는지·기본값으로 시작했는지·못 읽은 파일을 어디 남겼는지를 담음. 앱이 시작하면서 한 번 알림 (App.OnStartup)</remarks>
    public static string? LoadProblem { get; private set; }

    /// <summary>설정을 읽음. 파일이 없으면(첫 실행) 기본값</summary>
    /// <returns>설정</returns>
    /// <remarks>
    /// 읽히면 사본을 settings.json.bak으로 남김
    /// 있는데 못 읽으면(쓰다 끊김·0바이트·깨진 JSON) 그 파일을 settings.json.broken-&lt;시각&gt;으로 남기고 백업에서 되살림
    /// 백업도 없으면 기본값으로 시작 (LoadProblem에 기록)
    /// 못 읽은 설정을 말없이 기본값으로 치면 그 기본값이 저장돼 라이브러리 폴더 목록이 백업 없이 사라짐
    /// </remarks>
    public static AppSettings Load()
    {
        LoadProblem = null;
        _saveBlocked = false;
        var path = SettingsPath;
        if (!File.Exists(path)) return new AppSettings();
        if (TryRead(path, out bool locked) is { } s)
        {
            try { File.Copy(path, path + ".bak", overwrite: true); } catch { }   // 사본을 못 남겨도 설정은 읽힘
            return s;
        }
        if (locked)
        {
            // 다른 프로그램이 끝내 쥐고 있어 못 읽음 (깨진 게 아님). 백업(없으면 기본값)으로 이번 실행만 돌고 저장 안 함
            // 저장하면 잠금이 풀린 멀쩡한 원본을 시작할 때의 값으로 덮음
            _saveBlocked = true;
            var fromBackup = TryRead(path + ".bak", out _);
            // 경우마다 온 문장으로 적음 (가운데 낱말만 갈아 끼우면 다른 언어로 못 옮김)
            LoadProblem = fromBackup != null
                ? Loc.T("설정 파일을 다른 프로그램이 쥐고 있어 읽지 못했다냥 — 이번 실행은 백업 설정으로 돈다냥. 바꾼 설정은 저장되지 않으니 앱을 다시 켜 줘냥.")
                : Loc.T("설정 파일을 다른 프로그램이 쥐고 있어 읽지 못했다냥 — 이번 실행은 기본값으로 돈다냥. 바꾼 설정은 저장되지 않으니 앱을 다시 켜 줘냥.");
            return fromBackup ?? new AppSettings();
        }
        string? kept = $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
        try { File.Copy(path, kept, overwrite: true); } catch { kept = null; }
        var where = kept != null ? Loc.F($"\n읽지 못한 파일은 {Path.GetFileName(kept)} 이름으로 같은 폴더({Path.GetDirectoryName(Path.GetFullPath(kept))})에 남겨 두었다냥.") : "";
        if (TryRead(path + ".bak", out _) is { } restored)
        {
            LoadProblem = Loc.T("설정 파일을 읽지 못해 백업 설정으로 되살렸다냥 — 마지막에 바꾼 설정은 빠졌을 수 있다냥.") + where;
            return restored;
        }
        LoadProblem = Loc.T("설정 파일을 읽지 못해 기본값으로 시작한다냥 — 라이브러리 폴더를 다시 넣어 줘냥.") + where;
        return new AppSettings();
    }

    /// <summary>설정 파일을 잠겨서 못 읽은 실행 (Save가 아무것도 안 씀. Load가 켜고 끔)</summary>
    private static bool _saveBlocked;

    /// <summary>설정 파일 하나를 읽음</summary>
    /// <param name="locked">끝내 잠겨 있어 못 읽었으면 true (깨진 것과 가름)</param>
    /// <returns>설정. 없거나 못 읽으면 null</returns>
    /// <remarks>다른 프로그램이 잠깐 쥐고 있으면(백신 검사·동기화) 두 번까지 기다렸다 다시 읽음</remarks>
    private static AppSettings? TryRead(string path, out bool locked)
    {
        locked = false;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOpts);
                if (s == null) return null;   // 내용이 null 한 낱말이면 설정이 아님
                s.MigrateLegacy();
                return s;
            }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
            {
                // 공유 위반·잠금 위반이면 잠깐 쉬고 다시 읽음
                if (attempt >= 2) { locked = true; return null; }
                Thread.Sleep(300);
            }
            catch { return null; }
        }
    }

    /// <summary>읽은 값을 유효값·범위로 맞춤 (손으로 고친 json·옛 판의 값 대비)</summary>
    /// <remarks>판(SettingsVersion)은 여기서 안 찍음 (Save가 찍음)</remarks>
    private void MigrateLegacy()
    {
        // json에 "…": null이 들어오면 문자열 속성이 null이 돼 .Trim/.Contains에서 앱이 죽음 → 전부 ""로
        // 인스턴스 속성만 훑음 (플래그 없이 훑으면 정적 속성 LoadProblem까지 ""로 바뀜)
        foreach (var p in GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                     .Where(p => p.PropertyType == typeof(string) && p.CanWrite && p.GetIndexParameters().Length == 0))
            if (p.GetValue(this) == null) p.SetValue(this, "");
        LibraryFolders = Library.LibraryFolder.Format(Library.LibraryFolder.Parse(LibraryFolders));   // 못 믿을 줄은 버리고 경로를 다듬음
        ArtistRoots = Library.ArtistLibrary.FormatRoots(Library.ArtistLibrary.ParseRoots(ArtistRoots));   // 경로를 다듬고 빈 줄·겹친 줄은 버림
        // 빈 언어 폴더 이름은 기본 이름으로 (겹침·못 쓰는 글자는 러너와 설정 창이 막음)
        if (LanguageJapaneseName.Trim().Length == 0) LanguageJapaneseName = Library.LanguageNames.Default.Japanese;
        if (LanguageChineseName.Trim().Length == 0) LanguageChineseName = Library.LanguageNames.Default.Chinese;
        if (LanguageEnglishName.Trim().Length == 0) LanguageEnglishName = Library.LanguageNames.Default.English;
        MinSharedPercent = Math.Clamp(MinSharedPercent, 50, 100);
        if (Theme is not ("Light" or "Dark")) Theme = "Light";
        if (UiLanguage is not ("ko" or "en" or "ja")) UiLanguage = "";   // 모르는 값 = 안 고름 (Windows 언어를 따름)
    }

    /// <summary>설정을 저장함 (임시 파일에 다 쓴 뒤 바꿔치기. ImgIo.WriteAllTextAtomic)</summary>
    /// <remarks>제자리 쓰기는 앱이 중간에 꺼지면 잘린 설정이 남아 다음 실행이 못 읽음. 쓰기 전에 SettingsVersion을 이 앱의 판으로 찍음</remarks>
    public void Save()
    {
        if (_saveBlocked) return;   // 잠겨서 못 읽은 실행이면 저장 안 함 (지금 쓰면 멀쩡한 원본을 덮음)
        SettingsVersion = CurrentSettingsVersion;
        // NEKOORG_SETTINGS가 폴더 없는 상대 파일명이면 폴더 부분이 "" → 전체 경로로 푼 뒤 씀 (폴더는 쓰는 쪽이 만듦)
        ImgIo.WriteAllTextAtomic(Path.GetFullPath(SettingsPath), JsonSerializer.Serialize(this, JsonOpts));
    }
}
