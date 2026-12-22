// 완료 표지 아이콘(시험 중)의 입히기·걷기: 사용자가 고른 줄의 작품 폴더에 표지를 쓰거나, 앱의 표지 파일을 걷은 자리로 옮김 (지우지 않음)
using System.Diagnostics;
using System.Globalization;
using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>시험용: 표지 파일을 다루는 단계마다 하기 바로 앞에서 부름 (폴더, 단계 — 던지면 그 자리에서 막힌 것이 됨)</summary>
    internal Action<string, CoverStep>? CoverWriteOverride { get; set; }
    /// <summary>시험용: 바뀐 폴더를 탐색기 대신 이 함수에 알림</summary>
    internal Action<string>? ShellNotifyOverride { get; set; }
    /// <summary>표지를 나란히 입히는 수 (1~4)</summary>
    /// <remarks>진단: 환경변수 NEKOORG_COVER_PARALLEL로 바꿈 (속도 비교용). 러너를 만들 때 읽음</remarks>
    internal int CoverParallel { get; set; } =
        int.TryParse(Environment.GetEnvironmentVariable("NEKOORG_COVER_PARALLEL"), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 4 ? n : 2;

    /// <summary>진단용: 표지를 입힌 폴더마다 (폴더, 표지 쪽 차례(1부터), 새로 그린 ICO 바이트(안 그렸으면 0), 걸린 ms)를 알림. 한 번에 하나씩 불림</summary>
    public Action<string, int, long, double>? CoverWritten { get; set; }

    /// <summary>표지 계획에서 사용자가 고른 줄에 표지를 입힘</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="chosen">그 계획의 줄 가운데 사용자가 고른 것 (입힐 수 없는 줄·그 계획에 없는 줄은 섞여 와도 건너뜀)</param>
    /// <param name="progress">줄 하나가 끝날 때마다 알림 (Item = 작품 폴더, Error = 못 입힌 까닭, Warning = 1쪽이 아닌 쪽으로 만듦)</param>
    /// <returns>입힌 수·못 입힌 수 (쓴 폴더는 없음)</returns>
    /// <remarks>
    /// 입히기 직전에 작가 폴더를 다시 훑어, 쪽과 표지 파일이 찾았을 때 그대로일 때만 씀. 멈추면 하던 작품은 마치고 멈춤.
    /// 계획을 만든 뒤 설정이 바뀌었거나 그림을 읽는 부품이 안 뜨면 PipelineRefusedException
    /// </remarks>
    public async Task<ApplyResult> ApplyCoversAsync(CoverPlan plan, IReadOnlyList<CoverItem> chosen, IProgress<JobProgress> progress, CancellationToken ct)
    {
        RefuseIfStale(plan.IsCurrentFor(settings));
        RefuseIfNoImageReader();
        var todo = Picked(plan, chosen, i => i.CanApply);
        var rescan = CoverRescanner(walkMarkers: false);
        var gate = new object();
        int finished = 0, applied = 0, failed = 0;
        foreach (var group in todo.GroupBy(i => i.Artist, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var current = rescan(group.Key, ct);
            // 취소는 다음 작품을 안 시작하는 것으로만 → 쓰던 작품은 끝까지 씀
            await Parallel.ForEachAsync(group, new ParallelOptions { MaxDegreeOfParallelism = CoverParallel, CancellationToken = ct }, (item, _) =>
            {
                string? error = null;
                int page = -1;
                long bytes = 0;
                var watch = Stopwatch.StartNew();
                try { (page, bytes) = ApplyCover(item, current); }
                catch (Exception ex) when (IsCoverFailure(ex)) { error = ex.Message; }
                lock (gate)   // 여러 스레드가 알려도 진행률이 뒤로 안 가게
                {
                    if (error == null) { applied++; CoverWritten?.Invoke(item.Folder, page + 1, bytes, watch.Elapsed.TotalMilliseconds); }
                    else failed++;
                    progress.Report(new JobProgress(JobPhase.Apply, error == null ? Loc.T("표지를 입혔다냥") : Loc.T("표지를 입히지 못했다냥"), 100.0 * ++finished / todo.Count,
                        item.Folder, Done: true, Error: error, Warning: error == null && page > 0 ? Loc.F($"1쪽을 읽지 못해 {page + 1}쪽으로 표지를 만들었다냥") : null));
                }
                return ValueTask.CompletedTask;
            });
        }
        return new ApplyResult(applied, failed, []);
    }

    /// <summary>표지 계획에서 사용자가 고른 줄의 표지를 걷음 (앱의 파일을 작가 폴더의 .nekoorg\covers로 옮기고 기록)</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="chosen">그 계획의 줄 가운데 사용자가 고른 것 (걷을 수 없는 줄·그 계획에 없는 줄은 섞여 와도 건너뜀)</param>
    /// <param name="progress">줄 하나가 끝날 때마다 알림 (Item = 작품 폴더, MovedTo = 걷은 자리). 기록을 못 쓴 줄은 경고를 한 번 더 알림</param>
    /// <returns>걷은 수·못 걷은 수·이번에 걷은 파일이 든 시각 폴더들 (작가마다 하나)</returns>
    /// <remarks>
    /// 걷기 직전에 작가 폴더를 다시 훑어 그대로일 때만 걷음. 기록은 작가마다 한 번에 씀 (멈춰도, 덜 걷은 것도 씀).
    /// 계획을 만든 뒤 설정이 바뀌었으면 PipelineRefusedException
    /// </remarks>
    public Task<ApplyResult> RemoveCoversAsync(CoverPlan plan, IReadOnlyList<CoverItem> chosen, IProgress<JobProgress> progress, CancellationToken ct)
    {
        RefuseIfStale(plan.IsCurrentFor(settings));
        var todo = Picked(plan, chosen, i => i.CanRemove);
        var rescan = CoverRescanner(walkMarkers: true);
        int finished = 0, removed = 0, failed = 0;
        var dirs = new List<string>();
        foreach (var group in todo.GroupBy(i => i.Artist, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var current = rescan(group.Key, ct);
            var now = NowOverride?.Invoke() ?? DateTime.Now;
            var runDir = CoverRunDir(group.Key, now);
            var records = new List<CoverRemoval>();
            var done = new List<CoverRemoval>();   // 다 걷은 것 (기록을 못 쓰면 다시 알릴 줄)
            int number = 0;
            try
            {
                foreach (var item in group)
                {
                    ct.ThrowIfCancellationRequested();
                    var aside = Path.Combine(runDir, (++number).ToString(CultureInfo.InvariantCulture));
                    var (record, error) = RemoveCover(item, current, aside, now);
                    if (record != null) records.Add(record);   // 덜 걷은 것도 옮긴 파일은 기록함
                    if (error == null) { removed++; done.Add(record!); }
                    else failed++;
                    progress.Report(new JobProgress(JobPhase.Apply, error == null ? Loc.T("표지를 걷었다냥") : Loc.T("표지를 걷지 못했다냥"), 100.0 * ++finished / todo.Count,
                        item.Folder, Done: true, Error: error, MovedTo: error == null ? aside : null));
                }
            }
            finally
            {
                WriteRecords(group.Key, runDir, records, done);   // 멈추거나 뜻밖의 예외여도 걷은 것의 기록은 씀
            }
        }
        return Task.FromResult(new ApplyResult(removed, failed, dirs));

        // 이 작가에서 걷은 것을 기록 파일에 한 번에 씀 → 못 쓰면 걷은 줄들에 경고를 한 번 더 알림 (걷은 것은 그대로)
        void WriteRecords(string artist, string runDir, List<CoverRemoval> records, List<CoverRemoval> done)
        {
            if (records.Count == 0) return;
            dirs.Add(runDir);
            try { CoverRecords.Append(Path.Combine(artist, CoverScanner.RecordFolder), records); }
            catch (Exception ex) when (IsCoverFailure(ex))
            {
                foreach (var record in done)
                    progress.Report(new JobProgress(JobPhase.Apply, Loc.T("표지를 걷었다냥"), 100.0 * finished / todo.Count,
                        record.Folder, Done: true, Warning: Loc.F($"걷었지만 기록을 쓰지 못했다냥 — {ex.Message}"), MovedTo: record.Aside));
            }
        }
    }

    /// <summary>줄 하나의 작품에 표지를 입힘</summary>
    /// <param name="item">입힐 줄</param>
    /// <param name="current">방금 다시 훑은 그 작가의 줄들 (작가 폴더를 못 찾았으면 null)</param>
    /// <returns>표지로 쓴 쪽의 번호(0부터)와 새로 그린 ICO의 바이트 수 (그대로 뒀으면 0)</returns>
    /// <remarks>못 입히면 IOException (찾은 뒤 바뀜·쪽을 못 읽음·파일이 잠김). 표지 파일이 그대로인지는 FolderIcon.Write가 봄</remarks>
    private (int Page, long Bytes) ApplyCover(CoverItem item, Dictionary<string, CoverItem>? current)
    {
        RefuseIfCoverChanged(item, current, i => i.CanApply);
        var disk = item.Disk;
        CoverMarker marker;
        byte[]? ico = null;
        int page;
        if (item.Reason == CoverReason.SystemMissing)
        {
            // 아이콘은 맞고 시스템 비트만 빠졌으면 다시 안 그림. 이제 그 비트는 앱이 붙인 것
            var old = disk.Marker!;
            marker = old with { SystemAdded = true };
            page = item.Pages.ToList().FindIndex(p => p.Name == old.Page);
        }
        else
        {
            CoverMade made;
            try { made = CoverIcon.Make(item.CandidatePaths); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new IOException(Loc.T("표지 쪽을 읽지 못했다냥 — 다시 해 줘냥"), ex); }   // 잠긴 쪽 → 다음 쪽으로 안 넘어감
            catch (InvalidOperationException ex) { throw new IOException(Loc.F($"표지 그림을 만들지 못했다냥 — {ex.Message}"), ex); }
            if (made.Ico == null) throw new IOException(Loc.F($"표지로 쓸 쪽을 읽지 못했다냥 ({made.Tried}장 해 봤다냥)"));
            ico = made.Ico;
            page = item.Candidates[made.Index];
            // 앱이 전에 붙인 비트면 지금 붙어 있어도 앱의 것임
            bool added = disk.Marker?.SystemAdded == true || !disk.Folder.HasFlag(FileAttributes.System);
            marker = new CoverMarker(CoverPlanner.KeyOf(item.Pages, page), item.Pages[page].Name, FolderIcon.HashOf(ico), disk.IcoHash ?? "", added);
        }
        int steps = 0;
        try { FolderIcon.Write(item.Folder, disk, marker, ico, step => { steps++; CoverWriteOverride?.Invoke(item.Folder, step); }, ShellNotifyOverride ?? FolderIcon.Notify); }
        catch (Exception ex) when (steps > 1 && IsCoverFailure(ex))
        {
            // 첫 단계는 끝난 뒤에 막힘 → 이어서 할 수 있음을 알림
            throw new IOException(Loc.F($"{ex.Message} — 덜 입힌 표지가 남았다냥. 다시 찾아 입히면 이어서 한다냥"), ex);
        }
        return (page, ico?.Length ?? 0);
    }

    /// <summary>줄 하나의 표지를 걷음</summary>
    /// <param name="item">걷을 줄</param>
    /// <param name="current">방금 다시 훑은 그 작가의 줄들 (작가 폴더를 못 찾았으면 null)</param>
    /// <param name="aside">걷은 파일을 둘 폴더</param>
    /// <param name="now">걷는 시각</param>
    /// <returns>옮긴 파일의 기록(하나도 못 옮겼으면 null)과 못 걷은 까닭(다 걷었으면 null)</returns>
    private (CoverRemoval? Record, string? Error) RemoveCover(CoverItem item, Dictionary<string, CoverItem>? current, string aside, DateTime now)
    {
        var moved = new List<string>();
        var steps = new HashSet<CoverStep>();
        string? error = null;
        try
        {
            RefuseIfCoverChanged(item, current, i => i.CanRemove);
            FolderIcon.Remove(item.Folder, item.Disk, aside, moved, step => { steps.Add(step); CoverWriteOverride?.Invoke(item.Folder, step); }, ShellNotifyOverride ?? FolderIcon.Notify);
        }
        catch (Exception ex) when (IsCoverFailure(ex))
        {
            error = steps.Count > 1 ? Loc.F($"{ex.Message} — 덜 걷은 표지가 남았다냥. 다시 찾아 걷으면 이어서 한다냥") : ex.Message;
        }
        if (moved.Count == 0) return (null, error);
        bool cleared = steps.Contains(CoverStep.ClearSystem) && steps.Contains(CoverStep.MoveIni);   // 다음 단계까지 갔으면 비트를 뗀 것
        return (new CoverRemoval(item.Folder, aside, moved, cleared, item.Disk.Marker!.Key, now.ToString("o", CultureInfo.InvariantCulture)), error);
    }

    /// <summary>찾았을 때와 달라진 줄이면 IOException (작품이 없어짐·쪽이 바뀜·NekoManga 결과가 생김·더는 할 수 없는 상태)</summary>
    private static void RefuseIfCoverChanged(CoverItem item, Dictionary<string, CoverItem>? current, Func<CoverItem, bool> can)
    {
        if (current == null || !current.TryGetValue(item.Folder, out var now) || !now.Pages.SequenceEqual(item.Pages))
            throw new IOException(Loc.T("찾은 뒤에 작품이 바뀌었다냥 — 다시 찾아 줘냥"));
        // 찾은 뒤에 번역을 시작했으면 손대지 않음
        if (now.State == CoverState.Tied)
            throw new IOException(Loc.T("찾은 뒤에 NekoManga 결과가 생겼다냥 — 다시 찾아 줘냥"));
        if (!can(now))
            throw new IOException(Loc.T("찾은 뒤에 작품이 바뀌었다냥 — 다시 찾아 줘냥"));
    }

    /// <summary>쓰거나 걷기 직전에 작가 폴더를 다시 훑는 함수를 만듦</summary>
    /// <param name="walkMarkers">완료 밖의 표지까지 볼지 (걷을 때만)</param>
    /// <returns>작가 폴더 경로 → 지금의 줄들 (폴더 경로가 열쇠). 그 작가 폴더를 못 찾으면 null — 그 작가의 줄은 전부 실패로</returns>
    private Func<string, CancellationToken, Dictionary<string, CoverItem>?> CoverRescanner(bool walkMarkers)
    {
        var problems = new List<ScanProblem>();
        var artists = CurrentArtists(problems);
        var paths = artists.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (artistPath, ct) => artists.TryGetValue(artistPath, out var artist)
            ? CoverPlanner.Plan(CoverScanner.Scan(artist, walkMarkers, problems, ct, paths)).ToDictionary(i => i.Folder, StringComparer.OrdinalIgnoreCase)
            : null;
    }

    /// <summary>계획의 줄 가운데 사용자가 고르고 할 수 있는 것 (같은 객체로 가림)</summary>
    private static List<CoverItem> Picked(CoverPlan plan, IReadOnlyList<CoverItem> chosen, Func<CoverItem, bool> can)
    {
        var picked = chosen.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return [.. plan.Items.Where(i => can(i) && picked.Contains(i))];
    }

    /// <summary>이번에 걷은 파일을 둘 시각 폴더의 자리 (만들지 않음)</summary>
    /// <returns>&lt;작가&gt;\.nekoorg\covers\&lt;시각&gt;. 이미 있으면 뒤에 -2, -3…</returns>
    private static string CoverRunDir(string artist, DateTime now)
    {
        var first = Path.Combine(artist, CoverScanner.RecordFolder, CoverRecords.AsideFolder, now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        var dir = first;
        for (int i = 2; Path.Exists(dir); i++) dir = string.Create(CultureInfo.InvariantCulture, $"{first}-{i}");
        return dir;
    }

    /// <summary>그 작품의 실패로 둘 예외인지 (나머지는 코드의 버그라 올림)</summary>
    private static bool IsCoverFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
