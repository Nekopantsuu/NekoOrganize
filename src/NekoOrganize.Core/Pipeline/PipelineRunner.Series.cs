using System.Text.Json;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

/// <summary>합친 시리즈 하나의 기록 (되돌릴 때 봄)</summary>
/// <param name="Target">합친 폴더</param>
/// <param name="MergedAt">합친 시각</param>
/// <param name="Files">쪽마다 합친 폴더에서의 이름과 원래 자리(전체 경로)</param>
public sealed record SeriesRecord(string Target, string MergedAt, IReadOnlyList<SeriesFile> Files);

/// <summary>합친 쪽 하나</summary>
/// <param name="Name">합친 폴더에서의 이름</param>
/// <param name="From">원래 자리 (전체 경로)</param>
public sealed record SeriesFile(string Name, string From);

// 시리즈 합치기(시험 중): 같은 폴더 안의 같은 제목의 권들을 찾고(찾기 — 아무것도 안 옮김), 고른 시리즈의 쪽을 한 폴더로 이어 옮김(정리)
public partial class PipelineRunner
{
    /// <summary>시리즈 합치기의 기록 파일 이름 (작가 폴더의 .nekoorg 안)</summary>
    public const string SeriesRecordFile = "series.json";   // loc:none

    /// <summary>시험용: 쪽 파일을 옮기는 일을 대신함 (실패를 지어 넣음)</summary>
    internal Action<string, string>? SeriesMoveOverride { get; set; }

    private static readonly JsonSerializerOptions SeriesJson = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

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
        var byName = shelves.SelectMany(s => SeriesPlanner.Plan(s.Artist.Path, s.Books, _ => false, Exists, BookScanner.HasOtherContent)).ToList();
        var candidates = byName.SelectMany(g => g.Volumes.Select(v => v.Book)).ToList();
        // 가지치기 범위를 비운 공유 상태 — 일부 작품만 뽑으므로 다른 작품의 지문을 지우면 안 됨
        var prints = (await FingerprintAsync(ContextFor([], progress, ct), candidates)).ToDictionary(p => p.Book.Path, StringComparer.OrdinalIgnoreCase);
        bool SamePictures(IReadOnlyList<Book> books) =>
            DedupePlanner.Plan([.. books.Select(b => prints[b.Path])], settings.MinSharedPercent, ct).Groups.Count > 0;
        var groups = shelves.SelectMany(s => SeriesPlanner.Plan(s.Artist.Path, s.Books, SamePictures, Exists, BookScanner.HasOtherContent)).ToList();
        groups.Sort((a, b) => string.Compare(a.Target, b.Target, StringComparison.OrdinalIgnoreCase));
        Report(cx, JobPhase.Plan, Loc.F($"다 찾았다냥 — 시리즈 {groups.Count}개"), 100);
        return new SeriesPlan(groups, SeriesPlan.BasisOf(roots, settings));

        static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);
    }

    /// <summary>시리즈 계획에서 사용자가 고른 시리즈를 합침</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="chosen">그 계획의 시리즈 가운데 사용자가 고른 것 (합치면 안 되는 후보·그 계획에 없는 것은 건너뜀)</param>
    /// <param name="progress">시리즈 하나가 끝날 때마다 알림 (Item = 합친 자리, Error = 못 합친 까닭)</param>
    /// <returns>합친 시리즈 수·못 합친 수·쓴 기록 폴더</returns>
    /// <remarks>시리즈마다 한 덩어리: 합치기 직전에 작가 폴더를 다시 훑어 모든 권이 그대로일 때만 옮기고, 한 쪽이라도 못 옮기면 옮긴 쪽을 제자리로 되돌림.
    /// 쪽을 다 옮겨 빈 권 폴더만 지움. 계획을 만든 뒤 설정이 바뀌었으면 PipelineRefusedException</remarks>
    public Task<ApplyResult> ApplySeriesAsync(SeriesPlan plan, IReadOnlyList<SeriesGroup> chosen, IProgress<JobProgress> progress, CancellationToken ct)
    {
        if (!plan.IsCurrentFor(settings))
            throw new PipelineRefusedException(Loc.T("찾은 뒤에 라이브러리 폴더나 설정이 바뀌었다냥 — 지금 목록으로는 정리하지 않는다냥. 다시 찾아 줘냥"));
        var picked = chosen.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var todo = plan.Groups.Where(g => !g.Blocked && picked.Contains(g)).ToList();
        var problems = new List<ScanProblem>();
        var tags = NameTags.From(settings);
        var artists = ArtistLibrary.Find(ArtistLibrary.ParseRoots(settings.ArtistRoots), ArtistNames.From(settings), problems)
            .GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        int finished = 0, merged = 0, failed = 0;
        var dirs = new List<string>();
        foreach (var byArtist in todo.GroupBy(g => g.Artist, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var current = artists.TryGetValue(byArtist.Key, out var artist)
                ? LanguageScanner.Scan(artist, tags, problems, null, ct, everyClass: true).ToDictionary(b => b.Book.Path, StringComparer.OrdinalIgnoreCase)
                : null;
            var done = new List<(SeriesGroup Group, SeriesRecord Record)>();
            try
            {
                foreach (var group in byArtist)
                {
                    ct.ThrowIfCancellationRequested();
                    string? error = null;
                    try
                    {
                        done.Add((group, MergeSeries(group, current)));
                        merged++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        error = ex.Message;
                        failed++;
                    }
                    progress.Report(new JobProgress(JobPhase.Apply, error == null ? Loc.T("합쳤다냥") : Loc.T("합치지 못했다냥"), 100.0 * ++finished / todo.Count,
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
                        AppendSeriesRecords(dir, [.. done.Select(d => d.Record)]);
                        dirs.Add(dir);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        foreach (var (group, _) in done)
                            progress.Report(new JobProgress(JobPhase.Apply, Loc.T("합쳤다냥"), 100.0 * finished / todo.Count,
                                group.Target, Done: true, Warning: Loc.F($"옮겼지만 기록을 쓰지 못했다냥 — {ex.Message}"), MovedTo: group.Target));
                    }
                }
            }
        }
        return Task.FromResult(new ApplyResult(merged, failed, dirs));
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

    /// <summary>합친 기록을 작가 폴더의 기록 파일에 덧붙임 (임시 파일 뒤 교체, 깨진 기록은 비켜 둠)</summary>
    private static void AppendSeriesRecords(string dir, IReadOnlyCollection<SeriesRecord> added)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, SeriesRecordFile);
        var records = ReadSeriesRecords(dir, out bool broken).ToList();
        if (broken) File.Move(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}"), overwrite: true);
        records.AddRange(added);
        ImgIo.WriteAllTextAtomic(path, JsonSerializer.Serialize(records, SeriesJson));
    }

    /// <summary>작가 폴더의 시리즈 합친 기록을 읽음</summary>
    /// <param name="dir">기록 폴더 (작가 폴더의 .nekoorg)</param>
    /// <param name="broken">기록 파일이 깨졌는지</param>
    /// <returns>기록들 (없거나 깨졌으면 빈 목록). 잠겨서 못 읽으면 던짐</returns>
    public static IReadOnlyList<SeriesRecord> ReadSeriesRecords(string dir, out bool broken)
    {
        broken = false;
        var path = Path.Combine(dir, SeriesRecordFile);
        if (!File.Exists(path)) return [];
        try { return JsonSerializer.Deserialize<List<SeriesRecord>>(File.ReadAllText(path)) ?? []; }
        catch (JsonException) { broken = true; return []; }
    }
}
