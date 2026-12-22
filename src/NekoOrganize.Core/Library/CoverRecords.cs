// 표지 걷기의 기록: 작가 폴더 .nekoorg 안의 covers.json — 기록의 꼴과 읽기·쓰기
using System.Text.Json;

namespace NekoOrganize.Core.Library;

/// <summary>걷은 표지 하나의 기록</summary>
/// <param name="Folder">그때의 작품 폴더</param>
/// <param name="Aside">걷은 파일을 옮겨 둔 폴더 (전체 경로)</param>
/// <param name="Files">옮긴 파일 이름들</param>
/// <param name="SystemCleared">걷으며 폴더의 시스템 속성을 뗐는지</param>
/// <param name="Key">표식의 열쇠</param>
/// <param name="RemovedAt">걷은 시각 (ISO 8601 "o")</param>
public sealed record CoverRemoval(string Folder, string Aside, IReadOnlyList<string> Files, bool SystemCleared, string Key, string RemovedAt);

/// <summary>표지 기록 파일 읽기·쓰기 (임시 파일 뒤 교체, 깨진 파일은 지우지 않고 비켜 둠)</summary>
public static class CoverRecords
{
    /// <summary>기록 파일 이름</summary>
    public const string FileName = "covers.json";   // loc:none

    /// <summary>걷은 파일을 옮겨 두는 폴더 이름 (기록 폴더 아래)</summary>
    public const string AsideFolder = "covers";   // loc:none

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>기록 파일을 읽음</summary>
    /// <param name="dir">기록 폴더 (작가 폴더의 .nekoorg)</param>
    /// <param name="broken">파일이 깨졌거나 칸이 빠진 기록이 있었는지</param>
    /// <returns>온전한 기록들 (없거나 깨진 파일이면 빈 목록, 칸이 빠진 기록은 뺌). 잠겨서 못 읽으면 던짐</returns>
    public static IReadOnlyList<CoverRemoval> Read(string dir, out bool broken)
    {
        broken = false;
        var path = Path.Combine(dir, FileName);
        if (!File.Exists(path)) return [];
        List<CoverRemoval?>? read;
        try { read = JsonSerializer.Deserialize<List<CoverRemoval?>>(File.ReadAllText(path)); }
        catch (JsonException) { broken = true; return []; }
        // 빈 줄·칸이 빠진 기록은 빼고 깨졌다고 알림
        var whole = (read ?? []).OfType<CoverRemoval>().Where(IsWhole).ToList();
        broken = read == null || whole.Count != read.Count;
        return whole;
    }

    /// <summary>기록에 칸이 다 있는지 (파일에서 빠진 칸은 null로 옴)</summary>
    private static bool IsWhole(CoverRemoval r) =>
        r is { Folder: not null, Aside: not null, Files: not null, Key: not null, RemovedAt: not null } && r.Files.All(f => f != null);

    /// <summary>걷은 기록을 covers.json에 덧붙임 (폴더를 만들고, 깨진 파일은 비켜 둠)</summary>
    /// <param name="dir">기록 폴더</param>
    /// <param name="added">덧붙일 기록들</param>
    public static void Append(string dir, IReadOnlyCollection<CoverRemoval> added)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName);
        var records = Read(dir, out bool broken).ToList();
        if (broken) SetAsideBroken(path);
        records.AddRange(added);
        ImgIo.WriteAllTextAtomic(path, JsonSerializer.Serialize(records, Json));
    }

    /// <summary>깨진 기록 파일을 옆 이름으로 비켜 둠 (지우지 않음)</summary>
    private static void SetAsideBroken(string path) =>
        File.Move(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}"), overwrite: true);
}
