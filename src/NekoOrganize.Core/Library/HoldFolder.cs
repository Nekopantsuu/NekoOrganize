using System.Text.Json;

namespace NekoOrganize.Core.Library;

/// <summary>보관 폴더로 옮긴 작품 한 건의 기록 (보관 폴더의 moved.json)</summary>
/// <param name="From">원래 자리</param>
/// <param name="To">옮긴 자리</param>
/// <param name="Keeper">근거가 된 남는 작품의 자리</param>
/// <param name="Pages">옮긴 쪽 수</param>
/// <param name="Mode">"Folder"(폴더째) | "Files"(쪽 파일만)</param>
/// <param name="MovedAt">옮긴 시각 (ISO 8601)</param>
public sealed record MoveRecord(string From, string To, string Keeper, int Pages, string Mode, string MovedAt);

/// <summary>치울 작품을 보관 폴더(라이브러리 폴더 안의 _nekoorg\실행 시각)로 옮김</summary>
/// <remarks>
/// 지우지 않고 옮김 (같은 드라이브라 이름 바꾸기로 끝나고, 원래의 상대 경로를 그대로 둬 되돌리기 쉬움).
/// 작품 폴더에 쪽 말고 다른 것(다른 작품·딸린 파일·남길 작품·다른 라이브러리 폴더)이 있으면 쪽 파일만 옮김 (그것들이 딸려 가면 안 됨)
/// </remarks>
public static partial class HoldFolder
{
    /// <summary>기록 파일의 이름</summary>
    public const string RecordFile = "moved.json";
    /// <summary>탐색기가 다루는 경로 길이의 한도 (이 이상이면 열지도 옮기지도 못함)</summary>
    public const int MaxExplorerPath = 260;
    /// <summary>기록의 Mode: 폴더째 옮김</summary>
    public const string ModeFolder = "Folder";
    /// <summary>기록의 Mode: 쪽 파일만 옮김</summary>
    public const string ModeFiles = "Files";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>라이브러리 폴더의 보관 폴더 (실행마다의 폴더가 이 안에 생김)</summary>
    public static string RootOf(string libraryFolder) => Path.Combine(libraryFolder, BookScanner.HoldFolderName);

    /// <summary>이번 실행의 보관 폴더 경로 (폴더를 만들지는 않음)</summary>
    /// <param name="root">라이브러리 폴더</param>
    /// <param name="now">실행 시각</param>
    /// <returns>&lt;root&gt;\_nekoorg\&lt;yyyyMMdd-HHmmss&gt;</returns>
    public static string RunDir(string root, DateTime now) =>
        Path.Combine(RootOf(root), now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>작품이 옮겨 갈 자리 (라이브러리 폴더 기준 상대 경로를 그대로 둠)</summary>
    public static string TargetFor(Book book, string runDir) => Path.Combine(runDir, book.RelativePath);

    /// <summary>작품의 쪽이 찾았을 때 그대로인지 (이름·크기·수정 시각)</summary>
    /// <returns>그대로면 true. 쪽이 늘거나 줄거나 다시 쓰였거나 폴더가 없으면 false</returns>
    public static bool Unchanged(Book book)
    {
        try { return BookScanner.ListPages(book.Path).SequenceEqual(book.Pages); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    /// <summary>작품을 보관 폴더로 옮김</summary>
    /// <param name="book">치울 작품</param>
    /// <param name="keeper">근거가 된 남는 작품 (기록에 적음)</param>
    /// <param name="runDir">이번 실행의 보관 폴더 (book의 라이브러리 폴더 안)</param>
    /// <param name="now">옮긴 시각</param>
    /// <param name="keepInPlace">옮겨지면 안 되는 폴더들 (다른 라이브러리 폴더). 작품 폴더 안에 있으면 쪽 파일만 옮김</param>
    /// <returns>옮긴 기록 (moved.json에는 아직 안 적음 → AppendRecord)</returns>
    /// <remarks>못 옮기면 던짐 (자리가 이미 있음·경로가 너무 길어짐·파일이 잠김). 쪽 파일을 옮기다 실패하면 옮긴 것을 제자리로 되돌린 뒤 던짐</remarks>
    public static MoveRecord Move(Book book, Book keeper, string runDir, DateTime now, IEnumerable<string>? keepInPlace = null) =>
        Move(book, keeper, runDir, now, keepInPlace, File.Move);

    /// <summary>방금 옮긴 것을 제자리로 되돌림 (옮기고 보니 남길 작품이 같이 사라졌을 때)</summary>
    /// <param name="record">Move가 돌려준 기록</param>
    /// <param name="book">옮긴 작품</param>
    /// <returns>다 되돌렸으면 true</returns>
    public static bool Undo(MoveRecord record, Book book)
    {
        try
        {
            if (record.Mode == ModeFolder)
            {
                Retrying(() => Directory.Move(record.To, record.From));
                return true;
            }
            bool all = true;
            foreach (var page in book.Pages)
                try { Retrying(() => File.Move(Path.Combine(record.To, page.Name), Path.Combine(record.From, page.Name))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; }
            if (all && !Directory.EnumerateFileSystemEntries(record.To).Any()) Directory.Delete(record.To);
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>작품을 보관 폴더로 옮김 (파일을 옮기는 일은 moveFile이 함 — 시험이 실패를 지어 넣음)</summary>
    internal static MoveRecord Move(Book book, Book keeper, string runDir, DateTime now, IEnumerable<string>? keepInPlace, Action<string, string> moveFile) =>
        MoveTo(book, keeper, TargetFor(book, runDir), now, keepInPlace, moveFile);

    /// <summary>작품을 정해 준 자리로 옮김 (작가 폴더 방식의 완료·중복·학습)</summary>
    /// <param name="book">옮길 작품</param>
    /// <param name="keeper">근거가 된 남는 작품 (기록에 적음, 없으면 null)</param>
    /// <param name="target">옮겨 갈 자리 (작품 폴더가 될 경로)</param>
    /// <param name="now">옮긴 시각</param>
    /// <param name="keepInPlace">옮겨지면 안 되는 폴더들. 작품 폴더 안에 있으면 쪽 파일만 옮김</param>
    /// <returns>옮긴 기록 (기록 파일에는 아직 안 적음)</returns>
    /// <remarks>못 옮기면 던짐 (자리가 이미 있음·경로가 너무 길어짐·파일이 잠김). 쪽 파일을 옮기다 실패하면 옮긴 것을 제자리로 되돌린 뒤 던짐</remarks>
    public static MoveRecord MoveTo(Book book, Book? keeper, string target, DateTime now, IEnumerable<string>? keepInPlace = null) =>
        MoveTo(book, keeper, target, now, keepInPlace, File.Move);

    /// <summary>작품을 정해 준 자리로 옮김 (파일을 옮기는 일은 moveFile이 함 — 시험이 실패를 지어 넣음)</summary>
    internal static MoveRecord MoveTo(Book book, Book? keeper, string target, DateTime now, IEnumerable<string>? keepInPlace, Action<string, string> moveFile)
    {
        bool filesOnly = Check(book, keeper, target, keepInPlace);
        bool spotExists = Directory.Exists(target);
        if (!filesOnly)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Retrying(() => Directory.Move(book.Path, target));
            return new MoveRecord(book.Path, target, keeper?.Path ?? "", book.Pages.Count, ModeFolder, now.ToString("o"));
        }

        Directory.CreateDirectory(target);
        var moved = new List<string>();
        try
        {
            foreach (var page in book.Pages)
            {
                Retrying(() => moveFile(Path.Combine(book.Path, page.Name), Path.Combine(target, page.Name)));
                moved.Add(page.Name);
            }
        }
        catch (Exception ex)
        {
            // 옮긴 쪽을 제자리로 되돌림. 못 돌아온 쪽이 있으면 작품이 두 곳에 갈려 남음 → 어디에 남았는지 알림
            int stranded = 0;
            for (int i = moved.Count - 1; i >= 0; i--)
                try { Retrying(() => moveFile(Path.Combine(target, moved[i]), Path.Combine(book.Path, moved[i]))); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException) { stranded++; }
            if (stranded > 0)
                throw new IOException(Loc.F($"옮기다 멈췄는데 {stranded}쪽을 되돌리지 못했다냥 — {target} 에 남아 있다냥 ({ex.Message})"), ex);
            try { if (!spotExists && !Directory.EnumerateFileSystemEntries(target).Any()) Directory.Delete(target); } catch { }
            throw;
        }
        return new MoveRecord(book.Path, target, keeper?.Path ?? "", book.Pages.Count, ModeFiles, now.ToString("o"));
    }

    /// <summary>옮긴 기록 한 건을 이번 실행의 moved.json에 덧붙임 (임시 파일 뒤 교체)</summary>
    /// <remarks>있던 기록 파일이 깨졌으면 덮지 않고 .broken-&lt;시각&gt;으로 옮겨 둔 뒤 새로 시작함. 잠겼거나 못 쓰면 던짐 (잠긴 기록은 안 치움)</remarks>
    public static void AppendRecord(string runDir, MoveRecord record) => AppendRecords(runDir, [record]);

    /// <summary>옮긴 기록 여러 건을 moved.json에 한 번에 덧붙임 (기록 파일을 한 번만 다시 씀, 임시 파일 뒤 교체)</summary>
    /// <remarks>있던 기록 파일이 깨졌으면 덮지 않고 .broken-&lt;시각&gt;으로 옮겨 둔 뒤 새로 시작함. 잠겼거나 못 쓰면 던짐 (잠긴 기록은 안 치움)</remarks>
    public static void AppendRecords(string runDir, IReadOnlyCollection<MoveRecord> added)
    {
        var path = Path.Combine(runDir, RecordFile);
        var records = TryRead(path);
        if (records == null)
        {
            File.Move(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}"), overwrite: true);
            records = [];
        }
        records.AddRange(added);
        ImgIo.WriteAllTextAtomic(path, JsonSerializer.Serialize(records, JsonOpts));
    }

    /// <summary>옮기기 전 확인: 그 자리에 파일이 이미 있거나, 옮기면 경로가 탐색기의 한도를 넘게 되면 던짐 (아무것도 안 옮김)</summary>
    /// <param name="book">옮길 작품</param>
    /// <param name="keeper">근거가 된 남는 작품 (작품 폴더 안에 있으면 쪽 파일만 옮김)</param>
    /// <param name="target">옮겨 갈 자리</param>
    /// <param name="keepInPlace">옮겨지면 안 되는 폴더들</param>
    /// <param name="vacated">그 자리가 이번에 먼저 비워질 것이면 true (지금 있는 것은 없는 것으로 봄)</param>
    /// <returns>쪽 파일만 옮겨야 하면 true (폴더째 옮기면 안 되는 경우)</returns>
    internal static bool Check(Book book, Book? keeper, string target, IEnumerable<string>? keepInPlace, bool vacated = false)
    {
        // 그 자리에 파일이 이미 있으면 못 옮김. 폴더만 있으면 이번 실행이 안쪽 작품을 먼저 옮겨 생긴 자리 → 그 안에 쪽 파일을 넣음
        bool spotExists = !vacated && Directory.Exists(target);
        if (!vacated && (File.Exists(target) || (spotExists && Directory.EnumerateFiles(target).Any())))
            throw new IOException(Loc.T("보관 폴더에 같은 자리가 이미 있다냥"));
        // 폴더째 옮기면 안 되는 경우: 옮길 자리가 이미 있음, 라이브러리 폴더 자신이 작품, 옮길 자리·남길 작품·다른 라이브러리 폴더가 작품 폴더 안에 있음,
        // 작품 폴더에 쪽 말고 다른 것(다른 작품·딸린 파일)이 있음
        bool filesOnly = spotExists
                         || string.Equals(book.Path, book.Root, StringComparison.OrdinalIgnoreCase)
                         || IsUnder(target, book.Path)
                         || (keepInPlace ?? []).Concat(keeper is null ? [] : [keeper.Path]).Any(p => IsUnder(p, book.Path))
                         || BookScanner.HasOtherContent(book.Path);
        // 옮기면 경로가 탐색기의 한도를 넘게 되는 작품은 안 옮김 (열지도 되돌리지도 못하게 됨) — 폴더째면 안의 모든 파일(사이드카 포함), 쪽만이면 쪽 이름. 원래부터 넘던 작품은 그대로 옮김
        int longest = filesOnly ? 1 + book.Pages.Select(p => p.Name.Length).DefaultIfEmpty(0).Max() : LongestInside(book.Path);
        if (target.Length + longest >= MaxExplorerPath && book.Path.Length + longest < MaxExplorerPath)
            throw new IOException(Loc.F($"옮기면 경로가 {MaxExplorerPath}자를 넘어 탐색기로 못 연다냥 — 폴더 이름을 줄이고 다시 찾아 줘냥"));
        return filesOnly;
    }

    /// <summary>폴더 안 파일의 가장 긴 상대 경로 + 구분자 1 (숨김·점 폴더 포함, 링크는 안 따라감)</summary>
    private static int LongestInside(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        int root = Path.TrimEndingDirectorySeparator(folder).Length + 1;
        return 1 + Directory.EnumerateFiles(folder, "*", options).Select(f => f.Length - root).DefaultIfEmpty(0).Max();
    }

    /// <summary>다시 해 보기 전에 기다리는 시간 (ms)</summary>
    private static readonly int[] RetryWaitsMs = [100, 300];

    /// <summary>옮기기 하나를 함 — 다른 프로그램(동기화·백신)이 잠깐 쥔 것이면 잠시 뒤 다시 해 봄 (두 번까지)</summary>
    private static void Retrying(Action move)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                move();
                return;
            }
            catch (Exception ex) when (attempt < RetryWaitsMs.Length && Transient(ex))
            {
                Thread.Sleep(RetryWaitsMs[attempt]);
            }
        }
    }

    /// <summary>잠깐 막힌 것인지 (공유 위반·잠금 위반·접근 거부)</summary>
    private static bool Transient(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && (ex.HResult & 0xFFFF) is 5 or 32 or 33);   // 폴더째 옮기기의 접근 거부(5)는 IOException으로 옴

    /// <summary>이번 실행의 옮긴 기록을 읽음</summary>
    /// <returns>기록 목록. 파일이 없거나 깨졌으면 빈 목록</returns>
    /// <remarks>잠겼거나 권한이 없어 못 읽으면 던짐</remarks>
    public static IReadOnlyList<MoveRecord> ReadRecords(string runDir) =>
        TryRead(Path.Combine(runDir, RecordFile)) ?? [];

    /// <summary>기록 파일을 읽음</summary>
    /// <returns>기록 목록 (파일이 없으면 빈 목록). 내용이 깨졌으면(손으로 고쳐 빈 칸이 생긴 것도) null</returns>
    /// <remarks>잠김·권한으로 못 읽으면 그대로 던짐 (깨진 것이 아님)</remarks>
    private static List<MoveRecord>? TryRead(string path)
    {
        if (!File.Exists(path)) return [];
        var text = File.ReadAllText(path);
        try
        {
            var records = JsonSerializer.Deserialize<List<MoveRecord>>(text, JsonOpts);
            return records != null && records.All(r => r is { From: not null, To: not null }) ? records : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return null; }
    }

    /// <summary>path가 folder 안(아래)에 있는지</summary>
    private static bool IsUnder(string path, string folder)
    {
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(parent, StringComparison.OrdinalIgnoreCase);
    }
}
