using OpenCvSharp;
using static NekoOrganize.Core.Tests.ImageTestHelpers;

namespace NekoOrganize.Core.Tests;

/// <summary>ImgIo — 쪽 그림 읽기(못 읽으면 빈 값)와 글·바이트 파일의 원자적 쓰기. 전부 임시 폴더 안에서 돈다.</summary>
public class ImgIoTests
{
    // ── 확장자 판정 ──

    [Fact]
    public void ImageExts_AllEntries_AreLowercaseWithLeadingDotAndUnique()
    {
        // IsImageFile·IsPageFile은 소문자로 바꾼 확장자를 이 목록과 그대로 비교한다 — 대문자거나 점이 빠진 항목은 영영 맞지 않는다
        var all = ImgIo.ImageExts.Concat(ImgIo.UnreadableImageExts).ToArray();
        Assert.NotEmpty(ImgIo.ImageExts);
        Assert.NotEmpty(ImgIo.UnreadableImageExts);
        Assert.All(all, e =>
        {
            Assert.StartsWith(".", e);
            Assert.True(e.Length > 1, "점만 있는 항목");
            Assert.Equal(e.ToLowerInvariant(), e);
        });
        Assert.Equal(all.Length, all.Distinct().Count());   // 두 목록에 같이 든 확장자도 없다
    }

    [Theory]
    [InlineData("01.jpg")]
    [InlineData("표지.PNG")]
    [InlineData(@"C:\만화\작품\003.WebP")]
    [InlineData("a.b.jpeg")]
    [InlineData("scan.jfif")]
    public void IsImageFile_ImageExtensionInAnyCase_IsTrue(string path) => Assert.True(ImgIo.IsImageFile(path));

    [Theory]
    [InlineData("info.txt")]
    [InlineData("Thumbs.db")]
    [InlineData("확장자 없음")]
    [InlineData("jpg")]
    [InlineData("01.jpg.bak")]
    [InlineData("01.avif")]   // 그림이지만 읽을 수 없는 형식
    public void IsImageFile_OtherOrMissingExtension_IsFalse(string path) => Assert.False(ImgIo.IsImageFile(path));

    [Theory]
    [InlineData("01.jpg", true)]
    [InlineData("01.AVIF", true)]    // 못 읽어도 쪽은 쪽이다 — 쪽으로 세지 않으면 그 작품이 쪽이 적은 작품으로 보인다
    [InlineData("01.heic", true)]
    [InlineData("01.jxl", true)]
    [InlineData("moved.json", false)]
    [InlineData("video.mp4", false)]
    [InlineData("._01.jpg", false)]                // 맥의 자원 포크(AppleDouble) — 그림 확장자지만 그림이 아니다
    [InlineData(@"C:\만화\작품\._01.jpg", false)]
    [InlineData(".01.png", false)]
    [InlineData(@"C:\만화\.숨김\01.jpg", true)]    // 점은 파일 이름만 본다 (폴더는 훑기가 가른다)
    public void IsPageFile_CountsUnreadableImageFormatsToo(string path, bool expected) => Assert.Equal(expected, ImgIo.IsPageFile(path));

    [Fact]
    public void LoadProblem_IsNull_WhenThePictureLibraryLoads()
    {
        // 그림을 읽는 네이티브 부품이 안 뜨는 PC(미디어 기능 팩이 없는 Windows N)에서는 까닭을 돌려준다 — 여기서는 뜨는 것만 본다
        Assert.Null(ImgIo.LoadProblem());
    }

    // ── 그림 읽기 ──

    [Fact]
    public void Read_PngOnUnicodePath_GivesTheSamePixels()
    {
        // 경로를 코드페이지로 옮기는 OpenCV 파일 API는 이런 이름에서 터진다 — 파일은 .NET이 읽고 OpenCV는 메모리 버퍼만 다뤄야 통과한다
        using var t = new TempDir();
        using var img = ColorImage();
        var path = WriteImage(t.At(UnicodeName, "第01話 표지 ｱ.png"), img);

        using var back = ImgIo.Read(path);

        Assert.Equal(img.Size(), back.Size());
        using var diff = new Mat();
        Cv2.Absdiff(img, back, diff);
        var sum = Cv2.Sum(diff);
        Assert.Equal(0, sum.Val0 + sum.Val1 + sum.Val2);   // png는 무손실
    }

    public static IEnumerable<object[]> ReadableExts() => ImgIo.ImageExts.Select(e => new object[] { e });

    [Theory]
    [MemberData(nameof(ReadableExts))]
    public void Read_EveryListedExtension_DecodesToAnImageOfTheSameSize(string ext)
    {
        // 목록의 확장자는 훑기가 "읽을 수 있는 쪽"으로 받는다 — 받아 놓고 못 읽으면 그 작품은 늘 판정에서 빠진다
        using var t = new TempDir();
        using var img = ColorImage();
        var path = WriteImage(t.At(UnicodeName, "page" + ext), img);

        using var back = ImgIo.Read(path);

        Assert.False(back.Empty());
        Assert.Equal(img.Size(), back.Size());
    }

    [Fact]
    public void Read_ReducedGray_GivesOneChannelAtAQuarterOfTheSize()
    {
        using var t = new TempDir();
        using var img = ColorImage(160, 120);
        var path = WriteImage(t.At("page.jpg"), img);

        using var small = ImgIo.Read(path, ImreadModes.ReducedGrayscale4);

        Assert.Equal(1, small.Channels());
        Assert.Equal(new Size(40, 30), small.Size());
    }

    [Fact]
    public void Read_FileThatIsNotAnImage_ReturnsEmptyMat()
    {
        // 못 읽는 파일은 예외가 아니라 빈 Mat — 호출부가 Empty()로 갈라 그 쪽을 "읽지 못함"으로 둔다
        using var t = new TempDir();
        var path = t.At(UnicodeName, "가짜.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "그림이 아닌 내용");

        using var img = ImgIo.Read(path);

        Assert.True(img.Empty());
    }

    [Fact]
    public void Read_ZeroByteFile_ReturnsEmptyMat()
    {
        // 내려받다 끊긴 파일은 0바이트로 남는다 — 이것도 '못 읽는 파일'이다
        using var t = new TempDir();
        var path = t.At("empty.png");
        File.WriteAllBytes(path, []);

        using var img = ImgIo.Read(path);

        Assert.True(img.Empty());
    }

    [Fact]
    public void Read_MissingOrLockedFile_ReturnsEmptyMat()
    {
        // 훑은 뒤에 사라졌거나 다른 프로그램이 쥔 쪽도 '못 읽는 쪽'이다 — 한 쪽 때문에 작업 전체가 죽지 않는다
        using var t = new TempDir();
        using var img = ColorImage();
        var held = WriteImage(t.At("held.png"), img);

        using var missing = ImgIo.Read(t.At("없는 파일.png"));
        Mat locked;
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            locked = ImgIo.Read(held);

        Assert.True(missing.Empty());
        Assert.True(locked.Empty());
        locked.Dispose();
    }

    [Fact]
    public void ReadGray_Jpeg_IsReadAtAQuarter_AndOtherFormatsWhole()
    {
        // JPEG만 줄여 읽는다(디코더가 평균 내며 줄인다) — 다른 형식의 줄여 읽기는 픽셀을 건너뛰어 해상도마다 지문이 달라진다
        using var t = new TempDir();
        using var img = ColorImage(160, 120);
        var jpg = WriteImage(t.At(UnicodeName, "page.jpg"), img);
        var png = WriteImage(t.At(UnicodeName, "page.png"), img);
        var webp = WriteImage(t.At(UnicodeName, "page.webp"), img);

        using var a = ImgIo.ReadGray(jpg, out int widthJpg, out int heightJpg);
        using var b = ImgIo.ReadGray(png, out int widthPng, out int heightPng);
        using var c = ImgIo.ReadGray(webp, out int widthWebp, out int heightWebp);

        Assert.Equal((new Size(40, 30), 1), (a.Size(), a.Channels()));
        Assert.Equal((new Size(160, 120), 1), (b.Size(), b.Channels()));
        Assert.Equal((new Size(160, 120), 1), (c.Size(), c.Channels()));
        // 줄여 읽어도 원래 크기는 그대로 돌려준다
        Assert.Equal((160, 120), (widthJpg, heightJpg));
        Assert.Equal((160, 120), (widthPng, heightPng));
        Assert.Equal((160, 120), (widthWebp, heightWebp));
    }

    [Theory]
    [InlineData(601, 851)]
    [InlineData(1201, 1703)]
    [InlineData(64, 61)]
    public void ReadGray_Jpeg_KnowsItsExactSize_ThoughItIsReadReduced(int width, int height)
    {
        // 1/4로 줄여 읽은 크기에 4를 곱하면 4의 배수로 올림된다 — 같은 크기의 PNG 사본보다 "큰 그림"으로 보여, 용량이 작은 JPEG 쪽이 남게 된다
        using var t = new TempDir();
        using var img = ColorImage(width, height);
        var jpg = WriteImage(t.At("page.jpg"), img);

        using var gray = ImgIo.ReadGray(jpg, out int w, out int h);

        Assert.Equal((width, height), (w, h));
        Assert.Equal(((width + 3) / 4, (height + 3) / 4), (gray.Cols, gray.Rows));
    }

    [Fact]
    public void JpegSize_ReadsTheFrameHeader_AndGivesUpOnAnythingElse()
    {
        using var img = ColorImage(333, 127);
        byte[] jpeg = Encode(img, ".jpg"), png = Encode(img, ".png");
        Cv2.ImEncode(".jpg", img, out var progressive, new ImageEncodingParam(ImwriteFlags.JpegProgressive, 1));

        Assert.Equal((333, 127), ImgIo.JpegSize(jpeg));
        Assert.Equal((333, 127), ImgIo.JpegSize(progressive));            // 틀 머리의 종류가 다르다(SOF2)
        Assert.Null(ImgIo.JpegSize(png));
        Assert.Null(ImgIo.JpegSize([]));
        Assert.Null(ImgIo.JpegSize([0xFF, 0xD8, 0xFF]));                   // 머리만 있고 끊긴 파일
        Assert.Null(ImgIo.JpegSize(jpeg.AsSpan(0, 20)));                   // 틀 머리가 나오기 전에 끊긴 파일
    }

    [Fact]
    public void ReadGray_WhatCannotBeRead_IsAnEmptyMat()
    {
        using var t = new TempDir();
        var fake = t.At("가짜.jpg");
        File.WriteAllText(fake, "그림이 아닌 내용");
        var cut = t.At("끊긴.jpg");
        File.WriteAllBytes(cut, [0xFF, 0xD8, 0xFF]);   // JPEG 머리만 있는 파일
        var empty = t.At("empty.png");
        File.WriteAllBytes(empty, []);

        foreach (var path in new[] { fake, cut, empty, t.At("없는 파일.png") })
        {
            using var img = ImgIo.ReadGray(path, out int width, out int height);
            Assert.True(img.Empty(), path);
            Assert.Equal((0, 0), (width, height));
        }
    }

    // ── 미리보기용 작은 그림 ──

    [Fact]
    public void ReadThumb_ShrinksToTheHeight_KeepsTheShape_AndNeverEnlarges()
    {
        using var t = new TempDir();
        using var img = ColorImage(160, 120);
        var png = WriteImage(t.At(UnicodeName, "page.png"), img);
        using var big = new Mat(900, 600, MatType.CV_8UC3, new Scalar(10, 20, 250));   // BGR: 빨강에 가까운 색
        var jpg = WriteImage(t.At(UnicodeName, "big.jpg"), big);

        var small = ImgIo.ReadThumb(png, 60)!;
        var same = ImgIo.ReadThumb(png, 500)!;
        var fromJpeg = ImgIo.ReadThumb(jpg, 300)!;

        Assert.Equal((80, 60, 80 * 60 * 3), (small.Width, small.Height, small.Bgr.Length));
        Assert.Equal((160, 120), (same.Width, same.Height));   // 작은 그림을 키우지 않는다
        Assert.Equal((200, 300), (fromJpeg.Width, fromJpeg.Height));
        // 바이트는 B·G·R 차례다(화면 쪽이 Bgr24로 받는다)
        int mid = (150 * 200 + 100) * 3;
        Assert.InRange(fromJpeg.Bgr[mid], 0, 40);
        Assert.InRange(fromJpeg.Bgr[mid + 2], 220, 255);
    }

    [Fact]
    public void ReadThumb_WhatCannotBeRead_IsNull()
    {
        using var t = new TempDir();
        var fake = t.At("가짜.png");
        File.WriteAllText(fake, "그림이 아닌 내용");

        Assert.Null(ImgIo.ReadThumb(fake, 100));
        Assert.Null(ImgIo.ReadThumb(t.At("없는 파일.png"), 100));
    }

    // ── 글·바이트 파일 쓰기 ──

    [Fact]
    public void WriteAllTextAtomic_NewFileInMissingFolder_WritesTextThatReadsBack()
    {
        using var t = new TempDir();
        var path = t.At(UnicodeName, "_nekoorg", "moved.json");
        const string text = "{\"From\":\"第01話\",\"To\":\"보관 폴더\"}";

        ImgIo.WriteAllTextAtomic(path, text);

        Assert.Equal(text, File.ReadAllText(path));
        Assert.DoesNotContain(FilesUnder(t.Root), f => f.EndsWith(".part", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WriteAllTextAtomic_ExistingLongerFile_IsReplacedEntirely()
    {
        // 제자리에 덮어쓰다 말면 옛 내용의 꼬리가 남아 json이 깨진다 — 통째로 교체돼야 한다
        using var t = new TempDir();
        var path = t.At("side.json");
        File.WriteAllText(path, new string('x', 4000));

        ImgIo.WriteAllTextAtomic(path, "{\"Skip\":true}");

        Assert.Equal("{\"Skip\":true}", File.ReadAllText(path));
        Assert.Equal(["side.json"], FilesUnder(t.Root));
    }

    [Fact]
    public void WriteAllBytesAtomic_WritesBytesThatReadBack_AndLeavesNoTempFile()
    {
        using var t = new TempDir();
        var path = t.At("cache", "pages.bin");
        byte[] first = [1, 2, 3, 4, 5, 6, 7, 8], second = [9, 8, 7];

        ImgIo.WriteAllBytesAtomic(path, first);
        ImgIo.WriteAllBytesAtomic(path, second);

        Assert.Equal(second, File.ReadAllBytes(path));
        Assert.Equal([Path.Combine("cache", "pages.bin")], FilesUnder(t.Root));
    }

    [Fact]
    public void WriteAllTextAtomic_ReadOnlyTarget_ThrowsAndLeavesItUntouched()
    {
        // 읽기 전용은 사용자가 보호하려고 둔 것일 수 있다 — 속성을 풀어 덮지 않고 실패로 알린다
        using var t = new TempDir();
        var path = t.At("out", "moved.json");
        ImgIo.WriteAllTextAtomic(path, "옛 내용");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => ImgIo.WriteAllTextAtomic(path, "새 내용"));

            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
            Assert.Equal("옛 내용", File.ReadAllText(path));
            Assert.Equal(["moved.json"], FilesUnder(t.At("out")));   // 임시 파일도 치운다
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    [Fact]
    public void WriteAllTextAtomic_TargetLockedAgainstWriting_ThrowsAndKeepsOldContent()
    {
        // 다른 쪽이 쓰기를 허락하지 않고 쥐고 있으면 열기부터 거부된다 — 멀쩡하던 옛 파일이 비워지면 안 된다
        using var t = new TempDir();
        var path = t.At("out", "moved.json");
        ImgIo.WriteAllTextAtomic(path, "옛 내용");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => ImgIo.WriteAllTextAtomic(path, "새 내용"));

        Assert.Equal("옛 내용", File.ReadAllText(path));
        Assert.Equal(["moved.json"], FilesUnder(t.At("out")));
    }

    [Fact]
    public void WriteAllTextAtomic_TargetHeldWithoutDeleteSharing_FallsBackToWritingInPlace()
    {
        // 교체(rename)만 막힌 경우 — 재시도가 다 튕기면 제자리에 바로 써서라도 내용을 남긴다
        using var t = new TempDir();
        var path = t.At("out", "moved.json");
        ImgIo.WriteAllTextAtomic(path, "옛 내용");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            ImgIo.WriteAllTextAtomic(path, "새 내용");

        Assert.Equal("새 내용", File.ReadAllText(path));
        Assert.Equal(["moved.json"], FilesUnder(t.At("out")));
    }
}
