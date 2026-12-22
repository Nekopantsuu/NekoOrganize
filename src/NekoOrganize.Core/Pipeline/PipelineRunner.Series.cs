// 시리즈 합치기(시험 중): 같은 폴더 안의 같은 제목의 권들을 찾고(찾기 — 아무것도 안 옮김), 고른 시리즈의 쪽을 한 폴더로 이어 옮김(정리)
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>시험용: 쪽 파일을 옮기는 일을 대신함 (실패를 지어 넣음)</summary>
    internal Action<string, string>? SeriesMoveOverride { get; set; }

    /// <summary>설정의 모음 폴더로 시리즈 후보를 찾음</summary>
    public Task<SeriesPlan> RunSeriesAsync(IProgress<JobProgress> progress, CancellationToken ct) =>
        RunSeriesAsync(ArtistLibrary.ParseRoots(settings.ArtistRoots), progress, ct);

    /// <summary>모음 폴더의 작가 폴더마다 시리즈 후보를 찾음 (아무것도 옮기지 않음)</summary>
    /// <param name="roots">모음 폴더들</param>
    /// <param name="progress">진행 보고</param>
    /// <returns>후보들 — 이름으로 묶고, 그림이 같은 권이 섞였는지는 지문으로 봄</returns>
    /// <remarks>시작할 수 없으면 PipelineRefusedException, 사용자 취소는 OperationCanceledException</remarks>
    public async Task<SeriesPlan> RunSeriesAsync(IReadOnlyList<string> roots, IProgress<JobProgress> progress, CancellationToken ct)
    {
        var (cx, artists) = PrepareArtist(roots, progress, ct);
        Report(cx, JobPhase.Scan, Loc.T("작품을 훑는 중이다냥…"), 0);
        var shelves = new List<(ArtistFolder Artist, IReadOnlyList<LanguageBook> Books)>();
        int seen = 0;
        foreach (var artist in artists)
        {
            ct.ThrowIfCancellationRequested();
            int before = seen;
            var books = LanguageScanner.Scan(artist, cx.Tags, _problems, found => Report(cx, JobPhase.Scan, Loc.F($"작품을 훑는 중이다냥… {before + found}편"), 0, often: true), ct, everyClass: true);
            seen += books.Count;
            shelves.Add((artist, books));
        }
        // 이름으로 먼저 묶고, 후보에 든 권만 지문을 뽑아 그림이 같은 권이 있는지 봄
        // 합친 기록과 푼 기록 (작가마다 한 번 읽음 — 못 읽으면 문제 줄, 그 작가는 풀기 줄이 없음)
        var history = shelves.ToDictionary(s => s.Artist.Path, s => ReadSeriesHistory(s.Artist.Path), StringComparer.OrdinalIgnoreCase);
        var byName = shelves.SelectMany(s => SeriesPlanner.Plan(s.Artist.Path, s.Books, _ => false, Exists, BookScanner.HasOtherContent)).ToList();
        var candidates = byName.SelectMany(g => g.Volumes.Select(v => v.Book)).ToList();
        // 가지치기 범위를 비운 공유 상태 — 일부 작품만 뽑으므로 다른 작품의 지문을 지우면 안 됨
        var prints = (await FingerprintAsync(ContextFor([], progress, ct), candidates)).ToDictionary(p => p.Book.Path, StringComparer.OrdinalIgnoreCase);
        bool SamePictures(IReadOnlyList<Book> books) =>
            DedupePlanner.Plan([.. books.Select(b => prints[b.Path])], settings.MinSharedPercent, ct).Groups.Count > 0;
        var groups = shelves.SelectMany(s => SeriesPlanner.Plan(s.Artist.Path, s.Books, SamePictures, Exists, BookScanner.HasOtherContent, history[s.Artist.Path].Undone)).ToList();
        groups.Sort((a, b) => string.Compare(a.Target, b.Target, StringComparison.OrdinalIgnoreCase));
        // 기록에서 찾은 합친 시리즈 (막힌 것도 까닭과 함께 보임)
        var undos = shelves.SelectMany(s => SeriesUndoPlanner.Plan(s.Artist.Path, history[s.Artist.Path].Records, s.Books, Exists, BookScanner.HasOtherContent, Occupied)).ToList();
        Report(cx, JobPhase.Plan, Loc.F($"다 찾았다냥 — 시리즈 {groups.Count}개"), 100);
        return new SeriesPlan(groups, SeriesPlan.BasisOf(roots, settings)) { Undos = undos };

        static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);
    }

    /// <summary>시리즈 계획에서 사용자가 고른 시리즈를 합침</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="chosen">그 계획의 시리즈 가운데 사용자가 고른 것 (합치면 안 되는 후보·그 계획에 없는 것은 건너뜀)</param>
    /// <param name="progress">시리즈 하나가 끝날 때마다 알림 (Item = 합친 자리, Error = 못 합친 까닭)</param>
    /// <returns>합친 시리즈 수·못 합친 수·쓴 기록 폴더</returns>
    /// <remarks>시리즈마다 한 덩어리: 합치기 직전에 작가 폴더를 다시 훑어 모든 권이 그대로일 때만 옮기고, 한 쪽이라도 못 옮기면 옮긴 쪽을 제자리로 되돌림.
    /// 쪽을 다 옮겨 빈 권 폴더만 지움. 계획을 만든 뒤 설정이 바뀌었으면 PipelineRefusedException</remarks>
    public Task<ApplyResult> ApplySeriesAsync(SeriesPlan plan, IReadOnlyList<SeriesGroup> chosen, IProgress<JobProgress> progress, CancellationToken ct) =>
        ApplySeriesAsync(plan, chosen, [], progress, ct);

    /// <summary>시리즈 계획에서 사용자가 고른 시리즈를 풀고(먼저) 합침</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="chosen">합칠 시리즈 (합치면 안 되는 후보·그 계획에 없는 것은 건너뜀)</param>
    /// <param name="undo">풀 합친 시리즈 (막힌 것·그 계획에 없는 것은 건너뜀)</param>
    /// <param name="progress">시리즈 하나가 끝날 때마다 알림 (Item = 합친 자리, Error = 못 한 까닭)</param>
    /// <returns>합치고 푼 수·못 한 수·쓴 기록 폴더</returns>
    /// <remarks>풀기도 시리즈마다 한 덩어리 (PipelineRunner.SeriesUndo.cs). 계획을 만든 뒤 설정이 바뀌었으면 PipelineRefusedException</remarks>
    public Task<ApplyResult> ApplySeriesAsync(SeriesPlan plan, IReadOnlyList<SeriesGroup> chosen, IReadOnlyList<SeriesUndo> undo, IProgress<JobProgress> progress, CancellationToken ct)
    {
        RefuseIfStale(plan.IsCurrentFor(settings));
        var picked = chosen.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var todo = plan.Groups.Where(g => !g.Blocked && picked.Contains(g)).ToList();
        var pickedUndo = undo.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var undoTodo = plan.Undos.Where(u => !u.Blocked && pickedUndo.Contains(u)).ToList();
        int total = undoTodo.Count + todo.Count, finished = 0;
        var dirs = new List<string>();
        var prints = FingerprintCache.Load(PrintsPath);
        try
        {
            var (undone, undoFailed) = UndoChosen(undoTodo, total, ref finished, dirs, prints, progress, ct);
            var (merged, failed) = MergeChosen(todo, total, ref finished, dirs, prints, progress, ct);
            return Task.FromResult(new ApplyResult(undone + merged, undoFailed + failed, [.. dirs.Distinct(StringComparer.OrdinalIgnoreCase)]));
        }
        finally
        {
            SaveMovedPrints(prints);   // 멈춰도 옮긴 쪽의 지문은 남김
        }
    }

    /// <summary>고른 시리즈를 작가마다 다시 훑고 하나씩 합침 (작가마다 끝에서 기록을 씀)</summary>
    /// <param name="total">이번 정리의 줄 수 (진행률)</param>
    /// <param name="finished">끝낸 줄 수 (진행률 — 같은 정리의 다른 줄과 같이 셈)</param>
    /// <returns>합친 수와 못 합친 수</returns>
    private (int Done, int Failed) MergeChosen(List<SeriesGroup> todo, int total, ref int finished, List<string> dirs, FingerprintCache prints,
        IProgress<JobProgress> progress, CancellationToken ct)
    {
        if (todo.Count == 0) return (0, 0);   // 합칠 것이 없으면 다시 훑지도 않음
        var rescan = ArtistRescanner(everyClass: true);
        int merged = 0, failed = 0;
        foreach (var byArtist in todo.GroupBy(g => g.Artist, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var current = rescan(byArtist.Key, ct);
            var done = new List<(SeriesGroup Group, SeriesRecord Record)>();
            try
            {
                foreach (var group in byArtist)
                {
                    ct.ThrowIfCancellationRequested();
                    string? error = null;
                    try
                    {
                        var record = MergeSeries(group, current);
                        done.Add((group, record));
                        // 합친 폴더도 판 폴더 안이라 작가 찾기가 다시 훑음 → 지문을 새 이름으로 옮겨 적음
                        prints.MoveFiles(record.Files.Select(f => (f.From, Path.Combine(record.Target, f.Name))));
                        merged++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        error = ex.Message;
                        failed++;
                    }
                    progress.Report(new JobProgress(JobPhase.Apply, error == null ? Loc.T("합쳤다냥") : Loc.T("합치지 못했다냥"), 100.0 * ++finished / total,
                        group.Target, Done: true, Error: error, MovedTo: error == null ? group.Target : null));
                }
            }
            finally
            {
                // 멈추거나 뜻밖의 예외여도 합친 것의 기록은 씀 (못 쓰면 그 줄에 경고 — 합친 것은 둠)
                if (done.Count > 0)
                {
                    var dir = Path.Combine(byArtist.Key, LanguageRecordFolder);
                    try
                    {
                        SeriesRecords.AppendMerged(dir, [.. done.Select(d => d.Record)]);
                        dirs.Add(dir);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        foreach (var (group, _) in done)
                            progress.Report(new JobProgress(JobPhase.Apply, Loc.T("합쳤다냥"), 100.0 * finished / total,
                                group.Target, Done: true, Warning: Loc.F($"옮겼지만 기록을 쓰지 못했다냥 — {ex.Message}"), MovedTo: group.Target));
                    }
                }
            }
        }
        return (merged, failed);
    }

    /// <summary>시리즈 하나의 쪽을 합친 폴더로 옮김</summary>
    /// <param name="group">합칠 시리즈</param>
    /// <param name="current">방금 다시 훑은 그 작가의 작품들 (작가 폴더를 못 찾았으면 null)</param>
    /// <returns>합친 기록</returns>
    /// <remarks>못 합치면 IOException — 옮긴 쪽은 제자리로 되돌린 뒤 (못 돌아온 쪽이 있으면 어디에 남았는지 적음)</remarks>
    private SeriesRecord MergeSeries(SeriesGroup group, Dictionary<string, LanguageBook>? current)
    {
        // 모든 권이 찾았을 때 그대로이고, NekoManga 결과가 얽히지 않았고, 딸린 것이 생기지 않았어야 함
        foreach (var volume in group.Volumes)
        {
            if (current == null || !current.TryGetValue(volume.Book.Path, out var now) || !now.Book.Pages.SequenceEqual(volume.Book.Pages))
                throw new IOException(Loc.T("찾은 뒤에 작품이 바뀌었다냥 — 다시 찾아 줘냥"));
            if (now.Held) throw new IOException(Loc.T("NekoManga 결과가 생긴 작품이라 옮기지 않는다냥"));
            if (BookScanner.HasOtherContent(volume.Book.Path)) throw new IOException(Loc.T("권 폴더에 쪽 말고 다른 것이 있다냥 — 합치지 않는다냥"));
        }
        if (Directory.Exists(group.Target) || File.Exists(group.Target))
            throw new IOException(Loc.T("가는 자리에 같은 이름이 이미 있다냥 — 덮지 않는다냥"));
        var names = SeriesPlanner.FileNames(group.Volumes);
        var move = SeriesMoveOverride ?? File.Move;
        var moved = new List<(string From, string To)>();
        Directory.CreateDirectory(group.Target);
        try
        {
            for (int v = 0; v < group.Volumes.Count; v++)
                foreach (var (from, to) in names[v])
                {
                    var source = Path.Combine(group.Volumes[v].Book.Path, from);
                    var target = Path.Combine(group.Target, to);
                    move(source, target);
                    moved.Add((source, target));
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // 옮긴 쪽을 거꾸로 되돌림
            int stranded = 0;
            for (int i = moved.Count - 1; i >= 0; i--)
                try { move(moved[i].To, moved[i].From); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException) { stranded++; }
            try { if (!Directory.EnumerateFileSystemEntries(group.Target).Any()) Directory.Delete(group.Target); } catch (IOException) { }
            throw new IOException(stranded == 0
                ? Loc.F($"{ex.Message} — 이 시리즈는 하나도 옮기지 않았다냥")
                : Loc.F($"옮기다 멈췄는데 {stranded}쪽을 되돌리지 못했다냥 — {group.Target} 에 남아 있다냥 ({ex.Message})"), ex);
        }
        // 쪽을 다 옮겨 빈 권 폴더만 치움 (사이드카·찌꺼기가 남은 폴더는 둠)
        foreach (var volume in group.Volumes)
            try { if (!Directory.EnumerateFileSystemEntries(volume.Book.Path).Any()) Directory.Delete(volume.Book.Path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var now2 = NowOverride?.Invoke() ?? DateTime.Now;
        return new SeriesRecord(group.Target, now2.ToString("o"), [.. moved.Select(m => new SeriesFile(Path.GetFileName(m.To), m.From))]);
    }
}
