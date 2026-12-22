// 작가 폴더 방식의 정리: 고른 줄을 묶음마다 한 덩어리로 완료·중복·학습에 옮기고 기록함 (옮기는 일은 HoldFolder)
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

public partial class PipelineRunner
{
    /// <summary>시험용: 작가 폴더 방식에서 작품을 옮기는 일을 이 함수가 대신함 (옮기다 실패하는 것을 지어 넣을 때)</summary>
    internal Func<Book, Book?, string, DateTime, MoveRecord>? ArtistMoveOverride { get; set; }

    /// <summary>정리 결과의 한 줄</summary>
    private sealed record ArtistLine(ArtistPlanItem Item, string? Error = null, string? Warning = null, string? MovedTo = null);

    /// <summary>옮기고 보니 남길 판이 바뀌었거나 없어짐 (그 묶음을 되돌리고 줄을 실패로 — 코드의 버그와 가름)</summary>
    private sealed class KeeperChangedException(string message) : Exception(message);

    /// <summary>작가 폴더 방식의 계획에서 사용자가 고른 줄을 옮김</summary>
    /// <param name="plan">찾기가 만든 계획</param>
    /// <param name="chosen">그 계획의 옮기는 줄 가운데 사용자가 고른 것 (다른 줄·그 계획에 없는 줄은 섞여 와도 건너뜀)</param>
    /// <param name="progress">줄 하나가 끝날 때마다 알림 (Item = 작품 폴더, Error = 못 옮긴 까닭). 기록을 못 쓴 줄은 경고를 한 번 더 알림</param>
    /// <returns>옮긴 수·못 옮긴 수·쓴 완료·중복·학습 폴더</returns>
    /// <remarks>
    /// 묶음마다 한 덩어리: 옮기기 전에 자리를 다 지어 확인하고(완료 이름 겹침·그 자리에 파일·260자면 아무것도 안 옮김), 한 줄이라도 못 옮기면 그 묶음에서 옮긴 것을 되돌리고 묶음의 모든 줄을 실패로 둠.
    /// 기록은 모아 두었다가 작가가 바뀌거나 쌓이면 기록 파일마다 한 번에 씀 (멈추거나 뜻밖의 예외여도 씀). 사용자 취소는 묶음과 묶음 사이에서만 먹음.
    /// 계획을 만든 뒤 설정이 바뀌었으면 PipelineRefusedException
    /// </remarks>
    public Task<ApplyResult> ApplyArtistAsync(ArtistPlan plan, IReadOnlyList<ArtistPlanItem> chosen, IProgress<JobProgress> progress, CancellationToken ct)
    {
        RefuseIfStale(plan.IsCurrentFor(settings));
        var picked = chosen.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var work = plan.Groups.Select(g => (Group: g, Todo: g.Items.Where(i => i.Moves && picked.Contains(i)).ToList())).Where(w => w.Todo.Count > 0).ToList();
        int total = work.Sum(w => w.Todo.Count), finished = 0, moved = 0, failed = 0;
        var dirs = new List<string>();
        var records = new ArtistRecords();
        var prints = FingerprintCache.Load(PrintsPath);
        try
        {
            foreach (var (group, todo) in work)
            {
                ct.ThrowIfCancellationRequested();
                if (records.Due(group.Artist)) WriteRecords();   // 다른 작가로 넘어가거나 많이 쌓이면 먼저 씀
                foreach (var line in ApplyGroup(group, todo, dirs, records))
                {
                    if (line.Error == null) moved++;
                    else failed++;
                    // 완료로 간 작품은 다음 찾기도 훑음 → 지문을 새 자리로 옮겨 적음 (중복·학습은 훑지 않아 옛 자리의 지문을 가지치기가 지움)
                    if (line.Error == null && line.MovedTo != null && line.Item.Action == ArtistAction.ToDone) prints.Rename(line.Item.Item.Book.Path, line.MovedTo);
                    progress.Report(new JobProgress(JobPhase.Apply, line.Error == null ? Loc.T("옮겼다냥") : Loc.T("옮기지 못했다냥"), 100.0 * ++finished / total,
                        line.Item.Item.Book.Path, Done: true, Error: line.Error, Warning: line.Warning, MovedTo: line.MovedTo));
                }
            }
        }
        finally
        {
            WriteRecords();   // 멈추거나 뜻밖의 예외여도 옮긴 것의 기록은 씀
            SaveMovedPrints(prints);
        }
        return Task.FromResult(new ApplyResult(moved, failed, dirs));

        // 쌓인 기록을 씀 → 못 쓴 기록의 줄에는 경고를 한 번 더 알림 (옮긴 것은 그대로)
        void WriteRecords()
        {
            foreach (var (item, movedTo, warning) in records.Write())
                progress.Report(new JobProgress(JobPhase.Apply, Loc.T("옮겼다냥"), 100.0 * finished / total,
                    item.Item.Book.Path, Done: true, Warning: warning, MovedTo: movedTo));
        }
    }

    /// <summary>묶음 하나를 한 덩어리로 옮김</summary>
    /// <param name="group">계획의 묶음</param>
    /// <param name="todo">그 묶음에서 고른 옮기는 줄</param>
    /// <param name="dirs">쓴 완료·중복·학습 폴더를 여기에 더함</param>
    /// <param name="records">옮긴 것의 기록을 여기에 모음 (나중에 한 번에 씀)</param>
    /// <returns>줄마다의 결과 (todo의 차례)</returns>
    /// <remarks>뜻밖의 예외(코드의 버그 등)는 묶음을 되돌린 뒤 올림 — 못 되돌린 것이 있으면 그 자리를 적은 IOException으로</remarks>
    private List<ArtistLine> ApplyGroup(ArtistGroup group, List<ArtistPlanItem> todo, List<string> dirs, ArtistRecords records)
    {
        var lines = new List<ArtistLine>();
        var go = new List<ArtistPlanItem>();
        var settled = SettledKeepers(group, todo);
        Book NowOf(ArtistPlanItem i) => settled.TryGetValue(i, out var there) ? there : i.Item.Book;
        foreach (var item in todo)
        {
            // 떠나는 판은 남길 판이 같이 완료로 가거나 이미 완료에 있을 때만 옮김 (완료에서 작품이 빠지거나 결과만 남아 원본을 잃지 않게)
            if (KeeperOf(group, item) is { Action: ArtistAction.ToDone } keeper && !todo.Contains(keeper) && !settled.ContainsKey(keeper))
                lines.Add(new ArtistLine(item, Error: item.Item.Kind == ShelfKind.Waiting
                    ? Loc.T("번역 결과를 완료로 옮기지 않아서 원본도 그대로 뒀다냥")
                    : Loc.T("남길 판을 완료로 옮기지 않아서 이 판도 그대로 뒀다냥")));
            else go.Add(item);
        }
        if (go.Count == 0) return InOrder(lines, todo);
        var keepers = go.Select(i => KeeperOf(group, i)).OfType<ArtistPlanItem>().Distinct().ToList();
        if (PreMoveProblem(group, go, keepers, NowOf) is { } problem)
            return InOrder([.. lines, .. go.Select(i => new ArtistLine(i, Error: problem))], todo);

        var artist = group.Artist;
        var specials = new[] { ArtistNames.DoneFolder, ArtistNames.DuplicateFolder, ArtistNames.TrainingFolder }.Select(n => Path.Combine(artist, n)).ToList();
        var keepInPlace = group.Items.Select(i => i.Item.Book.Root).Concat(specials).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var now = NowOverride?.Invoke() ?? DateTime.Now;
        var order = ArtistMoveOrder(go);
        // 완료를 떠나는 판의 자리는 이번에 먼저 비워짐
        var freed = order.Where(i => i.Item.Kind == ShelfKind.Done && i.Leaves).Select(i => i.Item.Book.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Dictionary<ArtistPlanItem, string> targets = [];
        string workDir;
        // 줄의 근거 판이 지금 있는 자리 (이번에 먼저 옮겼으면 그 자리, 앞선 정리에서 완료로 갔으면 완료의 자리)
        Book? KeeperNow(ArtistPlanItem item, IEnumerable<ArtistPlanItem> ahead)
        {
            var book = KeeperAt(item, ahead, targets);
            return ReferenceEquals(book, item.Keeper) && KeeperOf(group, item) is { } line ? NowOf(line) : book;
        }
        try
        {
            // 학습 작품 폴더는 학습으로 가는 줄이 있을 때만 (같은 이름의 다른 작품 폴더면 번호, 그 기록을 못 읽으면 이 묶음은 실패)
            workDir = go.Any(i => i.Action == ArtistAction.ToTraining)
                ? ArtistTargets.TrainingWorkFor(artist, ArtistTargets.WorkName(group.Items), [.. group.Items.Select(i => i.Item.Book.Path)],
                    dir => TrainingPairs.Load(dir)?.KnownPaths, Directory.Exists)
                : "";
            // 옮기기 전에 자리를 다 짓고 확인 (완료 이름 겹침·그 자리에 파일·260자) → 걸리면 아무것도 안 옮김
            targets = TargetsOf(order, workDir, freed);
            for (int i = 0; i < order.Count; i++)
                HoldFolder.Check(order[i].Item.Book, KeeperNow(order[i], order.Take(i)), targets[order[i]], keepInPlace, vacated: freed.Contains(targets[order[i]]));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return InOrder([.. lines, .. go.Select(i => new ArtistLine(i, Error: Loc.F($"{ex.Message} — 이 묶음은 하나도 옮기지 않았다냥")))], todo);
        }
        var created = NewFolders(targets.Values);
        var done = new List<(ArtistPlanItem Item, MoveRecord Record)>();
        try
        {
            foreach (var item in order)
            {
                // 근거 판이 이번에 먼저 옮겨졌으면 옮긴 자리로 알림 (원본 안의 결과가 빠진 뒤 원본을 폴더째 옮기게)
                var keeper = KeeperNow(item, done.Select(d => d.Item));
                done.Add((item, ArtistMoveOverride != null
                    ? ArtistMoveOverride(item.Item.Book, keeper, targets[item], now)
                    : HoldFolder.MoveTo(item.Item.Book, keeper, targets[item], now, keepInPlace)));
            }
            // 옮긴 뒤 남는 판이 그대로인지 (완료로 간 것은 옮긴 자리에서)
            foreach (var keeper in keepers)
            {
                var record = done.FirstOrDefault(d => ReferenceEquals(d.Item, keeper)).Record;
                if (!HoldFolder.Unchanged(record != null ? keeper.Item.Book with { Path = record.To } : NowOf(keeper)))
                    throw new KeeperChangedException(Loc.T("옮기고 보니 남길 판이 바뀌었거나 없어졌다냥"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeeperChangedException or System.Security.SecurityException)
        {
            // 이 묶음에서 옮긴 것을 거꾸로 되돌리고 묶음의 모든 줄을 실패로
            var stranded = UndoGroup(done, created);
            var why = stranded.Count == 0
                ? Loc.F($"{ex.Message} — 이 묶음은 하나도 옮기지 않았다냥")
                : Loc.F($"{ex.Message} — 되돌리지 못한 것이 있다냥: {string.Join(", ", stranded)}");
            return InOrder([.. lines, .. go.Select(i => new ArtistLine(i, Error: why))], todo);
        }
        catch (Exception ex)
        {
            // 뜻밖의 예외도 묶음을 반쯤 옮긴 채 두지 않음 → 되돌린 뒤 올림 (못 되돌린 것이 있으면 그 자리를 알림)
            var left = UndoGroup(done, created);
            if (left.Count > 0) throw new IOException(Loc.F($"{ex.Message} — 되돌리지 못한 것이 있다냥: {string.Join(", ", left)}"), ex);
            throw;
        }

        lines = RecordGroup(group, done, workDir, now, records, dirs, lines);
        return InOrder(lines, todo);
    }

    /// <summary>이 계획의 앞선 정리에서 이미 완료로 간 남길 판 (제자리에 없고 완료의 그 자리에 같은 쪽이 있음) → 완료의 것으로 봄</summary>
    /// <param name="group">계획의 묶음</param>
    /// <param name="todo">이번에 고른 줄</param>
    /// <returns>남길 판의 줄 → 완료에 있는 그 판</returns>
    private static Dictionary<ArtistPlanItem, Book> SettledKeepers(ArtistGroup group, List<ArtistPlanItem> todo)
    {
        var settled = new Dictionary<ArtistPlanItem, Book>(ReferenceEqualityComparer.Instance);
        foreach (var kept in todo.Select(i => KeeperOf(group, i)).OfType<ArtistPlanItem>().Distinct().Where(k => k.Action == ArtistAction.ToDone && !todo.Contains(k)))
        {
            var there = kept.Item.Book with { Path = ArtistTargets.DoneTarget(kept.Item), Root = Path.Combine(group.Artist, ArtistNames.DoneFolder) };
            if (!Directory.Exists(kept.Item.Book.Path) && HoldFolder.Unchanged(there)) settled[kept] = there;
        }
        return settled;
    }

    /// <summary>옮기기 전에 묶음 전체를 멈추게 하는 까닭 (하나라도 걸리면 아무것도 안 옮김)</summary>
    /// <param name="group">계획의 묶음</param>
    /// <param name="go">옮길 줄</param>
    /// <param name="keepers">그 줄들의 근거가 된 남는 판</param>
    /// <param name="nowOf">판이 지금 있는 자리 (앞선 정리에서 완료로 갔으면 완료의 것)</param>
    /// <returns>까닭 글 (없으면 null)</returns>
    private static string? PreMoveProblem(ArtistGroup group, List<ArtistPlanItem> go, List<ArtistPlanItem> keepers, Func<ArtistPlanItem, Book> nowOf)
    {
        // 찾았을 때 그대로인지 (옮길 판·근거가 된 남는 판)
        if (go.Concat(keepers).Any(i => !HoldFolder.Unchanged(nowOf(i))))
            return Loc.T("찾은 뒤에 작품이 바뀌었다냥 — 다시 찾아 줘냥");
        // 찾은 뒤에 NekoManga가 번역을 시작한 작품(안에 결과 폴더가 생김)은 옮기지 않음
        var known = group.Items.Select(i => i.Item.Book.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (go.Any(i => i.Item.Kind != ShelfKind.Result && NewResultInside(i.Item.Book.Path, known)))
            return Loc.T("찾은 뒤에 NekoManga 결과가 생겼다냥 — 다시 찾아 줘냥");
        // 떠날 판과 근거 판이 경로만 다른 같은 폴더면 아무것도 안 옮김 (정션·별칭으로 두 번 잡힌 것)
        if (go.Any(i => i.Keeper != null && FolderIdentity.Same(i.Item.Book.Path, i.Keeper.Path)))
            return Loc.T("남길 작품과 같은 폴더다냥 (경로만 다르다냥) — 옮기지 않는다냥");
        return null;
    }

    /// <summary>옮긴 묶음의 기록을 모으고 줄마다 결과를 더함 (기록은 모아 두었다가 한 번에 씀 — 못 쓰면 그 줄에 경고, 옮긴 것은 둠)</summary>
    /// <param name="group">계획의 묶음</param>
    /// <param name="done">옮긴 줄과 그 기록 (옮긴 차례)</param>
    /// <param name="workDir">학습 작품 폴더 (학습으로 간 줄이 없으면 빈 글)</param>
    /// <param name="now">옮긴 시각</param>
    /// <param name="records">완료·moved 기록을 모으는 곳</param>
    /// <param name="dirs">쓴 완료·중복·학습 폴더를 여기에 더함</param>
    /// <param name="lines">지금까지의 줄 결과</param>
    /// <returns>옮긴 줄의 결과까지 더한 줄 결과 (짝 기록을 못 쓰면 학습 줄에 경고)</returns>
    private static List<ArtistLine> RecordGroup(ArtistGroup group, List<(ArtistPlanItem Item, MoveRecord Record)> done, string workDir, DateTime now,
        ArtistRecords records, List<string> dirs, List<ArtistLine> lines)
    {
        var artist = group.Artist;
        var doneFolder = Path.Combine(artist, ArtistNames.DoneFolder);
        foreach (var (item, record) in done)
        {
            var folder = Path.Combine(artist, item.Action switch
            {
                ArtistAction.ToDone => ArtistNames.DoneFolder,
                ArtistAction.ToDuplicate => ArtistNames.DuplicateFolder,
                _ => ArtistNames.TrainingFolder,
            });
            if (item.Action == ArtistAction.ToDone)
                records.Done(artist, folder, item, new DoneEntry(Path.GetFileName(record.To), item.Item.Book.Class, record.From, now.ToString("o"), item.Item.Neko), record.To);
            else records.Moved(artist, folder, item, record);
            // 완료 바로 아래의 작품이 떠나면 완료 기록의 그 줄을 지움 (나중에 같은 이름 폴더가 판을 물려받지 않게)
            if (item.Item.Kind == ShelfKind.Done && string.Equals(Path.GetDirectoryName(item.Item.Book.Path), doneFolder, StringComparison.OrdinalIgnoreCase))
                records.Forget(artist, doneFolder, item, Path.GetFileName(item.Item.Book.Path), record.To);
            if (!dirs.Contains(folder, StringComparer.OrdinalIgnoreCase)) dirs.Add(folder);
            lines.Add(new ArtistLine(item, MovedTo: record.To));
        }
        if (done.Any(d => d.Item.Action == ArtistAction.ToTraining))
        {
            try { WritePairs(group, done, workDir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // 짝 기록만 못 씀 → 학습으로 간 줄에 알림
                var note = Loc.F($"학습 짝 기록을 쓰지 못했다냥 — {ex.Message}");
                lines = [.. lines.Select(l => l.Item.Action == ArtistAction.ToTraining && l.Error == null ? l with { Warning = l.Warning ?? note } : l)];
            }
        }
        return lines;
    }

    /// <summary>작가 폴더 방식에서 옮기는 차례</summary>
    /// <returns>① 완료를 떠나는 판 (같은 이름의 자리를 비움) ② 다른 옮길 작품 폴더 안에 든 것이 바깥 것보다 먼저 ③ 같으면 완료로 가는 판 먼저</returns>
    internal static IReadOnlyList<ArtistPlanItem> ArtistMoveOrder(IEnumerable<ArtistPlanItem> moves)
    {
        var list = moves.ToList();
        return [.. list.OrderBy(i => i.Item.Kind == ShelfKind.Done && i.Leaves ? 0 : 1)
                       .ThenByDescending(i => list.Count(o => !ReferenceEquals(o, i) && FolderPaths.IsUnder(i.Item.Book.Path, o.Item.Book.Path)))
                       .ThenBy(i => i.Action == ArtistAction.ToDone ? 0 : 1)];
    }

    /// <summary>묶음의 줄마다 옮겨 갈 자리를 옮기는 차례대로 미리 지음 (앞 줄이 잡은 자리는 뒤 줄이 피함)</summary>
    /// <param name="order">옮기는 차례 (ArtistMoveOrder)</param>
    /// <param name="workDir">학습 작품 폴더</param>
    /// <param name="freed">이번에 먼저 비워질 자리 (완료를 떠나는 판)</param>
    /// <remarks>완료에 같은 이름이 이미 있으면 IOException (덮지 않음). 중복·학습은 겹치면 번호를 붙임</remarks>
    private static Dictionary<ArtistPlanItem, string> TargetsOf(IReadOnlyList<ArtistPlanItem> order, string workDir, HashSet<string> freed)
    {
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Taken(string path) => claimed.Contains(path) || (!freed.Contains(path) && (Directory.Exists(path) || File.Exists(path)));
        var targets = new Dictionary<ArtistPlanItem, string>(ReferenceEqualityComparer.Instance);
        foreach (var item in order)
        {
            var target = TargetOf(item, workDir, Taken);
            claimed.Add(target);
            targets[item] = target;
        }
        return targets;
    }

    /// <summary>줄이 옮겨 갈 자리</summary>
    /// <remarks>완료에 같은 이름이 이미 있으면 던짐 (덮지 않음). 중복·학습은 겹치면 번호를 붙임</remarks>
    private static string TargetOf(ArtistPlanItem item, string workDir, Func<string, bool> taken)
    {
        if (item.Action != ArtistAction.ToDone)
            return item.Action == ArtistAction.ToDuplicate ? ArtistTargets.DuplicateTarget(item.Item, taken) : ArtistTargets.TrainingTarget(workDir, item.Item, taken);
        var target = ArtistTargets.DoneTarget(item.Item);
        if (taken(target)) throw new IOException(Loc.T("완료에 같은 이름이 이미 있다냥 — 덮지 않는다냥"));
        return target;
    }

    /// <summary>작품 폴더 안에 계획이 모르는 NekoManga 결과 폴더가 있는지 (이름이 _neko로 끝나거나 owner 기록이 있음 — 못 읽으면 있는 것으로 봄)</summary>
    /// <param name="known">계획의 묶음에 든 작품 경로들 (이미 아는 결과)</param>
    private static bool NewResultInside(string folder, HashSet<string> known)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return Directory.EnumerateDirectories(folder, "*", options).Any(d =>
                !known.Contains(d) && Path.GetFileName(d) != NekoResults.SidecarFolder
                && (NekoResults.IsResultFolder(Path.GetFileName(d)) || NekoResults.HasOwners(d) != false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return true; }
    }

    /// <summary>줄의 근거가 된 남는 판의 줄 (없으면 null)</summary>
    private static ArtistPlanItem? KeeperOf(ArtistGroup group, ArtistPlanItem item) =>
        item.Keeper == null ? null : group.Items.FirstOrDefault(i => ReferenceEquals(i.Item.Book, item.Keeper));

    /// <summary>줄의 근거 판 — 이 묶음에서 앞서 옮겨졌으면 옮긴 자리로</summary>
    /// <param name="ahead">이 줄보다 먼저 옮기는(옮긴) 줄들</param>
    private static Book? KeeperAt(ArtistPlanItem item, IEnumerable<ArtistPlanItem> ahead, IReadOnlyDictionary<ArtistPlanItem, string> targets) =>
        item.Keeper is { } k && ahead.FirstOrDefault(a => ReferenceEquals(a.Item.Book, k)) is { } moved ? k with { Path = targets[moved] } : item.Keeper;

    /// <summary>옮기기 전에 없던 폴더들 (자리와 그 부모, 안쪽부터) — 되돌릴 때 이 묶음이 만든 빈 폴더만 치우게</summary>
    private static List<string> NewFolders(IEnumerable<string> targets)
    {
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets)
            for (var dir = target; dir != null && !Directory.Exists(dir) && created.Add(dir); dir = Path.GetDirectoryName(dir)) { }
        return [.. created.OrderByDescending(d => d.Length)];
    }

    /// <summary>이 묶음에서 옮긴 것을 거꾸로 되돌리고, 이 묶음이 만든 폴더 가운데 빈 것을 치움 (미리 있던 폴더는 안 건드림)</summary>
    /// <returns>되돌리지 못한 자리들</returns>
    private static List<string> UndoGroup(List<(ArtistPlanItem Item, MoveRecord Record)> done, IReadOnlyList<string> created)
    {
        var stranded = new List<string>();
        for (int i = done.Count - 1; i >= 0; i--)
        {
            var (item, record) = done[i];
            if (!HoldFolder.Undo(record, item.Item.Book)) stranded.Add(record.To);
        }
        foreach (var dir in created)
            try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // 못 치운 빈 폴더는 둠
        return stranded;
    }

    /// <summary>학습 묶음의 판과 쪽 짝을 기록에 덧붙임 (이번에 학습으로 옮긴 검열판의 짝만)</summary>
    private static void WritePairs(ArtistGroup group, List<(ArtistPlanItem Item, MoveRecord Record)> done, string workDir)
    {
        var training = done.Where(d => d.Item.Action == ArtistAction.ToTraining).ToList();
        string? FolderOf(ArtistPlanItem i) => training.FirstOrDefault(d => ReferenceEquals(d.Item, i)).Record is { } r ? Path.GetRelativePath(workDir, r.To) : null;
        var sets = group.Pairs.Where(p => training.Any(d => ReferenceEquals(d.Item, group.Items[p.Censored]))).ToList();
        var versions = new List<PairVersion>();
        void Add(ArtistPlanItem i)
        {
            if (versions.Any(v => string.Equals(v.Id, i.Item.Book.Path, StringComparison.OrdinalIgnoreCase))) return;
            bool uncensored = i.Item.Kind == ShelfKind.Waiting;
            versions.Add(new PairVersion(i.Item.Book.Path, FolderOf(i), i.Item.Book.Path, uncensored ? "uncensored" : "censored", TrainingPairs.KindOf(i.Item.Book, uncensored), i.Item.Origin, i.Item.Book.Class.ToString()));
        }
        foreach (var (item, _) in training) Add(item);
        foreach (var p in sets) { Add(group.Items[p.Censored]); Add(group.Items[p.Uncensored]); }
        var pairSets = sets.Select(p =>
        {
            Book c = group.Items[p.Censored].Item.Book, u = group.Items[p.Uncensored].Item.Book;
            return new PairSet(c.Path, u.Path, p.Match.Matched, p.Match.DiffRate, [.. p.Match.Pairs.Select((x, k) => new PairPage(c.Pages[x.X].Name, u.Pages[x.Y].Name, p.Distances?[k]))]);
        });
        // 묶음의 판들을 다 적어 둠 → 다음 실행이 같은 이름의 다른 작품과 가름
        TrainingPairs.Merge(workDir, Path.GetFileName(workDir), versions, pairSets, group.Items.Select(i => i.Item.Book.Path));
    }

    /// <summary>결과 줄을 고른 줄의 차례로</summary>
    private static List<ArtistLine> InOrder(List<ArtistLine> lines, List<ArtistPlanItem> todo) =>
        [.. todo.Select(t => lines.First(l => ReferenceEquals(l.Item, t)))];
}
