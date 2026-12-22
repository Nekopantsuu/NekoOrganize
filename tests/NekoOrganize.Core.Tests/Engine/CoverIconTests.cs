using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NekoOrganize.Core.Engine;
using OpenCvSharp;
using static NekoOrganize.Core.Tests.ImageTestHelpers;

namespace NekoOrganize.Core.Tests.Engine;

/// <summary>CoverIcon — 작품 표지 아이콘(첫 정상 쪽의 가운데 정사각형, 테두리 없음) 그리기와 ICO 묶기·풀기·미리보기.
/// 합성 그림만 임시 폴더에 쓴다(실제 원고 없음). 작품 폴더에 쓰는 일은 여기 없다(FolderIcon).
/// 잠긴 쪽을 안 풀리는 쪽처럼 넘기면 다음 쪽이 표지로 굳는다 — 못 읽은 것과 안 풀리는 것을 가르는지 본다.</summary>
public class CoverIconTests
{
    private static readonly Scalar Red = new(0, 0, 255), Green = new(0, 255, 0), Blue = new(255, 0, 0);

    /// <summary>256 프레임의 네 모서리·네 변의 가운데·한가운데</summary>
    private static readonly (int X, int Y)[] Edges = [(0, 0), (255, 0), (0, 255), (255, 255), (128, 0), (128, 255), (0, 128), (255, 128), (128, 128)];

    // ── 그리기 ──

    [Fact]
    public void Make_TallPage_KeepsTheMiddleSquare()
    {
        // 세로로 긴 쪽은 위·아래를 같게 잘라 가운데만 남긴다 — 위를 남기거나 통째로 눌러 담으면 가장자리에 빨강·파랑이 온다
        using var t = new TempDir();
        using var bands = Bands(300, 900);
        var page = WriteImage(t.At("001.png"), bands);

        var made = CoverIcon.Make([page]);

        using var frame = Frame(made, 256);
        AssertColor(frame, Green, Edges);
    }

    [Fact]
    public void Make_WidePage_KeepsTheMiddleSquare()
    {
        // 가로로 긴 쪽(펼친 면)은 왼쪽·오른쪽을 같게 자른다
        using var t = new TempDir();
        using var bands = Bands(900, 300);
        var page = WriteImage(t.At("001.png"), bands);

        var made = CoverIcon.Make([page]);

        using var frame = Frame(made, 256);
        AssertColor(frame, Green, Edges);
    }

    [Fact]
    public void Make_WritesSevenRgbaPngFramesInOrder()
    {
        // 증명된 꼴은 8비트 RGBA PNG 프레임뿐이다(app.ico) — 24비트나 투명한 알파로 쓰지 않는다
        using var t = new TempDir();
        using var img = ColorImage(120, 160);
        var page = WriteImage(t.At("001.png"), img);

        var made = CoverIcon.Make([page]);

        Assert.NotNull(made.Ico);
        var frames = CoverIcon.UnpackIco(made.Ico);
        Assert.Equal([256, 128, 64, 48, 32, 24, 16], frames.Select(f => f.Size));
        foreach (var (size, png) in frames)
        {
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);   // PNG 서명
            Assert.Equal("IHDR"u8.ToArray(), png[12..16]);
            Assert.Equal((size, size), (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))));
            Assert.Equal((8, 6), ((int)png[24], (int)png[25]));   // 8비트 · 색 형식 6(RGBA)
            using var decoded = Cv2.ImDecode(png, ImreadModes.Unchanged);
            using var alpha = new Mat();
            Cv2.ExtractChannel(decoded, alpha, 3);
            Cv2.MinMaxLoc(alpha, out double least, out _);
            Assert.Equal(255.0, least);   // 알파는 다 255
        }
    }

    [Fact]
    public void Make_SmallPage_IsEnlargedTo256()
    {
        // 작은 쪽은 256을 꽉 채워 키운다 — Area로 키우면 계단이 지므로(칸 복사) 경계에 중간 밝기가 생겨야 한다
        using var t = new TempDir();
        using var half = new Mat(64, 64, MatType.CV_8UC3, Scalar.Black);
        Cv2.Rectangle(half, new Rect(32, 0, 32, 64), Scalar.White, -1);
        var page = WriteImage(t.At("001.png"), half);

        var made = CoverIcon.Make([page]);

        using var frame = Frame(made, 256);
        AssertColor(frame, Scalar.Black, (0, 0), (0, 255));
        AssertColor(frame, Scalar.White, (255, 0), (255, 255));
        int between = Enumerable.Range(0, 256).Count(x => frame.At<Vec4b>(128, x).Item0 is > 20 and < 235);
        Assert.True(between >= 2, $"경계에 중간 밝기가 {between}점뿐이다 — 계단으로 키웠다");
    }

    [Fact]
    public void Make_UndecodablePage_UsesTheNext_AndCountsTries()
    {
        // 깨진 쪽(읽었는데 안 풀림)은 다음 쪽으로 넘어간다 — 몇째 후보로 만들었는지와 해 본 수를 돌려준다
        using var t = new TempDir();
        var broken = t.At("001.jpg");
        File.WriteAllBytes(broken, "그림이 아닌 내용"u8.ToArray());
        using var bands = Bands(300, 900);
        var good = WriteImage(t.At("002.png"), bands);

        var made = CoverIcon.Make([broken, good]);

        Assert.Equal((1, 2), (made.Index, made.Tried));
        using var frame = Frame(made, 256);
        AssertColor(frame, Green, (128, 128));
    }

    [Fact]
    public void Make_NothingDecodesInFiveTries_GivesNoIcon()
    {
        // 앞에서 다섯 장까지만 해 본다 — 여섯째 쪽이 멀쩡해도 쓰지 않고 "아이콘 없음"으로 돌려준다
        using var t = new TempDir();
        var pages = new List<string>();
        for (int i = 1; i <= 5; i++)
        {
            var path = t.At($"{i:000}.jpg");
            File.WriteAllBytes(path, i == 1 ? Array.Empty<byte>() : "그림이 아닌 내용"u8.ToArray());   // 0바이트도 안 풀리는 쪽
            pages.Add(path);
        }
        using var img = ColorImage();
        pages.Add(WriteImage(t.At("006.png"), img));

        var made = CoverIcon.Make(pages);

        Assert.Null(made.Ico);
        Assert.Equal((-1, 5), (made.Index, made.Tried));
    }

    [Fact]
    public void Make_UnreadablePage_Throws_InsteadOfUsingTheNext()
    {
        // 잠깐 잠긴 1쪽(입출력 오류)을 넘기면 2쪽 표지가 열쇠와 함께 굳는다 — 다음 쪽으로 가지 않고 던진다
        using var t = new TempDir();
        using var img = ColorImage();
        var first = WriteImage(t.At("001.png"), img);
        var second = WriteImage(t.At("002.png"), img);

        using (new FileStream(first, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => CoverIcon.Make([first, second]));
    }

    // ── ICO 묶기·풀기 ──

    [Fact]
    public void PackIco_WritesHeaderEntriesAndOffsets_256AsZero()
    {
        // ICONDIR(예약 0·형식 1·개수) + 항목 16바이트(가로·세로 — 256은 0, 색 수 0, 예약 0, planes 1, 비트 32, 길이, 오프셋) + PNG, 리틀 엔디언
        byte[] ico = CoverIcon.PackIco([(256, [0xA1, 0xA2, 0xA3]), (16, [0xB1, 0xB2])]);

        Assert.Equal(new byte[]
        {
            0x00, 0x00, 0x01, 0x00, 0x02, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x20, 0x00, 0x03, 0x00, 0x00, 0x00, 0x26, 0x00, 0x00, 0x00,
            0x10, 0x10, 0x00, 0x00, 0x01, 0x00, 0x20, 0x00, 0x02, 0x00, 0x00, 0x00, 0x29, 0x00, 0x00, 0x00,
            0xA1, 0xA2, 0xA3, 0xB1, 0xB2,
        }, ico);
    }

    [Fact]
    public void PackIco_BadSizeOrEmptyFrame_IsRefused()
    {
        // 가로·세로는 한 바이트(256은 0)라 1~256 밖은 적을 수 없다 · 빈 프레임과 빈 목록은 아이콘이 아니다
        Assert.ThrowsAny<ArgumentException>(() => CoverIcon.PackIco([(0, [1])]));
        Assert.ThrowsAny<ArgumentException>(() => CoverIcon.PackIco([(257, [1])]));
        Assert.ThrowsAny<ArgumentException>(() => CoverIcon.PackIco([(-16, [1])]));
        Assert.ThrowsAny<ArgumentException>(() => CoverIcon.PackIco([(32, [])]));
        Assert.ThrowsAny<ArgumentException>(() => CoverIcon.PackIco([]));

        Assert.Equal(1, CoverIcon.PackIco([(1, [7])])[6]);   // 끝값 1은 받는다
    }

    [Fact]
    public void PackIco_RepacksTheCommittedAppIcon_ByteForByte()
    {
        // 로고의 묶기를 여기로 옮겼다 — 커밋된 app.ico(TestData 사본)의 프레임을 풀어 다시 묶으면 바이트가 같아야 한다 (골든)
        var ico = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "app.ico"));

        var frames = CoverIcon.UnpackIco(ico);

        Assert.Equal([256, 64, 48, 40, 32, 24, 20, 16], frames.Select(f => f.Size));
        Assert.Equal(ico, CoverIcon.PackIco(frames));
    }

    [Fact]
    public void UnpackIco_BrokenIco_IsRefused()
    {
        // 틀린 ICO는 빈 목록이 아니라 InvalidDataException — 미리보기가 그것을 받아 "그림 없음"으로 둔다
        byte[] good = CoverIcon.PackIco([(16, [1, 2, 3])]);
        var notSquare = good.ToArray();
        notSquare[7] = 32;   // 세로만 32
        byte[][] broken =
        [
            [],                            // 비었음
            good[..5],                     // 머리가 잘림
            good[..10],                    // 항목이 잘림
            good[..^1],                    // 프레임이 끝을 넘음
            [0, 0, 2, 0, .. good[4..]],    // 커서(형식 2)
            [0, 0, 1, 0, 0, 0],            // 프레임 없음
            notSquare,
        ];

        Assert.Single(CoverIcon.UnpackIco(good));
        Assert.All(broken, bytes => Assert.Throws<InvalidDataException>(() => CoverIcon.UnpackIco(bytes)));
    }

    // ── 미리보기 ──

    [Fact]
    public void Preview_IsTheIconPicture_AtTheAskedSize()
    {
        // 화면의 "입히면" 그림은 입히기와 같은 함수로 그린다 — 256이면 아이콘의 256 프레임과 바이트까지 같다
        using var t = new TempDir();
        using var img = ColorImage(90, 150, seed: 3);
        var page = WriteImage(t.At("001.png"), img);

        var made = CoverIcon.Make([page]);
        var same = CoverIcon.Preview([page], 256);
        var small = CoverIcon.Preview([page], 100);

        using var frame = Frame(made, 256);
        using var bgr = new Mat();
        Cv2.CvtColor(frame, bgr, ColorConversionCodes.BGRA2BGR);
        Assert.NotNull(same);
        Assert.Equal((256, 256), (same.Width, same.Height));
        Assert.Equal(BgrOf(bgr), same.Bgr);
        Assert.NotNull(small);
        Assert.Equal((100, 100, 100 * 100 * 3), (small.Width, small.Height, small.Bgr.Length));
    }

    [Fact]
    public void Preview_UnreadableOrUndecodablePage_IsNull()
    {
        // 입히기가 실패할 쪽이면 미리보기도 그림이 없다 — 잠긴 1쪽 대신 2쪽을 보이지 않는다
        using var t = new TempDir();
        var broken = t.At("001.jpg");
        File.WriteAllBytes(broken, "그림이 아닌 내용"u8.ToArray());
        using var img = ColorImage();
        var first = WriteImage(t.At("002.png"), img);
        var second = WriteImage(t.At("003.png"), img);

        Assert.Null(CoverIcon.Preview([broken], 128));
        using (new FileStream(first, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(CoverIcon.Preview([first, second], 128));
    }

    [Fact]
    public void PreviewIco_ShowsThe256Frame_AtTheAskedSize()
    {
        // "지금" 그림은 우리 .cover.ico의 256 프레임이다 — 앞에 놓인 작은 프레임을 키워 보이지 않는다
        using var t = new TempDir();
        var ico = t.At(CoverIcon.FileName);
        File.WriteAllBytes(ico, CoverIcon.PackIco([(16, Png(16, Red)), (256, Png(256, Green))]));

        var shown = CoverIcon.PreviewIco(ico, 64);

        Assert.NotNull(shown);
        Assert.Equal((64, 64), (shown.Width, shown.Height));
        Assert.Equal(Repeat(Green, 64 * 64), shown.Bgr);
    }

    [Fact]
    public void PreviewIco_MissingBrokenOrWithout256_IsNull()
    {
        // 화면용이라 실패는 예외가 아니라 "그림 없음" — 없는 파일·ICO가 아닌 파일·256 프레임이 없거나 안 풀리는 ICO
        using var t = new TempDir();
        var junk = t.At("junk.ico");
        File.WriteAllBytes(junk, "그림이 아닌 내용"u8.ToArray());
        var small = t.At("small.ico");
        File.WriteAllBytes(small, CoverIcon.PackIco([(16, Png(16, Green))]));
        var badPng = t.At("badpng.ico");
        File.WriteAllBytes(badPng, CoverIcon.PackIco([(256, [1, 2, 3])]));

        Assert.Null(CoverIcon.PreviewIco(t.At("none.ico"), 64));
        Assert.Null(CoverIcon.PreviewIco(junk, 64));
        Assert.Null(CoverIcon.PreviewIco(small, 64));
        Assert.Null(CoverIcon.PreviewIco(badPng, 64));
    }

    // ── 도우미 ──

    /// <summary>긴 쪽 방향으로 셋으로 나눠 빨강·초록·파랑을 칠한 그림 — 가운데 정사각형이 초록 띠와 꼭 맞음</summary>
    private static Mat Bands(int width, int height)
    {
        var img = new Mat(height, width, MatType.CV_8UC3, Red);
        bool tall = height > width;
        int third = (tall ? height : width) / 3;
        Cv2.Rectangle(img, tall ? new Rect(0, third, width, third) : new Rect(third, 0, third, height), Green, -1);
        Cv2.Rectangle(img, tall ? new Rect(0, 2 * third, width, third) : new Rect(2 * third, 0, third, height), Blue, -1);
        return img;
    }

    /// <summary>한 색으로 칠한 정사각형 PNG</summary>
    private static byte[] Png(int size, Scalar color)
    {
        using var img = new Mat(size, size, MatType.CV_8UC3, color);
        return Encode(img, ".png");
    }

    /// <summary>표지 ICO에서 그 크기의 프레임을 BGRA로 풂</summary>
    private static Mat Frame(CoverMade made, int size)
    {
        Assert.NotNull(made.Ico);
        var frame = Cv2.ImDecode(CoverIcon.UnpackIco(made.Ico).Single(f => f.Size == size).Png, ImreadModes.Unchanged);
        Assert.Equal((size, size, 4), (frame.Cols, frame.Rows, frame.Channels()));
        return frame;
    }

    /// <summary>프레임의 그 점들이 모두 그 색이고 알파가 255인지</summary>
    private static void AssertColor(Mat bgra, Scalar color, params (int X, int Y)[] points)
    {
        var want = ((byte)color.Val0, (byte)color.Val1, (byte)color.Val2, (byte)255);
        foreach (var (x, y) in points)
        {
            var p = bgra.At<Vec4b>(y, x);
            Assert.True((p.Item0, p.Item1, p.Item2, p.Item3) == want, $"({x}, {y}) = {p.Item0},{p.Item1},{p.Item2},{p.Item3}");
        }
    }

    /// <summary>이어진 BGR 그림의 바이트</summary>
    private static byte[] BgrOf(Mat bgr)
    {
        var bytes = new byte[bgr.Rows * bgr.Cols * 3];
        Marshal.Copy(bgr.Data, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>한 색을 n점 늘어놓은 BGR 바이트</summary>
    private static byte[] Repeat(Scalar color, int n) =>
        [.. Enumerable.Range(0, n).SelectMany(_ => new[] { (byte)color.Val0, (byte)color.Val1, (byte)color.Val2 })];
}
