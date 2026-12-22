using System.Buffers.Binary;
using System.Runtime.InteropServices;
using OpenCvSharp;

namespace NekoOrganize.Core.Engine;

/// <summary>작품 표지 아이콘 — 첫 정상 쪽의 가운데 정사각형을 그려 ICO로 묶음 (테두리 없음)</summary>
/// <remarks>
/// 쪽은 경로로 받음 (Engine은 Library 타입을 모름). 파일은 ImgIo로 읽음.
/// 작품 폴더에 쓰는 일은 여기서 안 함 → 돌려준 바이트를 부르는 쪽이 씀.
/// </remarks>
public static class CoverIcon
{
    /// <summary>작품 폴더 안의 아이콘 파일 이름 (점 이름이라 쪽도 "다른 것"도 아님)</summary>
    public const string FileName = ".cover.ico";

    /// <summary>그리는 법의 판 (표지 열쇠에 들어감)</summary>
    /// <remarks>이미 입힌 아이콘이 틀렸을 때만 올림 → 올리면 다음 입히기가 우리 아이콘을 모두 다시 씀</remarks>
    public const int RenderVersion = 1;

    /// <summary>표지로 해 볼 쪽 수의 한도 (짐작 표지부터 차례로)</summary>
    public const int MaxTries = 5;

    /// <summary>ICO에 넣는 프레임의 변 (이 차례로 들어감)</summary>
    public static readonly int[] Sizes = [256, 128, 64, 48, 32, 24, 16];

    /// <summary>그리는 캔버스의 변 (작은 프레임은 이것에서 줄임)</summary>
    private const int CanvasSide = 256;

    /// <summary>PNG 압축 단계 (1~9 — 바꿔도 이미 입힌 아이콘은 우리 것 그대로)</summary>
    private const int PngLevel = 6;

    /// <summary>표지 아이콘을 만듦</summary>
    /// <param name="candidates">표지 후보 쪽 경로 (짐작 표지부터 읽을 수 있는 확장자의 쪽을 차례로)</param>
    /// <returns>쓴 쪽의 후보 안 차례·ICO 바이트·풀어 본 수. 앞에서 MaxTries장 안에 풀린 쪽이 없으면 Ico null·차례 -1</returns>
    /// <remarks>입출력 오류(잠김·없음·권한)는 그대로 던짐 → 다음 쪽으로 안 넘어감. 읽었는데 안 풀리는 쪽만 다음 쪽으로</remarks>
    /// <exception cref="InvalidOperationException">그린 그림을 PNG로 못 묶음</exception>
    public static CoverMade Make(IReadOnlyList<string> candidates)
    {
        var (index, canvas, tried) = Draw(candidates);
        if (canvas == null) return new CoverMade(-1, null, tried);   // 풀린 쪽이 없으면 아이콘 없음
        using (canvas)
        {
            var frames = new List<(int Size, byte[] Png)>(Sizes.Length);
            foreach (int size in Sizes)
            {
                using var frame = Resized(canvas, size);
                frames.Add((size, Png(frame)));
            }
            return new CoverMade(index, PackIco(frames), tried);
        }
    }

    /// <summary>입히면 보일 표지를 화면용으로 그림 (Make와 같은 그림)</summary>
    /// <param name="candidates">표지 후보 쪽 경로 (Make에 줄 것과 같음)</param>
    /// <param name="size">돌려줄 정사각형의 변</param>
    /// <returns>size×size 그림. 쪽을 못 읽었거나 풀린 쪽이 없으면 null</returns>
    public static ImgIo.Thumb? Preview(IReadOnlyList<string> candidates, int size)
    {
        Mat? canvas;
        try { canvas = Draw(candidates).Canvas; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }   // 못 읽은 쪽이면 입히기도 실패함
        if (canvas == null) return null;   // 풀린 쪽 없음
        using (canvas)
        using (var shown = Resized(canvas, size))
            return ToThumb(shown);
    }

    /// <summary>우리 .cover.ico의 256 그림을 화면용으로 읽음</summary>
    /// <param name="icoPath">.cover.ico 경로</param>
    /// <param name="size">돌려줄 정사각형의 변</param>
    /// <returns>size×size 그림. 못 읽었거나 ICO가 틀렸거나 256 프레임이 없거나 안 풀리면 null</returns>
    public static ImgIo.Thumb? PreviewIco(string icoPath, int size)
    {
        byte[]? png = null;
        try
        {
            foreach (var frame in UnpackIco(ImgIo.ReadFileBytes(icoPath)))
                if (frame.Size == CanvasSide) { png = frame.Png; break; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }   // 못 읽었거나 ICO가 틀림
        if (png == null) return null;   // 256 프레임 없음
        using var picture = ImgIo.Decode(png, ImreadModes.Color);
        if (picture.Empty()) return null;   // 안 풀리는 프레임
        using var shown = Resized(picture, size);
        return ToThumb(shown);
    }

    /// <summary>PNG 프레임들을 ICO로 묶음 (순수)</summary>
    /// <param name="frames">(변, PNG 바이트) — 이 차례로 들어감</param>
    /// <returns>ICONDIR + 항목 16바이트씩 + PNG들 (리틀 엔디언)</returns>
    /// <exception cref="ArgumentException">프레임이 없거나, 변이 1~256 밖이거나, PNG가 빔</exception>
    public static byte[] PackIco(IReadOnlyList<(int Size, byte[] Png)> frames)
    {
        if (frames.Count == 0) throw new ArgumentException("no frame", nameof(frames));
        foreach (var (size, png) in frames)
            if (size is < 1 or > 256 || png.Length == 0) throw new ArgumentException($"frame {size}: {png.Length} bytes", nameof(frames));   // 가로·세로는 한 바이트 (256은 0)

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)frames.Count);   // 예약 · 형식(아이콘) · 개수
        int offset = 6 + 16 * frames.Count;
        foreach (var (size, png) in frames)
        {
            byte side = (byte)(size == 256 ? 0 : size);
            w.Write(side); w.Write(side);              // 가로 · 세로 (256은 0)
            w.Write((byte)0); w.Write((byte)0);        // 색 수 · 예약
            w.Write((ushort)1); w.Write((ushort)32);   // planes · 비트
            w.Write(png.Length); w.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in frames) w.Write(png);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>ICO를 (변, PNG 바이트) 프레임들로 풂</summary>
    /// <param name="ico">ICO 바이트</param>
    /// <returns>들어 있는 차례 그대로의 프레임</returns>
    /// <exception cref="InvalidDataException">아이콘 머리가 아니거나, 항목·프레임이 바이트 밖에 있거나, 프레임이 정사각형이 아님</exception>
    public static IReadOnlyList<(int Size, byte[] Png)> UnpackIco(byte[] ico)
    {
        var bytes = ico.AsSpan();
        int count = bytes.Length < 6 ? 0 : BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]);
        if (count == 0 || BinaryPrimitives.ReadUInt16LittleEndian(bytes) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]) != 1 || bytes.Length < 6 + 16 * count)
            throw new InvalidDataException("not an icon");   // 예약 0 · 형식 1(아이콘) · 항목이 다 들어 있어야 함
        var frames = new List<(int Size, byte[] Png)>(count);
        for (int i = 0; i < count; i++)
        {
            var entry = bytes.Slice(6 + 16 * i, 16);
            int width = entry[0] == 0 ? 256 : entry[0], height = entry[1] == 0 ? 256 : entry[1];
            long length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]), offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (width != height || length == 0 || offset + length > bytes.Length)
                throw new InvalidDataException($"icon frame {i}");   // 정사각형이 아니거나 프레임이 바이트 밖
            frames.Add((width, bytes.Slice((int)offset, (int)length).ToArray()));
        }
        return frames;
    }

    /// <summary>후보에서 처음 풀리는 쪽의 가운데 정사각형을 256 캔버스에 그림</summary>
    /// <returns>(그 쪽의 차례, 캔버스, 풀어 본 수). 풀린 쪽이 없으면 캔버스 null</returns>
    /// <remarks>입출력 오류는 그대로 던짐</remarks>
    private static (int Index, Mat? Canvas, int Tried) Draw(IReadOnlyList<string> candidates)
    {
        int tries = Math.Min(candidates.Count, MaxTries);
        for (int i = 0; i < tries; i++)
        {
            using var page = ImgIo.Decode(ImgIo.ReadFileBytes(candidates[i]), ImreadModes.Color);
            if (page.Empty()) continue;   // 안 풀리는 쪽이면 다음 쪽
            int side = Math.Min(page.Cols, page.Rows);
            using var middle = new Mat(page, new Rect((page.Cols - side) / 2, (page.Rows - side) / 2, side, side));   // 가운데 정사각형 (복사 없는 ROI)
            return (i, Resized(middle, CanvasSide), i + 1);
        }
        return (-1, null, tries);
    }

    /// <summary>정사각형 그림을 size×size로 바꿈</summary>
    /// <returns>새 그림 (부르는 쪽이 놓음)</returns>
    /// <remarks>줄이면 Area, 키우면 Cubic (Area로 키우면 계단이 짐), 같으면 복사</remarks>
    private static Mat Resized(Mat square, int size)
    {
        var resized = new Mat();
        if (square.Cols == size && square.Rows == size) square.CopyTo(resized);
        else Cv2.Resize(square, resized, new Size(size, size), 0, 0, square.Cols > size ? InterpolationFlags.Area : InterpolationFlags.Cubic);
        return resized;
    }

    /// <summary>BGR 그림을 알파 255인 8비트 RGBA PNG로 묶음 (ICO 프레임의 증명된 꼴)</summary>
    private static byte[] Png(Mat bgr)
    {
        using var bgra = new Mat();
        Cv2.CvtColor(bgr, bgra, ColorConversionCodes.BGR2BGRA);
        if (!Cv2.ImEncode(".png", bgra, out var png, new[] { (int)ImwriteFlags.PngCompression, PngLevel }))   // 결과를 돌려주는 int[] 꼴 (ImageEncodingParam 꼴은 결과를 버림)
            throw new InvalidOperationException(nameof(Cv2.ImEncode));   // 못 묶으면 그 작품의 실패
        return png;
    }

    /// <summary>BGR 그림을 화면이 놓을 바이트로 옮김</summary>
    private static ImgIo.Thumb ToThumb(Mat bgr)
    {
        int rows = bgr.Rows, cols = bgr.Cols;
        var bytes = new byte[cols * rows * 3];
        for (int y = 0; y < rows; y++)   // 줄 끝에 채움이 있을 수 있어 줄마다 옮김
            Marshal.Copy(bgr.Ptr(y), bytes, y * cols * 3, cols * 3);
        return new ImgIo.Thumb(bytes, cols, rows);
    }
}

/// <summary>표지 아이콘을 만든 결과</summary>
/// <param name="Index">표지로 쓴 쪽의 후보 안 차례 (없으면 -1)</param>
/// <param name="Ico">ICO 바이트. null이면 MaxTries장 안에 풀린 쪽이 없음</param>
/// <param name="Tried">풀어 본 쪽 수</param>
public sealed record CoverMade(int Index, byte[]? Ico, int Tried);
