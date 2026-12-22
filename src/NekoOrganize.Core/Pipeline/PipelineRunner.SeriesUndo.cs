// 시리즈 풀기(시험 중): 시리즈 찾기가 합친 기록에서 풀 수 있는 시리즈를 같이 보이고(찾기), 고른 시리즈를 기록대로 원래 권 폴더·원래 쪽 이름으로 되돌림(정리)
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>작가 폴더의 합친 기록과, 권 폴더가 전에 푼 시리즈의 권인지 가르는 판정을 읽음</summary>
    /// <returns>합친 기록(칸이 빠진 줄은 뺌)과 푼 권 판정 — 푼 기록을 다 못 읽었으면 모든 권을 푼 셈 침</returns>
    private (IReadOnlyList<SeriesRecord> Records, Func<string, bool> Undone) ReadSeriesHistory(string artist)
    {
        var dir = Path.Combine(artist, LanguageRecordFolder);
        // 기록 파일 하나를 읽음 → (온전한 기록, 다 읽었는지) — 깨졌거나 못 읽으면 문제 줄을 더하고 찾기는 계속함
        (IReadOnlyList<SeriesRecord> Records, bool Whole) Read(string file)
        {
            var path = Path.Combine(dir, file);
            try
            {
                var read = SeriesRecords.Read(dir, file, out bool broken);
                if (broken) _problems.Add(new ScanProblem(path, Loc.T("시리즈 기록 파일이 깨져서 다 읽지 못했다냥")));
                return (read, !broken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _problems.Add(new ScanProblem(path, Loc.F($"시리즈 기록을 읽지 못했다냥 — {ex.Message}")));
                return ([], false);
            }
        }
        var (records, _) = Read(SeriesRecords.MergedFile);
        var (undone, whole) = Read(SeriesRecords.UndoneFile);
        // 푼 기록을 다 못 읽었으면 어느 시리즈를 풀었는지 모름 → 그 작가의 후보는 모두 확인 필요 (남기는 쪽)
        if (!whole) return (records, _ => true);
        var volumes = new HashSet<string>(undone.SelectMany(r => r.Files).Select(f => Path.GetDirectoryName(f.From) ?? ""), StringComparer.OrdinalIgnoreCase);
        return (records, volumes.Contains);
    }

    /// <summary>고른 합친 시리즈를 작가마다 다시 훑고 하나씩 풂 (작가마다 끝에서 기록을 고침 — 멈춰도 푼 것은 적음)</summary>
    /// <param name="total">이번 정리의 줄 수 (진행률)</param>
    /// <param name="finished">끝낸 줄 수 (진행률 — 같은 정리의 다른 줄과 같이 셈)</param>
    /// <returns>푼 수와 못 푼 수</returns>
    private (int Done, int Failed) UndoChosen(List<SeriesUndo> todo, int total, ref int finished, List<string> dirs, FingerprintCache prints,
        IProgress<JobProgress> progress, CancellationToken ct)
    {
        if (todo.Count == 0) return (0, 0);   // 풀 것이 없으면 다시 훑지도 않음
        var rescan = ArtistRescanner(everyClass: true);
        int undone = 0, failed = 0;
        foreach (var byArtist in todo.GroupBy(u => u.Artist, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var current = rescan(byArtist.Key, ct);
            var done = new List<(SeriesUndo Undo, SeriesRecord Record)>();
            try
            {
                foreach (var undo in byArtist)
                {
                    ct.ThrowIfCancellationRequested();
                    string? error = null;
                    try
                    {
                        done.Add((undo, UndoSeries(undo, current)));
                        // 되살린 권도 판 폴더 안이라 작가 찾기가 다시 훑음 → 지문을 원래 이름으로 옮겨 적음
                        prints.MoveFiles(undo.Record.Files.Select(f => (Path.Combine(undo.Target, f.Name), f.From)));
                        undone++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        error = ex.Message;
                        failed++;
                    }
                    progress.Report(new JobProgress(JobPhase.Apply, error == null ? Loc.T("풀었다냥") : Loc.T("풀지 못했다냥"), 100.0 * ++finished / total,
                        undo.Target, Done: true, Error: error, MovedTo: error == null ? undo.Volumes[0].Path : null));
                }
            }
            finally
            {
                // 멈추거나 뜻밖의 예외여도 푼 것의 기록은 고침 (못 고치면 그 줄에 경고 — 푼 것은 둠)
                if (done.Count > 0)
                {
                    var dir = Path.Combine(byArtist.Key, LanguageRecordFolder);
                    try
                    {
                        SeriesRecords.MarkUndone(dir, [.. done.Select(d => d.Record)]);
                        dirs.Add(dir);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        foreach (var (undo, _) in done)
                            progress.Report(new JobProgress(JobPhase.Apply, Loc.T("풀었다냥"), 100.0 * finished / total,
                                undo.Target, Done: true, Warning: Loc.F($"풀었지만 기록을 고치지 못했다냥 — {ex.Message}"), MovedTo: undo.Volumes[0].Path));
                    }
                }
            }
        }
        return (undone, failed);
    }

    /// <summary>합친 시리즈 하나를 기록대로 원래 권 폴더·원래 쪽 이름으로 되돌림</summary>
    /// <param name="undo">풀 시리즈</param>
    /// <param name="current">방금 다시 훑은 그 작가의 작품들 (작가 폴더를 못 찾았으면 null)</param>
    /// <returns>푼 기록 (푼 시각을 붙임)</returns>
    /// <remarks>못 풀면 IOException — 옮긴 쪽은 합친 폴더로 되돌린 뒤 (못 돌아온 쪽이 있으면 어디에 남았는지 적음)</remarks>
    private SeriesRecord UndoSeries(SeriesUndo undo, Dictionary<string, LanguageBook>? current)
    {
        // 합친 폴더가 찾았을 때처럼 기록과 같고, NekoManga 결과가 얽히지 않았고, 딸린 것이 생기지 않았어야 함
        if (current == null || !current.TryGetValue(undo.Target, out var now) || !SeriesUndoPlanner.SamePages(now.Book, undo.Record))
            throw new IOException(Loc.T("찾은 뒤에 합친 폴더가 바뀌었다냥 — 다시 찾아 줘냥"));
        if (now.Held) throw new IOException(Loc.T("NekoManga 결과가 생긴 폴더라 풀지 않는다냥"));
        if (BookScanner.HasOtherContent(undo.Target)) throw new IOException(Loc.T("합친 폴더에 쪽 말고 다른 것이 생겨서 풀지 않는다냥"));
        if (undo.Volumes.Any(v => Occupied(v.Path))) throw new IOException(Loc.T("원래 권 자리에 같은 이름이 다시 생겼다냥 — 덮지 않는다냥"));
        var move = SeriesMoveOverride ?? File.Move;
        var created = new List<string>();
        var moved = new List<(string From, string To)>();
        try
        {
            // 없는 권 폴더만 만듦 (찌꺼기가 남은 권 폴더는 그 안으로)
            foreach (var volume in undo.Volumes)
                if (!Directory.Exists(volume.Path))
                {
                    Directory.CreateDirectory(volume.Path);
                    created.Add(volume.Path);
                }
            foreach (var file in undo.Record.Files)
            {
                var source = Path.Combine(undo.Target, file.Name);
                move(source, file.From);
                moved.Add((source, file.From));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // 옮긴 쪽을 거꾸로 합친 폴더로 되돌리고 만든 권 폴더는 비었으면 치움 (못 돌아온 쪽은 그 자리를 적음)
            var stranded = new List<string>();
            for (int i = moved.Count - 1; i >= 0; i--)
                try { move(moved[i].To, moved[i].From); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException) { stranded.Add(moved[i].To); }
            foreach (var folder in created)
                try { if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
                catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { }
            var left = string.Join(", ", stranded.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase));
            throw new IOException(stranded.Count == 0
                ? Loc.F($"{ex.Message} — 이 시리즈는 하나도 옮기지 않았다냥")
                : Loc.F($"풀다 멈췄는데 {stranded.Count}쪽을 합친 폴더로 되돌리지 못했다냥 — {left} 에 남아 있다냥 ({ex.Message})"), ex);
        }
        // 다 비운 합친 폴더만 치움 (찌꺼기가 남으면 둠)
        try { if (!Directory.EnumerateFileSystemEntries(undo.Target).Any()) Directory.Delete(undo.Target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return undo.Record with { UndoneAt = (NowOverride?.Invoke() ?? DateTime.Now).ToString("o") };
    }

    /// <summary>그 권 자리를 무엇이 차지했는지 (같은 이름의 파일, 또는 폴더 안의 쪽이나 찌꺼기 아닌 것 — 못 읽으면 차지한 셈)</summary>
    /// <remarks>찌꺼기 파일·폴더(__MACOSX 등)는 BookScanner의 정의를 그대로 씀 — 합치기가 남긴 권 폴더도 비어 있는 셈</remarks>
    private static bool Occupied(string path)
    {
        try
        {
            if (File.Exists(path)) return true;
            return Directory.Exists(path) && (BookScanner.ListPages(path).Count > 0 || BookScanner.HasOtherContent(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

}
