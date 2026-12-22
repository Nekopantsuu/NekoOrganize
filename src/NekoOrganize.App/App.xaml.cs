using System.IO;
using System.Windows;
using NekoOrganize.Core;

namespace NekoOrganize.App;

/// <summary>앱 시작점 (설정·테마 적용, 창 띄우기, 미처리 예외 기록)</summary>
public partial class App : Application
{
    /// <summary>앱 전체가 같이 보는 살아 있는 설정 (작업은 이것의 사본으로 돎)</summary>
    public static AppSettings Settings { get; private set; } = null!;

    /// <summary>--demo-settings: 설정 창만 띄움 (UI 확인용)</summary>
    public bool DemoSettings { get; set; }

    /// <summary>--demo-find: 메인 창이 뜨자마자 [중복 찾기]를 누른 것처럼 돎 (UI 확인용)</summary>
    public bool DemoFind { get; set; }

    // 처리 안 된 예외: 기록하고 알린 뒤 창은 살림 (긴 작업이 단추 하나의 오류로 죽지 않게)
    // 연달아 터지면 붙잡지 않고 끝냄
    /// <summary>처리 안 된 예외와 작업 중 오류(LogCrash)를 적는 파일</summary>
    internal static string CrashLogPath => Path.Combine(AppSettings.DataDir, "crash.log");
    private static readonly object CrashLock = new();
    private bool _crashDialogOpen;
    private readonly Queue<DateTime> _recentCrashes = new();   // 최근 예외 시각 (폭주 감지용)

    /// <summary>예외를 crash.log에 덧붙임 (기록 실패는 무시)</summary>
    /// <param name="where">난 곳 (기록 머리글)</param>
    /// <param name="ex">예외 (null이면 머리글만)</param>
    internal static void LogCrash(string where, Exception? ex)
    {
        try
        {
            lock (CrashLock)
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                var path = CrashLogPath;
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".old", overwrite: true);   // 1MB 넘으면 .old로 넘김 (무한 증가 방지)
                var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?";
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{version} {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch { }
    }

    /// <summary>미처리 예외(화면·백그라운드·치명적) 처리기를 걸음</summary>
    private void HookUnhandledExceptions()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            LogCrash("화면", e.Exception);   // loc:none
            var now = DateTime.UtcNow;
            _recentCrashes.Enqueue(now);
            while (_recentCrashes.Count > 0 && now - _recentCrashes.Peek() > TimeSpan.FromSeconds(10)) _recentCrashes.Dequeue();
            if (_recentCrashes.Count >= 5)
            {
                // 10초에 5번 이상이면 스스로 끝냄 (알림 창의 catch가 예외를 먹어 안 끝날 수 있음)
                LogCrash("연달아 터져 앱을 끝냅니다", null);   // loc:none
                Environment.Exit(1);
            }
            e.Handled = true;
            if (_crashDialogOpen) return;            // 알림 창이 떠 있는 동안은 기록만
            _crashDialogOpen = true;
            try
            {
                MessageBox.Show(
                    Loc.T("예상 못 한 오류가 났다냥 — 방금 동작은 끝나지 않았을 수 있다냥. 도는 작업은 계속된다냥.\n\n") +
                    Loc.F($"{e.Exception.GetType().Name}: {e.Exception.Message}\n\n자세한 기록: {CrashLogPath}"),
                    "NekoOrganize", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch { }
            finally { _crashDialogOpen = false; }
            // 보이는 창이 없으면(시작 도중) 끝냄 (창 없는 프로세스 방지)
            if (!Windows.OfType<Window>().Any(w => w.IsVisible)) Shutdown(1);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { LogCrash("백그라운드 작업", e.Exception); e.SetObserved(); };   // loc:none
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("치명적", e.ExceptionObject as Exception);   // loc:none
    }

    /// <summary>앱 시작: 설정·언어·테마를 정하고 실행 옵션에 맞는 창을 띄움</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        HookUnhandledExceptions();

        // 화면 언어: 설정을 읽기 전엔 Windows 언어, 읽은 뒤엔 고른 언어
        // 창 생성자가 XAML 글을 바꾸므로(UiText) 창보다 먼저 정함
        var windowsLanguage = System.Globalization.CultureInfo.CurrentUICulture;
        Loc.SetLanguage(Loc.Resolve(null, windowsLanguage));
        Settings = AppSettings.Load();
        Loc.SetLanguage(Loc.Resolve(Settings.UiLanguage, windowsLanguage));
        UiText.Init();
        // 설정을 못 읽었으면 알림 (백업 복원·기본값 시작, 못 읽은 파일 위치 포함)
        if (AppSettings.LoadProblem is { } settingsProblem)
            MessageBox.Show(settingsProblem, Loc.T("NekoOrganize 설정"), MessageBoxButton.OK, MessageBoxImage.Warning);

        // 테마는 창이 뜨기 전에 적용해야 함
        AppTheme.Apply(Settings.Theme);
        MangaTextures.Refresh();   // 격자·망점 타일 (테마 색 반영)

        // 로고는 스냅샷 브러시로 그림 (라이브 브러시면 Window.Icon이 얼어 테마 전환 때 크래시)
        AppTheme.RefreshLogo();

        // 시작 때마다 설정을 다시 저장함 (시험 실행은 NEKOORG_SETTINGS 사본으로)
        try { Settings.Save(); }
        catch (Exception ex) { LogCrash("시작할 때 설정 저장", ex); }   // 못 써도(잠김·디스크 가득) 앱은 뜸 · loc:none

        if (DemoSettings)
        {
            new SettingsWindow().Show();
            return;
        }

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }
}
