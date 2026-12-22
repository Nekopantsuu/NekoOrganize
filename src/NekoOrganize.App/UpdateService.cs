using System.Diagnostics;
using System.IO;
using Velopack;
using Velopack.Sources;

namespace NekoOrganize.App;

/// <summary>GitHub Releases에서 새 버전을 확인하고 적용함 (Velopack)</summary>
/// <remarks>적용 흐름: 재시작 감시자 → silent 적용 (NekoManga에서 검증된 패턴)</remarks>
public class UpdateService
{
    /// <summary>릴리스를 받는 GitHub 저장소</summary>
    public const string RepoUrl = "https://github.com/Nekopantsuu/NekoOrganize";
    private const string ExeName = "NekoOrganize";
    private const string StubName = "NekoOrganize.exe";

    private readonly UpdateManager _manager = new(new GithubSource(RepoUrl, null, false));

    /// <summary>설치형(Setup.exe)으로 깔렸는지 (업데이트는 설치형만 가능)</summary>
    public bool IsInstalled => _manager.IsInstalled;

    /// <summary>지금 앱의 버전 (세 자리)</summary>
    public string CurrentVersion =>
        typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <summary>새 버전이 있는지 확인함</summary>
    /// <returns>새 버전 정보 (없거나 설치형이 아니면 null)</returns>
    public async Task<UpdateInfo?> CheckAsync()
    {
        if (!_manager.IsInstalled) return null;
        return await _manager.CheckForUpdatesAsync();
    }

    /// <summary>새 버전을 받아 적용하고 앱을 재시작함</summary>
    /// <param name="info">CheckAsync가 돌려준 새 버전 정보</param>
    /// <param name="progress">다운로드 진행률 콜백 (0~100)</param>
    public async Task DownloadAndApplyAsync(UpdateInfo info, Action<int>? progress = null)
    {
        Log("DownloadUpdatesAsync 시작");   // loc:none
        await _manager.DownloadUpdatesAsync(info, progress);
        Log("다운로드 완료");   // loc:none

        StartRestartWatchdog(info.TargetFullRelease.Version.ToString());

        // ApplyUpdatesAndRestart가 Update.exe를 silent로 띄워 적용하고 앱을 종료·재시작함 (내부에서 Exit 처리)
        // WaitExitThenApplyUpdates + 수동 Exit는 1.x에서 적용이 시작되지 않아 쓰지 않음
        Log("ApplyUpdatesAndRestart 호출");   // loc:none
        _manager.ApplyUpdatesAndRestart(info.TargetFullRelease);
        Log("ApplyUpdatesAndRestart 반환(비정상 — 보통 여기 도달 전 종료)");   // loc:none
    }

    /// <summary>update.log에 한 줄 덧붙임 (실패는 무시)</summary>
    private static void Log(string msg)
    {
        try
        {
            var path = Path.Combine(NekoOrganize.Core.AppSettings.DataDir, "update.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}{Environment.NewLine}");
        }
        catch { }
    }

    /// <summary>외부 cmd 감시자를 띄워, 새 버전 적용 후 앱이 안 떠 있으면 대신 실행함</summary>
    /// <param name="targetVersion">적용할 버전</param>
    /// <remarks>Update.exe의 자동 재시작이 "액세스 거부"로 실패하는 환경 대비 (velopack#198)</remarks>
    private static void StartRestartWatchdog(string targetVersion)
    {
        try
        {
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
            var stub = Path.Combine(root, StubName);
            var sqVersion = Path.Combine(root, "current", "sq.version");
            if (!File.Exists(stub)) return;   // 실행 파일이 없으면 감시자 생략

            // timeout은 콘솔 없는 환경에서 실패할 수 있어 ping으로 대기
            // find/findstr는 PATH에서 GNU find가 앞설 수 있어 절대경로로 고정
            var script = Path.Combine(Path.GetTempPath(), "NekoOrganize-restart.cmd");
            // 경로는 환경변수(NEKOORG_SQ·NEKOORG_STUB)로 넘기고 배치 파일은 ASCII로만 씀
            // (cmd가 배치 파일을 OEM 코드 페이지로 읽어 한글 경로가 깨짐, chcp 65001은 뒤 줄이 어긋나 못 씀)
            // 교체 직후 백신이 새 실행 파일을 막을 수 있어 앱이 뜰 때까지 10초마다 최대 6분간 다시 띄움 (둘째 for)
            File.WriteAllText(script, $"""
                @echo off
                set "sys=%SystemRoot%\System32"
                for /l %%i in (1,1,60) do (
                  "%sys%\findstr.exe" /c:"<version>{targetVersion}" "%NEKOORG_SQ%" >nul 2>&1 && goto applied
                  "%sys%\ping.exe" -n 2 127.0.0.1 >nul
                )
                :applied
                "%sys%\ping.exe" -n 5 127.0.0.1 >nul
                for /l %%j in (1,1,36) do (
                  "%sys%\tasklist.exe" /fi "imagename eq {ExeName}.exe" | "%sys%\find.exe" /i "{ExeName}.exe" >nul && goto end
                  start "" "%NEKOORG_STUB%"
                  "%sys%\ping.exe" -n 11 127.0.0.1 >nul
                )
                :end
                """.ReplaceLineEndings("\r\n"), System.Text.Encoding.ASCII);   // 소스의 줄 끝이 LF여도 배치 파일은 CRLF로 (LF뿐이면 cmd가 goto 표지를 놓칠 수 있음)
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{script}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                Environment = { ["NEKOORG_SQ"] = sqVersion, ["NEKOORG_STUB"] = stub },
                // 앱의 CWD(current)를 물려받으면 감시자가 폴더를 잠가 Update.exe의 교체를 막음 → 반드시 앱 폴더 밖으로
                WorkingDirectory = Path.GetTempPath(),
            });
        }
        catch { /* 감시자 실패는 무시 (Velopack 재시작 경로는 그대로 시도됨) */ }
    }
}
