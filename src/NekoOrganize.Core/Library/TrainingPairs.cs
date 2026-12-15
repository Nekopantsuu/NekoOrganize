// 학습 폴더의 짝 기록: 작품마다 검열판·무검열판과 쪽 짝을 적음 (학습\<작품>\pairs.json)
using System.Text.Json;

namespace NekoOrganize.Core.Library;

/// <summary>학습 작품의 판 하나</summary>
/// <param name="Id">처음 적을 때의 원래 전체 경로 (같은 판을 알아보는 열쇠)</param>
/// <param name="Folder">학습 작품 폴더 기준 상대 경로. 아직 안 옮겼으면 null</param>
/// <param name="From">원래 전체 경로</param>
/// <param name="Side">"uncensored" | "censored"</param>
/// <param name="Kind">"uncensored" | "decensored"(팬이 지운 판) | "censored"</param>
/// <param name="Origin">원래 있던 판 폴더 이름</param>
public sealed record PairVersion(string Id, string? Folder, string From, string Side, string Kind, string Origin, string? Class = null);

/// <summary>쪽 짝 하나 (검열판 쪽 파일 이름 ↔ 무검열판 쪽 파일 이름)</summary>
public sealed record PairPage(string Censored, string Uncensored, double? Distance = null);

/// <summary>검열판 하나와 무검열판 하나의 쪽 짝들</summary>
/// <param name="Censored">검열판의 Id</param>
/// <param name="Uncensored">무검열판의 Id</param>
/// <param name="Matched">짝 지은 쪽 수</param>
/// <param name="DiffRate">짝 쪽들의 평균 지문 거리</param>
/// <param name="Pages">쪽 짝 (검열판의 쪽 차례)</param>
public sealed record PairSet(string Censored, string Uncensored, int Matched, double DiffRate, IReadOnlyList<PairPage> Pages);

/// <summary>학습 작품 하나의 기록</summary>
/// <param name="Members">이 작품으로 묶였던 판들의 원래 경로 (학습으로 안 간 판도 — 다음 실행이 같은 작품인지 알아봄). 옛 기록은 없음</param>
public sealed record PairBook(string Work, IReadOnlyList<PairVersion> Versions, IReadOnlyList<PairSet> Pairs, IReadOnlyList<string>? Members = null)
{
    /// <summary>이 작품의 판으로 알려진 경로들 (판의 Id·From과 Members — 계산한 값이라 파일에 안 적음)</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyCollection<string> KnownPaths => [.. Versions.SelectMany(v => new[] { v.Id, v.From }).Concat(Members ?? []).Distinct(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>학습 작품의 짝 기록을 읽고 씀</summary>
public static class TrainingPairs
{
    /// <summary>기록 파일의 이름</summary>
    public const string FileName = "pairs.json";   // loc:none

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>학습 작품의 기록을 읽음</summary>
    /// <returns>기록. 파일이 없거나 깨졌으면 null</returns>
    /// <remarks>잠겼거나 권한이 없어 못 읽으면 던짐</remarks>
    public static PairBook? Load(string work) => TryRead(Path.Combine(work, FileName), out _);

    /// <summary>판과 짝을 기록에 덧붙임 (같은 Id의 판·같은 판 짝은 새 것으로 바꿔 씀, 나머지는 둠, 임시 파일 뒤 교체)</summary>
    /// <param name="members">이 작품으로 묶인 판들의 경로 (있던 것에 더함)</param>
    /// <remarks>새 판의 Folder가 null이면 있던 Folder를 둠. 있던 기록이 깨졌으면 덮지 않고 .broken-&lt;시각&gt;으로 옮겨 둔 뒤 새로 시작함. 잠겼거나 못 쓰면 던짐 (잠긴 기록은 안 치움)</remarks>
    public static void Merge(string work, string workName, IEnumerable<PairVersion> versions, IEnumerable<PairSet> pairs, IEnumerable<string>? members = null)
    {
        var path = Path.Combine(work, FileName);
        var old = TryRead(path, out bool broken);
        if (broken)
            File.Move(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}"), overwrite: true);
        var allVersions = (old?.Versions ?? []).ToList();
        foreach (var v in versions)
        {
            int at = allVersions.FindIndex(o => SameId(o.Id, v.Id));
            if (at < 0) allVersions.Add(v);
            else allVersions[at] = v with { Folder = v.Folder ?? allVersions[at].Folder };
        }
        var allPairs = (old?.Pairs ?? []).ToList();
        foreach (var p in pairs)
        {
            int at = allPairs.FindIndex(o => SameId(o.Censored, p.Censored) && SameId(o.Uncensored, p.Uncensored));
            if (at < 0) allPairs.Add(p);
            else allPairs[at] = p;
        }
        var allMembers = (old?.Members ?? []).Concat(members ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Directory.CreateDirectory(work);
        ImgIo.WriteAllTextAtomic(path, JsonSerializer.Serialize(new PairBook(workName, allVersions, allPairs, allMembers), JsonOpts));
    }

    /// <summary>판의 무검열 종류</summary>
    /// <returns>무검열 쪽이면 이름에 decensored가 있을 때 "decensored", 아니면 "uncensored". 검열 쪽은 "censored"</returns>
    internal static string KindOf(Book book, bool uncensoredSide) =>
        !uncensoredSide ? "censored"
        : book.Name.Contains("decensored", StringComparison.OrdinalIgnoreCase) ? "decensored" : "uncensored";   // loc:none

    /// <summary>판 Id끼리 같은지 (경로라 대소문자 무시)</summary>
    private static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>기록 파일을 읽음</summary>
    /// <param name="broken">파일이 있는데 내용이 깨졌으면(손으로 고쳐 빈 칸이 생긴 것도) true</param>
    /// <returns>기록. 없거나 깨졌으면 null</returns>
    /// <remarks>잠김·권한으로 못 읽으면 그대로 던짐</remarks>
    private static PairBook? TryRead(string path, out bool broken)
    {
        broken = false;
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        try
        {
            var book = JsonSerializer.Deserialize<PairBook>(text, JsonOpts);
            if (book != null && Whole(book)) return book;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { }
        broken = true;
        return null;
    }

    /// <summary>기록의 칸이 다 있는지 (판의 Folder·Class, 쪽의 거리, 옛 기록의 Members는 비어도 됨)</summary>
    private static bool Whole(PairBook b) =>
        b is { Work: not null, Versions: not null, Pairs: not null }
        && (b.Members == null || b.Members.All(m => m != null))
        && b.Versions.All(v => v is { Id.Length: > 0, From: not null, Side: not null, Kind: not null, Origin: not null })
        && b.Pairs.All(p => p is { Censored: not null, Uncensored: not null, Pages: not null } && p.Pages.All(x => x is { Censored: not null, Uncensored: not null }));
}
