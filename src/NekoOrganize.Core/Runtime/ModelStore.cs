using System.Security.Cryptography;
using System.Text.Json;
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Runtime;

/// <summary>받는 모델 파일 하나</summary>
/// <param name="Name">모델 폴더 안의 파일 이름</param>
/// <param name="Url">받는 주소</param>
/// <param name="Bytes">크기 (Sha256이 없으면 어림값)</param>
/// <param name="Sha256">내용 지문 (소문자 hex). 없으면 길이만 봄</param>
public sealed record ModelFile(string Name, string Url, long Bytes, string? Sha256);

/// <summary>받기의 진행</summary>
public readonly record struct ModelProgress(string Name, long Done, long Total);

/// <summary>받는 모델의 목록 (주소·크기·지문은 NekoManga의 ComponentCatalog와 같은 파일)</summary>
public static class ModelCatalog
{
    // Hayai OCR v2.7 Supernova의 ONNX 변환본 (Apache-2.0). 저장소가 바뀌어도 같은 파일을 받게 판(커밋)을 박아 둠
    private const string HayaiRepo = "https://huggingface.co/JustANormalTinkerer/hayai-ocr-v2.7-supernova-onnx/resolve/bc1e39f962b6c500a4855bd8eb4e02f11483bedb";   // loc:none

    /// <summary>말풍선의 글을 읽는 데 드는 파일들 (글자 블록 찾기 + 글 읽기)</summary>
    public static readonly IReadOnlyList<ModelFile> Reading =
    [
        new(TextDetector.ModelFile, "https://huggingface.co/dreMaz/mit_models/resolve/main/comictextdetector.pt.onnx", 94_670_000, null),   // loc:none
        new(HayaiOcr.PrefillFile, HayaiRepo + "/hayai_prefill_fp16.onnx", 303_632_441, "ae5336c2a02d4d3642ae5627c8baa887eeb6df90d41d0001e7cc85bbf574ca54"),   // loc:none
        new(HayaiOcr.DecodeFile, HayaiRepo + "/hayai_decode_fp16.onnx", 124_728_101, "3db27feda91ff581682e7ee2b8244c1d810c818c6d8f8f142e7ac7b519919662"),   // loc:none
        new(HayaiOcr.PosFile, HayaiRepo + "/pos_embedding.npy", 786_560, "39f018f1ad06c8183d0eaa1531186b7241706678304f1bf50814604211ac1039"),   // loc:none
        new(HayaiOcr.TokenizerFile, HayaiRepo + "/tokenizer.json", 1_247_253, "f8a0a909c628a684fe463094614e236a8b1d3609e7770f77e7beafaf1056bf13"),   // loc:none
    ];
}

/// <summary>모델 파일이 어디에 있는지 찾음 (이 앱의 폴더 → NekoManga가 깔아 둔 폴더)</summary>
public static class ModelStore
{
    /// <summary>모델을 찾을 폴더들 (이 앱의 폴더가 먼저, NekoManga의 폴더는 읽기만)</summary>
    public static IReadOnlyList<string> Dirs()
    {
        var nekoManga = NekoMangaModelsDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NekoManga", "settings.json"));   // loc:none
        return nekoManga == null ? [AppSettings.ModelsDir] : [AppSettings.ModelsDir, nekoManga];
    }

    /// <summary>NekoManga의 설정 파일을 읽어 그 모델 폴더를 알아냄 (읽기만 — 그 파일도 폴더도 고치지 않음)</summary>
    /// <param name="settingsPath">NekoManga의 settings.json</param>
    /// <returns>모델 폴더. 파일이 없거나 못 읽거나 칸이 비었으면 null</returns>
    internal static string? NekoMangaModelsDir(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            return doc.RootElement.TryGetProperty("RuntimeRoot", out var root) && root.ValueKind == JsonValueKind.String && root.GetString() is { Length: > 0 } dir   // loc:none
                ? Path.Combine(dir, "models")   // loc:none
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // 남의 설정을 못 읽으면 없는 셈 침 (이 앱의 폴더에서만 찾음)
            return null;
        }
    }

    /// <summary>쓸 수 있는 꼴로 놓인 파일이 없는 모델들</summary>
    /// <param name="files">필요한 파일</param>
    /// <param name="dirs">찾을 폴더들</param>
    /// <returns>어느 폴더에도 없거나(지문이 있는 파일은) 길이가 다른 것</returns>
    public static IReadOnlyList<ModelFile> Missing(IEnumerable<ModelFile> files, IReadOnlyList<string> dirs) =>
        [.. files.Where(f => !dirs.Any(d => Usable(f, Path.Combine(d, f.Name))))];

    /// <summary>그 자리의 파일이 이 모델로 쓸 만한지 (지문이 있는 파일은 길이까지, 없는 파일은 비어 있지 않은지만)</summary>
    private static bool Usable(ModelFile file, string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && (file.Sha256 == null ? info.Length > 0 : info.Length == file.Bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }
}

/// <summary>모델 파일을 받음 (임시 파일에 받아 지문·길이를 확인한 뒤 제자리로)</summary>
public sealed class ModelInstaller
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(60) };

    /// <summary>시험용: 주소의 내용을 대신 줌 (null이면 실제로 받음)</summary>
    internal Func<string, CancellationToken, Task<Stream>>? OpenOverride { get; init; }

    /// <summary>파일들을 차례로 받음</summary>
    /// <param name="files">받을 파일</param>
    /// <param name="dir">놓을 폴더 (없으면 만듦)</param>
    /// <param name="progress">받은 양을 알림</param>
    /// <remarks>길이나 지문이 다르면 InvalidDataException. 받다 멈추거나 실패하면 임시 파일을 치우고, 그 자리에 있던 파일은 그대로 둠</remarks>
    public async Task InstallAsync(IEnumerable<ModelFile> files, string dir, IProgress<ModelProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(dir, file.Name);
            var part = path + ".part";   // loc:none
            try
            {
                long done = 0;
                string hash;
                await using (var source = await Open(file.Url, ct).ConfigureAwait(false))
                await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[1 << 16];
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        sha.AppendData(buffer, 0, read);
                        done += read;
                        progress?.Report(new ModelProgress(file.Name, done, file.Bytes));
                    }
                    hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                }
                // 지문이 있는 파일은 지문과 길이, 없는 파일은 비어 있지 않은지만 봄 (크기가 어림값)
                bool good = file.Sha256 == null ? done > 0 : done == file.Bytes && string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase);
                if (!good) throw new InvalidDataException(Loc.F($"받은 모델 파일이 목록과 다르다냥: {file.Name}"));
                File.Move(part, path, overwrite: true);
                progress?.Report(new ModelProgress(file.Name, file.Bytes, file.Bytes));
            }
            finally
            {
                // 받다 만 임시 파일은 남기지 않음
                try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private async Task<Stream> Open(string url, CancellationToken ct)
    {
        if (OpenOverride != null) return await OpenOverride(url, ct).ConfigureAwait(false);
        var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
    }
}
