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
        var logPath = (folders.Count > 0 ? folders[0].Path : Path.GetFullPath("nekoorganize")) + ".runlog.txt";
        using var log = new StreamWriter(logPath, false, System.Text.Encoding.UTF8) { AutoFlush = true };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Line(string text) { lock (log) log.WriteLine($"[{sw.Elapsed:mm\\:ss}] {text}"); }
        try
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
            foreach (var p in runner.Problems) Line($"PROBLEM {p.Path} | {p.Message}");
            if (apply)
            {
                // 이 작품에만 있는 쪽이 여럿인 줄(REVIEW)은 화면에서 사람이 보고 고르는 것 → 여기서는 안 옮김
                var todo = plan.Removals.Where(r => !r.NeedsReview).ToList();
                var result = runner.ApplyAsync(plan, todo, progress, CancellationToken.None).GetAwaiter().GetResult();
                Line($"APPLY moved {result.Moved} failed {result.Failed} review-skipped {plan.Removals.Count() - todo.Count} | {string.Join(" ; ", result.RunDirs)}");
            }
            Line("RUN OK");
        }
        catch (Exception ex) { Line($"RUN FAIL: {ex}"); }
    }


    /// <summary>창 없이 작가 폴더 방식의 찾기(와 정리)를 돌리고 로그를 남김</summary>
    /// <param name="rootArgs">모음 폴더 인자들</param>
    /// <param name="apply">true면 계획대로 완료·중복·학습으로 옮김 ("확인 필요" 줄은 안 옮김)</param>
    private static void RunArtistHeadless(List<string> rootArgs, bool apply)
    {
        var roots = rootArgs.Select(r => LibraryFolder.Normalize(Path.GetFullPath(r))).Where(r => r.Length > 0).ToList();
        var logPath = (roots.Count > 0 ? roots[0] : Path.GetFullPath("nekoorganize")) + ".runlog.txt";
        using var log = new StreamWriter(logPath, false, System.Text.Encoding.UTF8) { AutoFlush = true };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Line(string text) { lock (log) log.WriteLine($"[{sw.Elapsed:mm\\:ss}] {text}"); }
        try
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
            foreach (var p in runner.Problems) Line($"PROBLEM {p.Path} | {p.Message}");
            if (apply)
            {
                // "확인 필요" 줄은 화면에서 사람이 보고 고르는 것 → 여기서는 안 옮김
                var todo = plan.Moves.Where(m => !m.NeedsReview).ToList();
                var result = runner.ApplyArtistAsync(plan, todo, progress, CancellationToken.None).GetAwaiter().GetResult();
                Line($"APPLY moved {result.Moved} failed {result.Failed} review-skipped {plan.Moves.Count() - todo.Count} | {string.Join(" ; ", result.RunDirs)}");
            }
            Line("RUN OK");
        }
        catch (Exception ex) { Line($"RUN FAIL: {ex}"); }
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
        public void Report(JobProgress value) => report(value);
    }
}
