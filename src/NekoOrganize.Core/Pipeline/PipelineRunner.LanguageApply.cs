using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

// 언어로 나누기(시험 중)의 정리: 사용자가 고른 줄의 작품을 읽은 언어의 자리로 옮김 (덮지 않음, 지우지 않음)
public partial class PipelineRunner
{
    /// <summary>언어로 나누기가 옮긴 것을 적는 폴더의 이름 (작가 폴더 안 — 점 폴더라 훑지 않음, 그 안의 moved.json)</summary>
    public const string LanguageRecordFolder = ".nekoorg";   // loc:none

    /// <summary>언어로 나누기의 계획에서 사용자가 고른 줄을 옮김</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="chosen">그 계획의 옮기는 줄 가운데 사용자가 고른 것 (확인 필요 줄·그 계획에 없는 줄은 섞여 와도 건너뜀)</param>
    /// <param name="progress">줄 하나가 끝날 때마다 알림 (Item = 작품 폴더, Error = 못 옮긴 까닭). 기록을 못 쓴 줄은 경고를 한 번 더 알림</param>
    /// <returns>옮긴 수·못 옮긴 수·쓴 기록 폴더</returns>
    /// <remarks>
    /// 옮기기 직전에 작가 폴더를 다시 훑어, 작품의 쪽이 찾았을 때 그대로이고 NekoManga 결과가 얽히지 않았을 때만 옮김. 가는 자리에 같은 이름이 있으면 그 줄은 실패.
    /// 기록은 작가마다 한 번에 씀 (멈춰도 씀). 계획을 만든 뒤 설정이 바뀌었으면 PipelineRefusedException
    /// </remarks>
    public Task<ApplyResult> ApplyLanguageAsync(LanguagePlan plan, IReadOnlyList<LanguageItem> chosen, IProgress<JobProgress> progress, CancellationToken ct)
    {
        if (!plan.IsCurrentFor(settings))
            throw new PipelineRefusedException(Loc.T("찾은 뒤에 라이브러리 폴더나 설정이 바뀌었다냥 — 지금 목록으로는 정리하지 않는다냥. 다시 찾아 줘냥"));
        var picked = chosen.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var todo = plan.Items.Where(i => i.Moves && picked.Contains(i)).ToList();
        var problems = new List<ScanProblem>();
        var tags = NameTags.From(settings);
        var artists = ArtistLibrary.Find(ArtistLibrary.ParseRoots(settings.ArtistRoots), ArtistNames.From(settings), problems)
            .GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var cache = LanguageCache.Load(Path.Combine(CacheDirOverride ?? AppSettings.CacheDir, "languages.json"));   // loc:none
        int finished = 0, moved = 0, failed = 0;
        var dirs = new List<string>();
        try
        {
            foreach (var group in todo.GroupBy(i => i.Artist, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                // 지금의 작품들 (작가 폴더가 없어졌으면 null → 그 작가의 줄은 전부 실패)
                var current = artists.TryGetValue(group.Key, out var artist)
                    ? LanguageScanner.Scan(artist, tags, problems, null, ct).ToDictionary(b => b.Book.Path, StringComparer.OrdinalIgnoreCase)
                    : null;
                var done = new List<(LanguageItem Item, MoveRecord Record)>();
                try
                {
                    foreach (var item in group)
                    {
                        ct.ThrowIfCancellationRequested();
                        string? error = null;
                        try
                        {
                            var record = MoveLanguageItem(item, current, done);
                            done.Add((item, record));
                            cache.Rename(record.From, record.To);
                            moved++;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                        {
                            error = ex.Message;
                            failed++;
                        }
                        progress.Report(new JobProgress(JobPhase.Apply, error == null ? Loc.T("옮겼다냥") : Loc.T("옮기지 못했다냥"), 100.0 * ++finished / todo.Count,
                            item.Book.Path, Done: true, Error: error, MovedTo: error == null ? item.Target : null));
                    }
                }
                finally
                {
                    WriteRecords(group.Key, done);   // 멈추거나 뜻밖의 예외여도 옮긴 것의 기록은 씀
                }
            }
        }
        finally
        {
            cache.Save();
        }
        return Task.FromResult(new ApplyResult(moved, failed, dirs));

        // 이 작가에서 옮긴 것을 기록 파일에 한 번에 씀 → 못 쓰면 그 줄들에 경고를 한 번 더 알림 (옮긴 것은 그대로)
        void WriteRecords(string artistPath, List<(LanguageItem Item, MoveRecord Record)> done)
        {
            if (done.Count == 0) return;
            var dir = Path.Combine(artistPath, LanguageRecordFolder);
            try
            {
                Directory.CreateDirectory(dir);
                HoldFolder.AppendRecords(dir, [.. done.Select(d => d.Record)]);
                dirs.Add(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                foreach (var (item, record) in done)
                    progress.Report(new JobProgress(JobPhase.Apply, Loc.T("옮겼다냥"), 100.0 * finished / todo.Count,
                        item.Book.Path, Done: true, Warning: Loc.F($"옮겼지만 기록을 쓰지 못했다냥 — {ex.Message}"), MovedTo: record.To));
            }
        }
    }

    /// <summary>줄 하나의 작품을 옮김</summary>
    /// <param name="item">옮기는 줄</param>
    /// <param name="current">방금 다시 훑은 그 작가의 작품들 (작가 폴더를 못 찾았으면 null)</param>
    /// <param name="done">이번 실행이 이 작가에서 먼저 옮긴 것 (그것이 만든 자리는 남의 것이 아님)</param>
    /// <returns>옮긴 기록</returns>
    /// <remarks>못 옮기면 IOException (찾은 뒤 바뀜·NekoManga 결과가 얽힘·그 자리에 같은 이름이 있음·경로가 너무 길어짐·파일이 잠김)</remarks>
    private MoveRecord MoveLanguageItem(LanguageItem item, Dictionary<string, LanguageBook>? current, List<(LanguageItem Item, MoveRecord Record)> done)
    {
        // 작품이 없어졌거나 쪽이 달라졌으면 읽은 언어를 못 믿음
        if (current == null || !current.TryGetValue(item.Book.Path, out var now) || !now.Book.Pages.SequenceEqual(item.Book.Pages))
            throw new IOException(Loc.T("찾은 뒤에 작품이 바뀌었다냥 — 다시 찾아 줘냥"));
        // 찾은 뒤에 번역을 시작했으면 원본을 옮기지 않음
        if (now.Held)
            throw new IOException(Loc.T("NekoManga 결과가 생긴 작품이라 옮기지 않는다냥"));
        var target = item.Target!;
        // 그 자리에 이미 있는 것은 덮지도 섞지도 않음 — 이번 실행이 이 작품의 안쪽 작품을 먼저 옮겨 생긴 폴더만 봐줌
        bool ours = done.Any(d => IsInside(d.Record.To, target) && IsInside(d.Record.From, item.Book.Path));
        if (File.Exists(target) || (Directory.Exists(target) && !(ours && !Directory.EnumerateFiles(target).Any())))
            throw new IOException(Loc.T("가는 자리에 같은 이름이 이미 있다냥 — 덮지 않는다냥"));
        return HoldFolder.MoveTo(item.Book, null, target, NowOverride?.Invoke() ?? DateTime.Now);
    }
}
