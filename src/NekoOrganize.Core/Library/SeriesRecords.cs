// 시리즈 합치기·풀기의 기록: 작가 폴더 .nekoorg 안의 series.json(합친 기록)·series-undone.json(푼 기록) — 기록의 꼴과 읽기·쓰기
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NekoOrganize.Core.Library;

/// <summary>합친 시리즈 하나의 기록 (풀면 series-undone.json으로 옮김)</summary>
/// <param name="Target">합친 폴더</param>
/// <param name="MergedAt">합친 시각</param>
/// <param name="Files">쪽마다 합친 폴더에서의 이름과 원래 자리(전체 경로)</param>
/// <param name="UndoneAt">푼 시각 (푼 기록에만 — series.json에는 안 적음)</param>
public sealed record SeriesRecord(string Target, string MergedAt, IReadOnlyList<SeriesFile> Files,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UndoneAt = null);

/// <summary>합친 쪽 하나</summary>
/// <param name="Name">합친 폴더에서의 이름</param>
/// <param name="From">원래 자리 (전체 경로)</param>
public sealed record SeriesFile(string Name, string From);

/// <summary>시리즈 기록 파일 읽기·쓰기 (임시 파일 뒤 교체, 깨진 파일은 지우지 않고 비켜 둠)</summary>
public static class SeriesRecords
{
    /// <summary>합친 기록 파일 이름</summary>
    public const string MergedFile = "series.json";   // loc:none

    /// <summary>푼 기록 파일 이름 (series.json에서 비켜 둔 기록)</summary>
    public const string UndoneFile = "series-undone.json";   // loc:none

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>기록 파일 하나를 읽음</summary>
    /// <param name="dir">기록 폴더 (작가 폴더의 .nekoorg)</param>
    /// <param name="file">MergedFile 또는 UndoneFile</param>
    /// <param name="broken">파일이 깨졌거나 칸이 빠진 기록이 있었는지</param>
    /// <returns>온전한 기록들 (없거나 깨진 파일이면 빈 목록, 칸이 빠진 기록은 뺌). 잠겨서 못 읽으면 던짐</returns>
    public static IReadOnlyList<SeriesRecord> Read(string dir, string file, out bool broken)
    {
        broken = false;
        var path = Path.Combine(dir, file);
        if (!File.Exists(path)) return [];
        List<SeriesRecord?>? read;
        try { read = JsonSerializer.Deserialize<List<SeriesRecord?>>(File.ReadAllText(path)); }
        catch (JsonException) { broken = true; return []; }
        // 빈 줄·칸이 빠진 기록은 빼고 깨졌다고 알림 (손으로 고친 기록 하나가 찾기 전체를 멈추지 않게)
        var whole = (read ?? []).OfType<SeriesRecord>().Where(IsWhole).ToList();
        broken = read == null || whole.Count != read.Count;
        return whole;
    }

    /// <summary>기록에 칸이 다 있는지 (Target·MergedAt·Files와 쪽마다 Name·From — 파일에서 빠진 칸은 null로 옴)</summary>
    private static bool IsWhole(SeriesRecord record) =>
        record is { Target: not null, MergedAt: not null, Files: not null } && record.Files.All(f => f is { Name: not null, From: not null });

    /// <summary>합친 기록을 series.json에 덧붙임 (깨진 파일은 비켜 둠)</summary>
    public static void AppendMerged(string dir, IReadOnlyCollection<SeriesRecord> added)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, MergedFile);
        var records = Read(dir, MergedFile, out bool broken).ToList();
        if (broken) SetAsideBroken(path);
        records.AddRange(added);
        ImgIo.WriteAllTextAtomic(path, JsonSerializer.Serialize(records, Json));
    }

    /// <summary>푼 기록을 series-undone.json에 덧붙이고 series.json에서 그 줄만 뺌 (푼 기록 먼저)</summary>
    /// <remarks>푼 기록 파일이 깨졌으면 비켜 둠. series.json이 깨졌으면 건드리지 않음 (다음 합치기가 비켜 둠)</remarks>
    public static void MarkUndone(string dir, IReadOnlyCollection<SeriesRecord> undone)
    {
        Directory.CreateDirectory(dir);
        var undonePath = Path.Combine(dir, UndoneFile);
        var all = Read(dir, UndoneFile, out bool broken).ToList();
        if (broken) SetAsideBroken(undonePath);
        all.AddRange(undone);
        ImgIo.WriteAllTextAtomic(undonePath, JsonSerializer.Serialize(all, Json));
        var records = Read(dir, MergedFile, out bool recordsBroken);
        if (recordsBroken) return;
        // 같은 자리·같은 시각의 기록만 뺌 (그 뒤에 다시 합친 기록은 남김)
        var left = records.Where(r => !undone.Any(u => string.Equals(u.Target, r.Target, StringComparison.OrdinalIgnoreCase) && u.MergedAt == r.MergedAt)).ToList();
        ImgIo.WriteAllTextAtomic(Path.Combine(dir, MergedFile), JsonSerializer.Serialize(left, Json));
    }

    /// <summary>깨진 기록 파일을 옆 이름으로 비켜 둠 (지우지 않음)</summary>
    private static void SetAsideBroken(string path) =>
        File.Move(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}"), overwrite: true);
}
