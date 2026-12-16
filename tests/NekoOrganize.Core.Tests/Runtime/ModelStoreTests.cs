using System.Security.Cryptography;
using NekoOrganize.Core.Runtime;

namespace NekoOrganize.Core.Tests.Runtime;

/// <summary>ModelStore·ModelInstaller — 글 읽는 모델 파일을 찾고(이 앱의 폴더 → NekoManga의 폴더) 없는 것을 받음. 임시 폴더와 가짜 내려받기로만 돎(네트워크·사용자 폴더 없음).
/// 잘못 찾으면 있는 모델을 또 받거나 깨진 파일로 돌다 죽고, 받다 만 파일이 남으면 다음 실행이 그것을 모델로 읽음.</summary>
public class ModelStoreTests
{
    private static ModelFile File_(string name, byte[] body, bool withHash = true) =>
        new(name, "https://example.invalid/" + name, body.Length, withHash ? Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant() : null);

    private static ModelInstaller Installer(byte[] served) =>
        new() { OpenOverride = (_, _) => Task.FromResult<Stream>(new MemoryStream(served)) };

    [Fact]
    public void Catalog_ListsTheDetectorAndTheFourReaderFiles()
    {
        Assert.Equal(["ctd.onnx", "hayai_prefill.onnx", "hayai_decode.onnx", "hayai_pos.npy", "hayai_tokenizer.json"], ModelCatalog.Reading.Select(f => f.Name));
        Assert.All(ModelCatalog.Reading, f => Assert.StartsWith("https://", f.Url));
        Assert.All(ModelCatalog.Reading.Where(f => f.Name.StartsWith("hayai")), f => Assert.Equal(64, f.Sha256!.Length));
    }

    [Fact]
    public void NekoMangaModelsDir_ReadsTheRuntimeRootFromItsSettings()
    {
        using var t = new TempDir();
        var settings = t.At("NekoManga", "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, """{ "RuntimeRoot": "D:\\NekoManga-runtime", "OcrEngine": "Hayai" }""");

        Assert.Equal(@"D:\NekoManga-runtime\models", ModelStore.NekoMangaModelsDir(settings));
    }

    [Theory]
    [InlineData(null)]                              // 파일 없음
    [InlineData("{ not json")]                      // 깨짐
    [InlineData("""{ "OcrEngine": "Hayai" }""")]    // 칸 없음
    [InlineData("""{ "RuntimeRoot": "" }""")]
    public void NekoMangaModelsDir_MissingOrBroken_IsNull(string? text)
    {
        using var t = new TempDir();
        var settings = t.At("settings.json");
        if (text != null) File.WriteAllText(settings, text);

        Assert.Null(ModelStore.NekoMangaModelsDir(settings));
    }

    [Fact]
    public void Missing_LooksInEveryFolder_AndChecksTheLength()
    {
        using var t = new TempDir();
        var own = Directory.CreateDirectory(t.At("own")).FullName;
        var other = Directory.CreateDirectory(t.At("other")).FullName;
        var a = File_("a.onnx", [1, 2, 3]);
        var b = File_("b.onnx", [4, 5, 6, 7]);
        var c = File_("c.onnx", [8, 9]);
        File.WriteAllBytes(Path.Combine(own, "a.onnx"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(other, "b.onnx"), [4, 5, 6, 7]);
        File.WriteAllBytes(Path.Combine(other, "c.onnx"), [8]);   // 받다 만 것처럼 길이가 다름

        Assert.Equal(["c.onnx"], ModelStore.Missing([a, b, c], [own, other]).Select(f => f.Name));
        Assert.Equal(["b.onnx", "c.onnx"], ModelStore.Missing([a, b, c], [own, t.At("없는 폴더")]).Select(f => f.Name));
    }

    [Fact]
    public void Missing_FileWithoutAHash_OnlyNeedsToExistAndNotBeEmpty()
    {
        // 지문이 없는 파일(글자 블록 찾기 모델)은 목록의 크기가 어림값이라 길이를 견주지 않음
        using var t = new TempDir();
        var dir = Directory.CreateDirectory(t.At("m")).FullName;
        var loose = new ModelFile("ctd.onnx", "https://example.invalid/ctd", 94_670_000, null);
        File.WriteAllBytes(Path.Combine(dir, "ctd.onnx"), [1, 2, 3]);

        Assert.Empty(ModelStore.Missing([loose], [dir]));
        File.WriteAllBytes(Path.Combine(dir, "ctd.onnx"), []);
        Assert.Single(ModelStore.Missing([loose], [dir]));
    }

    [Fact]
    public async Task Install_WritesTheFile_AndReportsProgress()
    {
        using var t = new TempDir();
        byte[] body = [.. Enumerable.Range(0, 200_000).Select(i => (byte)i)];
        var file = File_("m.onnx", body);
        var seen = new List<ModelProgress>();

        await Installer(body).InstallAsync([file], t.At("models"), new SyncProgress(seen.Add), CancellationToken.None);

        Assert.Equal(body, File.ReadAllBytes(t.At("models", "m.onnx")));
        Assert.Equal(["m.onnx"], Directory.GetFiles(t.At("models")).Select(Path.GetFileName));   // 임시 파일이 안 남음
        Assert.Equal(new ModelProgress("m.onnx", body.Length, body.Length), seen[^1]);
    }

    [Fact]
    public async Task Install_WrongContent_Throws_AndLeavesNothing()
    {
        using var t = new TempDir();
        var file = File_("m.onnx", [1, 2, 3, 4]);

        await Assert.ThrowsAsync<InvalidDataException>(() => Installer([9, 9, 9, 9]).InstallAsync([file], t.At("models"), null, CancellationToken.None));

        Assert.Empty(Directory.GetFiles(t.At("models")));
    }

    [Fact]
    public async Task Install_WrongLength_Throws_EvenWithoutAHash()
    {
        using var t = new TempDir();
        var file = new ModelFile("m.onnx", "https://example.invalid/m", 10, null);

        await Assert.ThrowsAsync<InvalidDataException>(() => Installer([]).InstallAsync([file], t.At("models"), null, CancellationToken.None));

        Assert.Empty(Directory.GetFiles(t.At("models")));
    }

    [Fact]
    public async Task Install_Cancelled_LeavesNoFile_AndAnExistingModelStays()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.At("models"));
        File.WriteAllBytes(t.At("models", "m.onnx"), [7]);   // 지난 판의 파일
        var file = File_("m.onnx", new byte[500_000]);
        using var cts = new CancellationTokenSource();
        var installer = new ModelInstaller { OpenOverride = (_, _) => { cts.Cancel(); return Task.FromResult<Stream>(new MemoryStream(new byte[500_000])); } };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => installer.InstallAsync([file], t.At("models"), null, cts.Token));

        Assert.Equal(["m.onnx"], Directory.GetFiles(t.At("models")).Select(Path.GetFileName));
        Assert.Equal([7], File.ReadAllBytes(t.At("models", "m.onnx")));
    }

    /// <summary>부른 스레드에서 바로 받는 진행 보고 (Progress&lt;T&gt;는 다른 스레드로 넘겨 차례가 섞임)</summary>
    private sealed class SyncProgress(Action<ModelProgress> on) : IProgress<ModelProgress>
    {
        public void Report(ModelProgress value) => on(value);
    }
}
