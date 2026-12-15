// 완료 폴더의 기록: 작품마다 판·원래 자리를 적어 다음 찾기에서 판을 앎 (완료\.nekoorg.json)
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NekoOrganize.Core.Library;

/// <summary>완료 폴더에 든 작품 하나의 기록</summary>
/// <param name="Folder">완료 폴더 바로 아래의 작품 폴더 이름</param>
/// <param name="Class">완료로 들어올 때의 판</param>
/// <param name="From">들어오기 전의 전체 경로</param>
/// <param name="MovedAt">들어온 시각 ("o" 꼴)</param>
/// <param name="Neko">NekoManga 결과였는지 (무검열 원본이 더 기다리지 않는 근거)</param>
public sealed record DoneEntry(string Folder, BookClass Class, string From, string MovedAt, bool Neko = false);

/// <summary>완료 폴더의 기록 파일을 읽고 씀</summary>
public static class DoneShelf
{
    /// <summary>기록 파일의 이름 (점 파일 — 훑을 때 쪽이 아님)</summary>
    public const string RecordFile = ".nekoorg.json";   // loc:none

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>완료 폴더의 기록을 읽음</summary>
    /// <param name="broken">기록 파일이 있는데 깨졌으면 true (빈 것을 돌려줌 — 부르는 쪽이 알림)</param>
    /// <returns>작품 폴더 이름(대소문자 무시) → 기록</returns>
    /// <remarks>잠겼거나 권한이 없어 못 읽으면 던짐</remarks>
    public static IReadOnlyDictionary<string, DoneEntry> Load(string doneFolder, out bool broken)
    {
        var entries = TryRead(Path.Combine(doneFolder, RecordFile));
        broken = entries == null;
        var map = new Dictionary<string, DoneEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries ?? []) map[entry.Folder] = entry;
        return map;
    }

    /// <summary>기록을 한 번에 고침: 지울 작품 폴더 이름의 줄을 먼저 지우고 새 줄을 더함 (같은 이름의 옛 줄은 바꿔 씀, 기록 파일을 한 번만 다시 씀)</summary>
    /// <param name="doneFolder">완료 폴더</param>
    /// <param name="remove">완료를 떠난 작품 폴더 이름들</param>
    /// <param name="add">완료로 들어온 작품의 기록</param>
    /// <remarks>있던 기록이 깨졌으면 덮지 않고 .broken-&lt;시각&gt;으로 옮겨 둔 뒤 새로 시작함. 잠겼거나 못 쓰면 던짐 (잠긴 기록은 안 치움). 기록이 없고 더할 것도 없으면 안 만듦</remarks>
    public static void Update(string doneFolder, IReadOnlyCollection<string> remove, IReadOnlyCollection<DoneEntry> add)
    {
        var path = Path.Combine(doneFolder, RecordFile);
        if (add.Count == 0 && !File.Exists(path)) return;
        var entries = TryRead(path);
        if (entries == null)
        {
            File.Move(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}"), overwrite: true);
            entries = [];
        }
        var gone = remove.ToHashSet(StringComparer.OrdinalIgnoreCase);
        entries.RemoveAll(e => gone.Contains(e.Folder));
        foreach (var entry in add)
        {
            entries.RemoveAll(e => string.Equals(e.Folder, entry.Folder, StringComparison.OrdinalIgnoreCase));
            entries.Add(entry);
        }
        ImgIo.WriteAllTextAtomic(path, JsonSerializer.Serialize(entries, JsonOpts));
    }

    /// <summary>기록 파일을 읽음</summary>
    /// <returns>기록 목록 (파일이 없으면 빈 목록). 내용이 깨졌으면(손으로 고쳐 빈 칸이 생긴 것도) null</returns>
    /// <remarks>잠김·권한으로 못 읽으면 그대로 던짐</remarks>
    private static List<DoneEntry>? TryRead(string path)
    {
        if (!File.Exists(path)) return [];
        var text = File.ReadAllText(path);
        try
        {
            var entries = JsonSerializer.Deserialize<List<DoneEntry>>(text, JsonOpts) ?? [];
            return entries.All(e => e is { Folder.Length: > 0, From: not null, MovedAt: not null }) ? entries : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return null; }
    }
}
