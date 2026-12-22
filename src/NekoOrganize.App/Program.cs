using System.IO;
using NekoOrganize.Core;
using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using Velopack;

namespace NekoOrganize.App;

/// <summary>프로세스 진입점 (진단·UI 확인용 실행 인자 처리, 없으면 앱 시작)</summary>
public static class Program
{
    /// <summary>진단 인자(--run 등)면 창 없이 돌고 끝내고, 아니면 App을 띄움</summary>
    /// <param name="args">실행 인자</param>
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack 설치/업데이트 훅: 앱 시작 최우선으로 실행해야 함
        // 바로가기는 패커의 --shortcuts Desktop,StartMenuRoot 설정으로 자동 생성됨
        VelopackApp.Build().Run();

        // 찾기를 창 없이 돌림 (E2E 확인용): NekoOrganize.exe --run <분류코드>=<폴더> … [--apply]
        // 지금 settings.json 그대로 돌리고 진행·계획을 <첫 폴더>.runlog.txt에 남김. --apply면 정리까지 함
        var runIdx = Array.IndexOf(args, "--run");
        if (runIdx >= 0 && runIdx + 1 < args.Length)
        {
            RunHeadless(args.Skip(runIdx + 1).TakeWhile(a => !a.StartsWith("--")).ToList(), apply: args.Contains("--apply"));
            return;
        }

        // 작가 폴더 방식의 찾기를 창 없이 돌림: NekoOrganize.exe --run-artist <모음 폴더> … [--apply]
        // 지금 settings.json에 작가 폴더 방식을 켜고 모음 폴더만 인자로 바꿔 돌림 (저장 안 함). 로그는 <첫 모음 폴더>.runlog.txt
        var artistIdx = Array.IndexOf(args, "--run-artist");
        if (artistIdx >= 0 && artistIdx + 1 < args.Length)
        {
            RunArtistHeadless(args.Skip(artistIdx + 1).TakeWhile(a => !a.StartsWith("--")).ToList(), apply: args.Contains("--apply"));
            return;
        }

        // 언어로 나누기의 찾기를 창 없이 돌림: NekoOrganize.exe --run-language <모음 폴더> … [--get-models] [--apply]
        // 로그는 <첫 모음 폴더>.runlog.txt — 작품마다 문자별 글자 수·판정·걸린 시간. --get-models면 없는 모델을 받음. --apply면 확실한 줄을 묻지 않고 옮김
        // 시리즈 합치기의 찾기를 창 없이 돌림: NekoOrganize.exe --run-series <모음 폴더> … [--undo] [--apply]
        // 로그는 <첫 모음 폴더>.runlog.txt. --apply면 걸리는 것이 없는 시리즈를 묻지 않고 합침, --undo --apply면 합치지 않고 풀 수 있는 합친 시리즈를 묻지 않고 풂
        var seriesIdx = Array.IndexOf(args, "--run-series");
        if (seriesIdx >= 0)
        {
            RunSeriesHeadless(args.Skip(seriesIdx + 1).TakeWhile(a => !a.StartsWith("--")).ToList(), apply: args.Contains("--apply"), undo: args.Contains("--undo"));
            return;
        }
        // 완료 표지 아이콘의 찾기를 창 없이 돌림: NekoOrganize.exe --run-covers <모음 폴더> … [--revert] [--apply]
        // 로그는 <첫 모음 폴더>.runlog.txt. --apply면 확인 필요가 아닌 줄에 표지를 묻지 않고 입히고, --revert --apply면 걷을 수 있는 줄을 묻지 않고 걷음
        var coversIdx = Array.IndexOf(args, "--run-covers");
        if (coversIdx >= 0)
        {
            RunCoversHeadless(args.Skip(coversIdx + 1).TakeWhile(a => !a.StartsWith("--")).ToList(), apply: args.Contains("--apply"), revert: args.Contains("--revert"));
            return;
        }
        var languageIdx = Array.IndexOf(args, "--run-language");
        if (languageIdx >= 0 && languageIdx + 1 < args.Length)
        {
            RunLanguageHeadless(args.Skip(languageIdx + 1).TakeWhile(a => !a.StartsWith("--")).ToList(), getModels: args.Contains("--get-models"), apply: args.Contains("--apply"));
            return;
        }

        // 두 작품 폴더를 쪽 단위로 견줌 (같은 작품인데 안 묶인 까닭을 수치로 봄): NekoOrganize.exe --compare <폴더 A> <폴더 B>
        // 결과는 <폴더 A>.compare.txt — 쪽 이름과 거리만 적음 (그림은 어디에도 내보내지 않음)
        var compareIdx = Array.IndexOf(args, "--compare");
        if (compareIdx >= 0 && compareIdx + 2 < args.Length)
        {
            Compare(Path.GetFullPath(args[compareIdx + 1]), Path.GetFullPath(args[compareIdx + 2]));
            return;
        }

        // 앱 아이콘 다시 만들기: NekoOrganize.exe --render-logo <app.ico 경로>
        var logoIdx = Array.IndexOf(args, "--render-logo");
        if (logoIdx >= 0 && logoIdx + 1 < args.Length)
        {
            LogoArt.WriteIco(args[logoIdx + 1]);
            return;
        }

        // UI 확인용 진입점 (시작할 때 설정을 다시 저장하니 NEKOORG_SETTINGS 사본으로 띄울 것)
        //   --demo-settings   설정 창만 띄움
        //   --demo-find       메인 창이 뜨자마자 [중복 찾기]를 누른 것처럼 돎
        var app = new App
        {
            DemoSettings = args.Contains("--demo-settings"),
            DemoFind = args.Contains("--demo-find"),
        };
        app.InitializeComponent();
        app.Run();
    }

    /// <summary>창 없는 진입점의 로그를 열고 본문을 돌림 — 줄마다 [mm:ss] 머리, 끝나면 RUN OK, 예외면 RUN FAIL과 그 내용</summary>
    /// <param name="firstPath">로그를 옆에 둘 첫 폴더 (null이면 현재 폴더의 nekoorganize)</param>
    /// <param name="body">로그에 한 줄 쓰는 함수를 받아 일을 함 (여러 스레드에서 불러도 됨)</param>
    private static void RunLogged(string? firstPath, Action<Action<string>> body)
    {
        var logPath = (firstPath ?? Path.GetFullPath("nekoorganize")) + ".runlog.txt";
        using var log = new StreamWriter(logPath, false, System.Text.Encoding.UTF8) { AutoFlush = true };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Line(string text) { lock (log) log.WriteLine($"[{sw.Elapsed:mm\\:ss}] {text}"); }
        try
        {
            body(Line);
            Line("RUN OK");
        }
        catch (Exception ex) { Line($"RUN FAIL: {ex}"); }
    }

    /// <summary>창 없이 찾기(와 정리)를 돌리고 로그를 남김</summary>
    /// <param name="folderArgs">"분류코드=폴더" 인자들</param>
    /// <param name="apply">true면 찾은 계획대로 보관 폴더로 옮김</param>
    private static void RunHeadless(List<string> folderArgs, bool apply)
    {
        var folders = new List<LibraryFolder>();
        var bad = new List<string>();
        foreach (var arg in folderArgs)
        {
            int eq = arg.IndexOf('=');
            if (eq > 0 && BookClasses.TryParse(arg[..eq], out var c) && LibraryFolder.Normalize(arg[(eq + 1)..]) is { Length: > 0 } path)
                folders.Add(new LibraryFolder(c, Path.GetFullPath(path)));
            else bad.Add(arg);
        }
        RunLogged(folders.Count > 0 ? folders[0].Path : null, Line =>
        {
            if (bad.Count > 0 || folders.Count == 0)
                throw new ArgumentException("인자는 <분류코드>=<폴더> 꼴로 준다 (UncensoredTranslated|Uncensored|Translated|Raw): " + string.Join(" ", bad));
            var settings = AppSettings.Load();
            settings.LibraryFolders = LibraryFolder.Format(folders);   // 인자의 폴더로 돎 (저장하지 않음). 계획의 바탕이 정리할 때의 설정과 같아야 함
            using var runner = new PipelineRunner(settings);
            // 맞대 본 쌍을 전부 적음 (문턱을 실제 원고로 맞출 때 봄: 짝 수·거리·이웃 거리)
            runner.PairCompared = (x, y, m) =>
                Line($"PAIR {x.Path} ({x.Pages.Count}p) -> {y.Path} ({y.Pages.Count}p) | matched {m.Matched} pictures {m.Pictures} evidence {m.Evidence} dist {m.DiffRate:0.000} neighbour {m.NeighbourRate:0.000}");
            string last = "";
            var progress = new SyncProgress(p =>
            {
                var text = p.Item != null
                    ? $"{p.Phase} | {p.Item} | {p.Stage}" + (p.Error != null ? $" | ERR: {p.Error}" : "") + (p.Warning != null ? $" | WARN: {p.Warning}" : "")
                    : $"{p.Phase} | {p.Stage}";
                if (text != last) Line(last = text);
            });
            var plan = runner.RunAsync(progress, CancellationToken.None).GetAwaiter().GetResult();
            Line($"BOOKS {plan.BookCount} | GROUPS {plan.Groups.Count} | REMOVE {plan.Removals.Count()} | SKIPPED {plan.Skipped.Count} | PROBLEMS {runner.Problems.Count}");
            for (int g = 0; g < plan.Groups.Count; g++)
                foreach (var item in plan.Groups[g].Items)
                {
                    var why = item.Keeper == null ? "" : $" <- {item.Keeper.Path} | matched {item.Match!.Matched}/{item.Book.Pages.Count} dist {item.Match.DiffRate:0.000} neighbour {item.Match.NeighbourRate:0.000}";
                    Line($"GROUP {g + 1} | {(item.Action != PlanAction.Remove ? "KEEP  " : item.NeedsReview ? "REVIEW" : "REMOVE")} | {item.Book.Class} | {item.Book.Pages.Count}p | {item.Book.Path}{why}");
                }
            foreach (var s in plan.Skipped) Line($"SKIP {s.Reason} | {s.Book.Path}");
            foreach (var p in runner.Problems) Line($"PROBLEM {p.Path} | {Describe.Problem(p)}");
            if (apply)
            {
                // 이 작품에만 있는 쪽이 여럿인 줄(REVIEW)은 화면에서 사람이 보고 고르는 것 → 여기서는 안 옮김
                var todo = plan.Removals.Where(r => !r.NeedsReview).ToList();
                var result = runner.ApplyAsync(plan, todo, progress, CancellationToken.None).GetAwaiter().GetResult();
                Line($"APPLY moved {result.Moved} failed {result.Failed} review-skipped {plan.Removals.Count() - todo.Count} | {string.Join(" ; ", result.RunDirs)}");
            }
        });
    }


    /// <summary>창 없이 작가 폴더 방식의 찾기(와 정리)를 돌리고 로그를 남김</summary>
    /// <param name="rootArgs">모음 폴더 인자들</param>
    /// <param name="apply">true면 계획대로 완료·중복·학습으로 옮김 ("확인 필요" 줄은 안 옮김)</param>
    private static void RunArtistHeadless(List<string> rootArgs, bool apply)
    {
        var roots = rootArgs.Select(r => LibraryFolder.Normalize(Path.GetFullPath(r))).Where(r => r.Length > 0).ToList();
        RunLogged(roots.Count > 0 ? roots[0] : null, Line =>
        {
            if (roots.Count == 0) throw new ArgumentException("인자는 모음 폴더 경로들이다");
            var settings = AppSettings.Load();
            settings.UseArtistMode = true;
            settings.ArtistRoots = ArtistLibrary.FormatRoots(roots);   // 인자의 모음 폴더로 돎 (저장하지 않음). 계획의 바탕이 정리할 때의 설정과 같아야 함
            using var runner = new PipelineRunner(settings);
            runner.PairCompared = (x, y, m) =>
                Line($"PAIR {x.Path} ({x.Pages.Count}p) -> {y.Path} ({y.Pages.Count}p) | matched {m.Matched} pictures {m.Pictures} evidence {m.Evidence} dist {m.DiffRate:0.000} neighbour {m.NeighbourRate:0.000}");
            string last = "";
            var progress = new SyncProgress(p =>
            {
                var text = p.Item != null
                    ? $"{p.Phase} | {p.Item} | {p.Stage}" + (p.Error != null ? $" | ERR: {p.Error}" : "") + (p.Warning != null ? $" | WARN: {p.Warning}" : "")
                    : $"{p.Phase} | {p.Stage}";
                if (text != last) Line(last = text);
            });
            var plan = runner.RunArtistAsync(progress, CancellationToken.None).GetAwaiter().GetResult();
            var items = plan.Groups.SelectMany(g => g.Items).ToList();
            int Count(ArtistAction action) => items.Count(i => i.Action == action);
            Line($"ARTISTS {plan.Groups.Select(g => g.Artist).Distinct(StringComparer.OrdinalIgnoreCase).Count()} | BOOKS {plan.BookCount} | GROUPS {plan.Groups.Count} | DONE {Count(ArtistAction.ToDone)} | STAY {Count(ArtistAction.StayDone)} | DUP {Count(ArtistAction.ToDuplicate)} | TRAIN {Count(ArtistAction.ToTraining)} | WAIT {Count(ArtistAction.Wait)} | INPROGRESS {Count(ArtistAction.InProgress)} | REVIEW {items.Count(i => i.Moves && i.NeedsReview)} | SKIPPED {plan.Skipped.Count} | PROBLEMS {runner.Problems.Count}");
            for (int g = 0; g < plan.Groups.Count; g++)
                foreach (var item in plan.Groups[g].Items)
                    Line($"ITEM {g + 1} | {item.Action}{(item.Moves && item.NeedsReview ? " REVIEW" : "")} | {item.Item.Kind} | {item.Item.Book.Class} | {item.Item.Book.Pages.Count}p | {item.Item.Book.Path}");
            foreach (var s in plan.Skipped) Line($"SKIP {s.Reason} | {s.Book.Path}");
            foreach (var p in runner.Problems) Line($"PROBLEM {p.Path} | {Describe.Problem(p)}");
            if (apply)
            {
                // "확인 필요" 줄은 화면에서 사람이 보고 고르는 것 → 여기서는 안 옮김
                var todo = plan.Moves.Where(m => !m.NeedsReview).ToList();
                var result = runner.ApplyArtistAsync(plan, todo, progress, CancellationToken.None).GetAwaiter().GetResult();
                Line($"APPLY moved {result.Moved} failed {result.Failed} review-skipped {plan.Moves.Count() - todo.Count} | {string.Join(" ; ", result.RunDirs)}");
            }
        });
    }

    /// <summary>창 없이 시리즈 합치기의 찾기를 돌리고 로그를 남김</summary>
    /// <param name="rootArgs">모음 폴더 인자들</param>
    /// <param name="apply">true면 확인 필요가 아닌 시리즈를 묻지 않고 합침 (undo와 같이 주면 대신 풂)</param>
    /// <param name="undo">true면 apply가 합치지 않고 막히지 않은 합친 시리즈를 풂</param>
    private static void RunSeriesHeadless(List<string> rootArgs, bool apply, bool undo)
    {
        var roots = rootArgs.Select(r => LibraryFolder.Normalize(Path.GetFullPath(r))).Where(r => r.Length > 0).ToList();
        RunLogged(roots.Count > 0 ? roots[0] : null, Line =>
        {
            if (roots.Count == 0) throw new ArgumentException("인자는 모음 폴더 경로들이다");
            // 지금 설정에 모음 폴더만 인자로 바꿔 돎 (저장 안 함)
            var settings = AppSettings.Load();
            settings.ArtistRoots = ArtistLibrary.FormatRoots(roots);
            using var runner = new PipelineRunner(settings);
            var progress = new SyncProgress(p => { if (p.Item != null && p.Error != null) Line($"FAILED {p.Item} | {p.Error}"); });
            var plan = runner.RunSeriesAsync(roots, progress, CancellationToken.None).GetAwaiter().GetResult();
            foreach (var g in plan.Groups)
            {
                Line($"SERIES {g.Review} | {g.Volumes.Count} volumes | {g.Pages}p | {g.Target}");
                foreach (var v in g.Volumes) Line($"  VOLUME {(v.Special ? "special" : v.Number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-")} | {v.Book.Pages.Count}p | {v.Book.Path}");
            }
            Line($"GROUPS {plan.Groups.Count} | READY {plan.Groups.Count(g => !g.NeedsReview)} | REVIEW {plan.Groups.Count(g => g.NeedsReview && !g.Blocked)} | BLOCKED {plan.Groups.Count(g => g.Blocked)} | PROBLEMS {runner.Problems.Count}");
            foreach (var u in plan.Undos) Line($"UNDO {u.Block} | {u.Volumes.Count} volumes | {u.Pages}p | {u.Target}");
            Line($"UNDOS {plan.Undos.Count} | READY {plan.Undos.Count(u => !u.Blocked)} | BLOCKED {plan.Undos.Count(u => u.Blocked)}");
            foreach (var p in runner.Problems) Line($"PROBLEM {p.Path} | {Describe.Problem(p)}");
            if (apply && undo)
            {
                // 풀기만 (합치지 않음)
                var result = runner.ApplySeriesAsync(plan, [], [.. plan.Undos.Where(u => !u.Blocked)], progress, CancellationToken.None).GetAwaiter().GetResult();
                Line($"APPLY undone {result.Moved} failed {result.Failed} | {string.Join(" ; ", result.RunDirs)}");
            }
            else if (apply)
            {
                var result = runner.ApplySeriesAsync(plan, [.. plan.Groups.Where(g => !g.NeedsReview)], progress, CancellationToken.None).GetAwaiter().GetResult();
                Line($"APPLY merged {result.Moved} failed {result.Failed} | {string.Join(" ; ", result.RunDirs)}");
            }
        });
    }

    /// <summary>창 없이 완료 표지 아이콘의 찾기를 돌리고 로그를 남김</summary>
    /// <param name="rootArgs">모음 폴더 인자들</param>
    /// <param name="apply">true면 확인 필요가 아닌 줄에 표지를 묻지 않고 입힘 (revert와 같이 주면 대신 걷음)</param>
    /// <param name="revert">true면 apply가 입히지 않고 걷을 수 있는 줄의 표지를 걷음</param>
    private static void RunCoversHeadless(List<string> rootArgs, bool apply, bool revert)
    {
        var roots = rootArgs.Select(r => LibraryFolder.Normalize(Path.GetFullPath(r))).Where(r => r.Length > 0).ToList();
        RunLogged(roots.Count > 0 ? roots[0] : null, Line =>
        {
            if (roots.Count == 0) throw new ArgumentException("인자는 모음 폴더 경로들이다");
            // 지금 설정에 모음 폴더만 인자로 바꿔 돎 (저장 안 함, 스위치는 Core가 안 봄)
            var settings = AppSettings.Load();
            settings.ArtistRoots = ArtistLibrary.FormatRoots(roots);
            using var runner = new PipelineRunner(settings);
            var written = new Dictionary<string, (int Page, long Bytes, double Ms)>(StringComparer.OrdinalIgnoreCase);
            runner.CoverWritten = (folder, page, bytes, ms) => written[folder] = (page, bytes, ms);
            var progress = new SyncProgress(p =>
            {
                if (p.Item == null) return;
                if (p.Error != null) Line($"FAILED {p.Item} | {p.Error}");
                else if (p.MovedTo != null) Line($"REMOVED {p.Item} -> {p.MovedTo}{(p.Warning != null ? $" | WARN {p.Warning}" : "")}");
                else if (written.Remove(p.Item, out var w)) Line($"APPLIED {p.Item} | page {w.Page} | {w.Bytes}B | {w.Ms:0}ms{(p.Warning != null ? $" | WARN {p.Warning}" : "")}");
                else if (p.Warning != null) Line($"WARN {p.Item} | {p.Warning}");
            });
            var plan = runner.RunCoversAsync(roots, progress, CancellationToken.None).GetAwaiter().GetResult();
            foreach (var i in plan.Items)
                Line($"COVER {i.State} | {i.Reason} | page {(i.GuessPage >= 0 ? (i.GuessPage + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : "-")} | {i.Pages.Count}p | {i.Folder}");
            int Count(CoverState s) => plan.Items.Count(i => i.State == s);
            Line($"COVERS {plan.Items.Count} | NEW {Count(CoverState.New)} | STALE {Count(CoverState.Stale)} | CURRENT {Count(CoverState.Current)} | LEFTOVER {Count(CoverState.Leftover)} | BLOCKED {Count(CoverState.Blocked)} | REVIEW {plan.Items.Count(i => i.NeedsReview)} | PROBLEMS {runner.Problems.Count}");
            foreach (var p in runner.Problems) Line($"PROBLEM {p.Path} | {Describe.Problem(p)}");
            if (apply && revert)
            {
                // 걷기만 (입히지 않음)
                var result = runner.RemoveCoversAsync(plan, [.. plan.Items.Where(i => i.CanRemove)], progress, CancellationToken.None).GetAwaiter().GetResult();
                Line($"REMOVE removed {result.Moved} failed {result.Failed} | {string.Join(" ; ", result.RunDirs)}");
            }
            else if (apply)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var result = runner.ApplyCoversAsync(plan, [.. plan.Items.Where(i => i.CanApply && !i.NeedsReview)], progress, CancellationToken.None).GetAwaiter().GetResult();
                // 나란히 수는 환경변수로 바꿈 (러너와 같은 범위 1~4, 기본 2)
                int parallel = int.TryParse(Environment.GetEnvironmentVariable("NEKOORG_COVER_PARALLEL"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 4 ? n : 2;
                double avg = result.Moved > 0 ? watch.Elapsed.TotalMilliseconds / result.Moved : 0;
                Line($"APPLY applied {result.Moved} failed {result.Failed} | TIME {watch.Elapsed.TotalSeconds:0.0}s | AVG {avg:0}ms | PARALLEL {parallel}");
            }
        });
    }

    /// <summary>창 없이 언어로 나누기의 찾기를 돌리고 로그를 남김</summary>
    /// <param name="rootArgs">모음 폴더 인자들</param>
    /// <param name="getModels">true면 없는 모델 파일을 먼저 받음</param>
    /// <param name="apply">true면 계획의 옮기는 줄을 묻지 않고 옮김 (확인 필요 줄은 옮기는 줄이 아님)</param>
    private static void RunLanguageHeadless(List<string> rootArgs, bool getModels, bool apply)
    {
        var roots = rootArgs.Select(r => LibraryFolder.Normalize(Path.GetFullPath(r))).Where(r => r.Length > 0).ToList();
        RunLogged(roots.Count > 0 ? roots[0] : null, Line =>
        {
            if (roots.Count == 0) throw new ArgumentException("인자는 모음 폴더 경로들이다");
            var dirs = NekoOrganize.Core.Runtime.ModelStore.Dirs();
            var missing = NekoOrganize.Core.Runtime.ModelStore.Missing(NekoOrganize.Core.Runtime.ModelCatalog.Reading, dirs);
            Line($"MODELS dirs {string.Join(" ; ", dirs)} | missing {missing.Count} ({missing.Sum(m => m.Bytes) / 1_000_000}MB): {string.Join(", ", missing.Select(m => m.Name))}");
            if (missing.Count > 0 && getModels)
            {
                long lastMb = -100;
                var installer = new NekoOrganize.Core.Runtime.ModelInstaller();
                installer.InstallAsync(missing, AppSettings.ModelsDir, new ModelLine(p =>
                {
                    long mb = p.Done / 1_000_000;
                    if (mb - lastMb >= 50 || p.Done == p.Total) { lastMb = p.Done == p.Total ? -100 : mb; Line($"GET {p.Name} {mb}/{p.Total / 1_000_000}MB"); }
                }), CancellationToken.None).GetAwaiter().GetResult();
            }
            // 지금 설정에 모음 폴더만 인자로 바꿔 돎 (저장 안 함)
            var settings = AppSettings.Load();
            settings.ArtistRoots = ArtistLibrary.FormatRoots(roots);
            using var runner = new PipelineRunner(settings);
            var seconds = new List<double>();
            runner.LanguageRead = (item, took) =>
            {
                if (took > 0) lock (seconds) seconds.Add(took);
                var l = item.Letters;
                Line($"BOOK {item.Action} | {item.Verdict.Language}{(item.Verdict.Sure ? "" : " ?")} | hangul {l.Hangul} kana {l.Kana} han {l.Han} latin {l.Latin} | read {item.PagesRead} failed {item.PagesFailed} of {item.Book.Pages.Count}p | {took:0.0}s | {item.Book.Path}{(item.Target != null ? " -> " + item.Target : "")}");
            };
            string last = "";
            var progress = new SyncProgress(p =>
            {
                var text = $"{p.Phase} | {p.Stage}";
                if (p.Item == null && p.Phase != JobPhase.Fingerprint && text != last) Line(last = text);
            });
            var plan = runner.RunLanguageAsync(roots, progress, CancellationToken.None).GetAwaiter().GetResult();
            foreach (var item in plan.Items.Where(i => i.Action == LanguageAction.Held)) Line($"HELD {item.Book.Path}");
            // 지금 든 폴더(미번역·번역) × 읽은 언어의 수
            foreach (var g in plan.Items.Where(i => i.Action != LanguageAction.Held)
                         .GroupBy(i => (Folder: Path.GetFileName(i.Book.Root), i.Verdict.Language, i.Verdict.Sure))
                         .OrderBy(g => g.Key.Folder).ThenBy(g => g.Key.Language).ThenByDescending(g => g.Key.Sure))
                Line($"COUNT {g.Key.Folder} | {g.Key.Language}{(g.Key.Sure ? "" : " ?")} | {g.Count()}");
            int Count(LanguageAction action) => plan.Items.Count(i => i.Action == action);
            Line($"BOOKS {plan.Items.Count} | STAY {Count(LanguageAction.Stay)} | TO-TRANSLATED {Count(LanguageAction.ToTranslated)} | TO-LANGUAGE {Count(LanguageAction.ToLanguageFolder)} | REVIEW {Count(LanguageAction.Review)} | HELD {Count(LanguageAction.Held)} | PROBLEMS {runner.Problems.Count}");
            if (seconds.Count > 0) Line($"TIME read {seconds.Count} books | avg {seconds.Average():0.0}s | max {seconds.Max():0.0}s | total {seconds.Sum():0}s");
            foreach (var p in runner.Problems) Line($"PROBLEM {p.Path} | {Describe.Problem(p)}");
            if (apply)
            {
                var moves = new SyncProgress(p => { if (p.Item != null && p.Error != null) Line($"FAILED {p.Item} | {p.Error}"); });
                var result = runner.ApplyLanguageAsync(plan, [.. plan.Moves], moves, CancellationToken.None).GetAwaiter().GetResult();
                Line($"APPLY moved {result.Moved} failed {result.Failed} review-skipped {Count(LanguageAction.Review)} | {string.Join(" ; ", result.RunDirs)}");
            }
        });
    }

    /// <summary>모델 받기의 진행을 그 자리에서 받음</summary>
    private sealed class ModelLine(Action<NekoOrganize.Core.Runtime.ModelProgress> report) : IProgress<NekoOrganize.Core.Runtime.ModelProgress>
    {
        /// <summary>받은 양을 그대로 넘김</summary>
        public void Report(NekoOrganize.Core.Runtime.ModelProgress value) => report(value);
    }

    /// <summary>두 작품 폴더의 쪽을 견줘, A의 쪽마다 B에서 가장 가까운 쪽과 거리를 적음</summary>
    /// <param name="folderA">작품 폴더 (로그가 이 옆에 생김)</param>
    /// <param name="folderB">견줄 작품 폴더</param>
    private static void Compare(string folderA, string folderB)
    {
        using var log = new StreamWriter(Path.TrimEndingDirectorySeparator(folderA) + ".compare.txt", false, System.Text.Encoding.UTF8) { AutoFlush = true };
        try
        {
            var a = ReadBook(folderA, "A", log);
            var b = ReadBook(folderB, "B", log);
            List<PageHash> ha = [.. a.Select(p => p.Hash)], hb = [.. b.Select(p => p.Hash)];
            var nearest = BookMatcher.Nearest(ha, hb);
            for (int i = 0; i < a.Count; i++)
            {
                var (y, distance) = nearest[i];
                log.WriteLine(y < 0
                    ? $"PAGE {a[i].Name} | blank, or nothing to compare with"
                    : $"PAGE {a[i].Name} -> {b[y].Name} | dist {distance:0.000}{(distance <= PageHash.MaxDistance ? " same" : "")} | info {ha[i].Info}/{hb[y].Info}");
            }
            var distances = nearest.Where(n => n.Y >= 0).Select(n => n.Distance).ToList();
            double[] edges = [PageHash.MaxDistance, 0.16, 0.20, 0.30];
            log.WriteLine($"NEAREST pictures {distances.Count} | " + string.Join(" | ", edges.Select(e => $"<={e:0.00}: {distances.Count(d => d <= e)}")) + $" | blank {nearest.Count(n => n.Y < 0)}");
            int percent = AppSettings.Load().MinSharedPercent;
            foreach (var (name, x, y) in new[] { ("A in B", ha, hb), ("B in A", hb, ha) })
            {
                var m = BookMatcher.Align(x, y);
                int pictures = x.Count(p => !p.IsBlank);
                log.WriteLine($"ALIGN {name} | matched {m.Matched}/{x.Count} pictures {m.Pictures}/{pictures} evidence {m.Evidence} dist {m.DiffRate:0.000} neighbour {m.NeighbourRate:0.000} | contained at {percent}%: {BookMatcher.Contains(m, x.Count, pictures, percent)}");
            }
            log.WriteLine("COMPARE OK");
        }
        catch (Exception ex) { log.WriteLine($"COMPARE FAIL: {ex}"); }
    }

    /// <summary>작품 폴더의 쪽 지문을 읽음 (못 읽은 쪽은 빼고 수만 적음)</summary>
    private static List<(string Name, PageHash Hash)> ReadBook(string folder, string label, StreamWriter log)
    {
        var pages = BookScanner.ListPages(folder);
        var read = new List<(string Name, PageHash Hash)>();
        foreach (var page in pages)
            if (ImgIo.IsImageFile(page.Name) && PageHash.Read(Path.Combine(folder, page.Name)) is { } hash) read.Add((page.Name, hash));
        log.WriteLine($"{label} {folder} | pages {pages.Count} | unreadable {pages.Count - read.Count}");
        return read;
    }

    /// <summary>진행 보고를 부른 스레드에서 바로 받음 (Progress는 넘겨 받아 차례가 섞이고, 끝난 뒤에 올 수도 있음)</summary>
    private sealed class SyncProgress(Action<JobProgress> report) : IProgress<JobProgress>
    {
        /// <summary>보고를 그대로 넘김</summary>
        public void Report(JobProgress value) => report(value);
    }
}
