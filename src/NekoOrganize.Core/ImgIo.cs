using OpenCvSharp;

namespace NekoOrganize.Core;

/// <summary>쪽 그림 읽기와 글·바이트·숨김 파일 쓰기의 관문 (한글·일본어 경로에서도 안 깨짐)</summary>
/// <remarks>
/// Cv2.ImRead는 경로를 ANSI로 넘겨 한글·일본어 경로에서 터짐 → 파일은 .NET이 읽고 OpenCV는 메모리 버퍼만 처리함.
/// 못 읽은 그림은 빈 Mat → 호출부가 Empty()를 보고 그 쪽을 "읽지 못함"으로 둠.
/// 글·바이트 파일(설정·기록·캐시)은 임시 파일에 다 쓴 뒤 바꿔치기함.
/// </remarks>
public static class ImgIo
{
    /// <summary>읽을 수 있는 그림 확장자 (소문자, 점 포함)</summary>
    /// <remarks>번들 OpenCV가 실제로 푸는 것만 둠 (시험이 확장자마다 읽어 봄)</remarks>
    public static readonly string[] ImageExts =
        [".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".jp2"];

    /// <summary>쪽 그림이지만 코덱이 없어 못 읽는 확장자</summary>
    /// <remarks>쪽으로는 셈 (안 세면 그 작품이 쪽이 적은 작품으로 보임). 이런 쪽이 든 작품은 판정에서 뺌</remarks>
    public static readonly string[] UnreadableImageExts = [".avif", ".heic", ".heif", ".jxl"];

    /// <summary>읽을 수 있는 그림 확장자인지 확인</summary>
    /// <returns>읽을 수 있는 그림이면 true</returns>
    public static bool IsImageFile(string path) =>
        ImageExts.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>쪽 그림 파일인지 확인 (읽을 수 있든 없든)</summary>
    /// <returns>쪽 그림이면 true. 이름이 점으로 시작하면 false</returns>
    public static bool IsPageFile(string path)
    {
        if (Path.GetFileName(path).StartsWith('.')) return false;   // 점으로 시작하는 파일은 쪽이 아님 (맥 압축의 자원 포크 ._이름.jpg)
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ImageExts.Contains(ext) || UnreadableImageExts.Contains(ext);
    }

    /// <summary>그림을 읽는 부품(OpenCV 네이티브 DLL)이 뜨는지 확인</summary>
    /// <returns>뜨면 null, 안 뜨면 까닭</returns>
    /// <remarks>번들 OpenCV는 Media Foundation에 기대서, 그것이 없는 Windows(N 에디션)에서는 DLL이 안 뜸</remarks>
    public static string? LoadProblem()
    {
        try
        {
            using var probe = new Mat(1, 1, MatType.CV_8UC1);
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or BadImageFormatException)
        {
            return (ex.InnerException ?? ex).Message;
        }
    }

    /// <summary>경로의 그림을 읽음</summary>
    /// <param name="path">그림 파일 경로</param>
    /// <param name="mode">읽기 방식 (지문은 ReducedGrayscale4로 줄여 읽음)</param>
    /// <returns>그림. 못 읽으면 빈 Mat (없는 파일·잠긴 파일·0바이트·깨진 파일·코덱 없는 형식)</returns>
    public static Mat Read(string path, ImreadModes mode = ImreadModes.Color)
    {
        try { return Decode(File.ReadAllBytes(path), mode); }
        catch (Exception ex) when (!IsLoadFailure(ex))
        {
            return new Mat();
        }
    }

    /// <summary>파일의 바이트를 읽음</summary>
    /// <returns>파일 내용. 입출력 오류(없음·잠김·권한)는 그대로 던짐</returns>
    /// <remarks>못 읽은 것과 읽었는데 안 풀리는 것을 가려야 하는 곳(표지 쪽)이 씀 → 풀기는 Decode로</remarks>
    public static byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);

    /// <summary>그림 파일의 바이트를 풂</summary>
    /// <param name="bytes">그림 파일 내용</param>
    /// <param name="mode">읽기 방식</param>
    /// <returns>그림. 못 풀면 빈 Mat (0바이트·깨진 바이트·코덱 없는 형식)</returns>
    public static Mat Decode(byte[] bytes, ImreadModes mode = ImreadModes.Color)
    {
        if (bytes.Length == 0) return new Mat();   // 0바이트면 ImDecode가 던짐
        try { return Cv2.ImDecode(bytes, mode); }
        catch (Exception ex) when (!IsLoadFailure(ex)) { return new Mat(); }
    }

    /// <summary>그림 파일의 탓이 아니라 읽는 부품(네이티브 DLL)이 안 뜬 예외인지 (이것은 삼키지 않음 — 모든 쪽이 못 읽은 쪽이 됨)</summary>
    private static bool IsLoadFailure(Exception ex) => ex is DllNotFoundException or TypeInitializationException or BadImageFormatException;

    /// <summary>경로의 그림을 지문용 회색조로 읽음</summary>
    /// <param name="width">그림의 원래 가로 (줄여 읽어도 원래 크기). 못 읽으면 0</param>
    /// <param name="height">그림의 원래 세로</param>
    /// <returns>회색조 그림 (JPEG은 1/4로 줄인 것). 못 읽으면 빈 Mat</returns>
    public static Mat ReadGray(string path, out int width, out int height)
    {
        width = height = 0;
        try { return DecodeGray(File.ReadAllBytes(path), out width, out height); }
        catch (Exception ex) when (!IsLoadFailure(ex))
        {
            // 쪽 하나의 어떤 실패든(잠김·너무 큰 그림·디코더 오류) 그 쪽만 "못 읽음"으로 둠 (몇 시간짜리 찾기가 파일 하나로 멈추지 않게)
            width = height = 0;
            return new Mat();
        }
    }

    /// <summary>그림 파일의 바이트를 지문용 회색조로 풂</summary>
    /// <param name="width">그림의 원래 가로 (줄여 읽어도 원래 크기). 못 풀면 0</param>
    /// <param name="height">그림의 원래 세로</param>
    /// <returns>회색조 그림. 못 풀면 빈 Mat</returns>
    /// <remarks>JPEG만 1/4로 줄여 읽음 (디코더가 평균 내며 줄여 빠르고 고름).
    /// 다른 형식의 줄여 읽기는 픽셀을 건너뛰어 가는 선이 해상도마다 다르게 잡힘 → 통째로 읽고 지문 쪽에서 면적 평균으로 줄임</remarks>
    public static Mat DecodeGray(byte[] bytes, out int width, out int height)
    {
        width = height = 0;
        if (bytes.Length == 0) return new Mat();   // 0바이트면 ImDecode가 던짐
        bool jpeg = bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8;
        try
        {
            var img = Cv2.ImDecode(bytes, jpeg ? ImreadModes.ReducedGrayscale4 : ImreadModes.Grayscale);
            if (img.Empty()) return img;
            (width, height) = (img.Cols, img.Rows);
            if (!jpeg) return img;
            // 줄여 읽은 크기 × 4는 4의 배수로 올림됨 → 머리에 적힌 진짜 크기를 씀 (같은 크기의 다른 형식 사본보다 커 보이지 않게)
            (width, height) = (img.Cols * 4, img.Rows * 4);
            if (JpegSize(bytes) is { } size)
            {
                // 디코더가 EXIF 방향대로 돌려 읽었으면 가로·세로를 바꿈
                var (w, h) = (size.Width >= size.Height) == (img.Cols >= img.Rows) ? size : (size.Height, size.Width);
                if ((w + 3) / 4 == img.Cols && (h + 3) / 4 == img.Rows) (width, height) = (w, h);
            }
            return img;
        }
        catch (OpenCVException)
        {
            width = height = 0;
            return new Mat();
        }
    }

    /// <summary>JPEG 머리에서 그림의 크기를 읽음 (디코더 없이)</summary>
    /// <returns>(가로, 세로). JPEG이 아니거나 틀 머리를 못 찾으면 null</returns>
    internal static (int Width, int Height)? JpegSize(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return null;
        int at = 2;
        while (at + 4 <= bytes.Length)
        {
            if (bytes[at] != 0xFF) return null;                          // 조각의 머리가 아님
            byte marker = bytes[at + 1];
            if (marker == 0xFF) { at++; continue; }                      // 채움 바이트
            if (marker is 0x01 or (>= 0xD0 and <= 0xD8)) { at += 2; continue; }   // 길이가 없는 조각
            if (marker is 0xD9 or 0xDA) return null;                     // 틀 머리 없이 그림 데이터가 시작됨
            int length = bytes[at + 2] << 8 | bytes[at + 3];
            if (length < 2) return null;
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                // 틀 머리(SOF): 길이 2 · 정밀도 1 · 세로 2 · 가로 2
                if (at + 9 > bytes.Length) return null;
                int height = bytes[at + 5] << 8 | bytes[at + 6], width = bytes[at + 7] << 8 | bytes[at + 8];
                return width > 0 && height > 0 ? (width, height) : null;
            }
            at += 2 + length;
        }
        return null;
    }

    /// <summary>미리보기용 작은 그림 (B·G·R 차례의 바이트, 줄마다 Width×3바이트)</summary>
    public sealed record Thumb(byte[] Bgr, int Width, int Height);

    /// <summary>경로의 그림을 미리보기 크기로 줄여 읽음</summary>
    /// <param name="path">그림 파일 경로</param>
    /// <param name="maxHeight">세로의 한도 (이보다 큰 그림만 줄임)</param>
    /// <returns>작은 그림. 못 읽으면 null</returns>
    /// <remarks>화면 쪽이 OpenCV 형식을 몰라도 되게 바이트로 돌려줌 (WebP처럼 Windows 코덱이 없을 수 있는 형식도 같은 길로 읽힘)</remarks>
    public static Thumb? ReadThumb(string path, int maxHeight)
    {
        using var full = Read(path, ImreadModes.Color);
        if (full.Empty()) return null;
        using var small = new Mat();
        if (full.Rows > maxHeight)
            Cv2.Resize(full, small, new Size(Math.Max(1, (int)Math.Round(full.Cols * (double)maxHeight / full.Rows)), maxHeight), 0, 0, InterpolationFlags.Area);
        else full.CopyTo(small);
        int rows = small.Rows, cols = small.Cols;
        var bgr = new byte[cols * rows * 3];
        // 줄 끝에 채움이 있을 수 있어 줄마다 옮김
        for (int y = 0; y < rows; y++)
            System.Runtime.InteropServices.Marshal.Copy(small.Ptr(y), bgr, y * cols * 3, cols * 3);
        return new Thumb(bgr, cols, rows);
    }

    /// <summary>작은 글 파일(설정·기록 json)을 임시 파일 뒤 교체로 씀</summary>
    /// <remarks>반쯤 쓰인 json을 다음 실행이 읽으면 못 읽는 파일이 됨</remarks>
    public static void WriteAllTextAtomic(string path, string text) =>
        WriteViaTemp(path, p => File.WriteAllText(p, text));

    /// <summary>바이트 파일(지문 캐시)을 임시 파일 뒤 교체로 씀</summary>
    public static void WriteAllBytesAtomic(string path, byte[] bytes) =>
        WriteViaTemp(path, p => File.WriteAllBytes(p, bytes));

    /// <summary>작품 폴더 안의 숨김 파일(표지 아이콘·desktop.ini)을 임시 파일 뒤 바꿔치기로 씀</summary>
    /// <param name="path">최종 파일 경로</param>
    /// <param name="bytes">쓸 내용</param>
    /// <param name="attributes">파일에 걸 속성 (바꿔치기 전에 임시 파일에 걸어 그대로 가져가게 함. 보관은 이름 바꾸기가 더함)</param>
    /// <param name="replace">있는 파일을 바꿀지. false인데 있으면 IOException (덮지 않음)</param>
    /// <remarks>
    /// 폴더를 만들지 않음 → 부모 폴더가 없으면 DirectoryNotFoundException (그사이 옮겨진 작품 폴더를 껍데기로 되살리지 않게).
    /// 임시 이름은 점으로 시작함 (남아도 찌꺼기라 작품 폴더의 "다른 것"이 안 됨).
    /// 제자리 쓰기로 물러나지 않음 (숨김·시스템·읽기 전용 파일은 제자리 쓰기가 늘 거부됨). 읽기 전용 대상은 풀지 않고 실패.
    /// </remarks>
    public static void WriteHiddenAtomic(string path, byte[] bytes, FileAttributes attributes, bool replace)
    {
        var tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".nekoorg-{Guid.NewGuid().ToString("N")[..8]}.part");
        var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None);   // 부모 폴더가 없으면 여기서 던짐
        try
        {
            using (stream) stream.Write(bytes);
            File.SetAttributes(tmp, attributes);
            MoveRetrying(tmp, path, replace);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }   // 이 호출이 만든 임시 파일만 치움
    }

    /// <summary>임시 파일에 다 쓴 뒤 제자리로 교체함</summary>
    /// <param name="path">최종 파일 경로</param>
    /// <param name="write">경로를 받아 그 파일에 쓰는 동작</param>
    /// <remarks>
    /// 쓰다 꺼져도 옛 파일이 온전히 남게 함 (같은 볼륨의 Move는 원자적).
    /// 임시 이름은 호출마다 다르고 짧음 (동시 쓰기·MAX_PATH 대비).
    /// 디스크 가득 같은 I/O 오류는 그대로 던짐 (제자리에 다시 쓰면 멀쩡한 옛 파일이 0바이트가 됨).
    /// </remarks>
    private static void WriteViaTemp(string path, Action<string> write)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = $"{path}.{Guid.NewGuid().ToString("N")[..8]}.part";
        try
        {
            try { write(tmp); }
            catch (Exception ex) when (ex is PathTooLongException or DirectoryNotFoundException or NotSupportedException || (ex is UnauthorizedAccessException && !File.Exists(path)))
            { write(path); return; }   // 임시 파일을 못 만들 때만 제자리에 바로 씀
            MoveOrFallback(tmp, path, () => write(path));
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    private static readonly int[] MoveRetryMs = [30, 80, 150, 300];

    /// <summary>임시 파일을 제자리로 교체함. 막히면 재시도하고 끝내 안 되면 direct로 씀</summary>
    /// <param name="tmp">다 쓴 임시 파일</param>
    /// <param name="path">교체할 대상 경로</param>
    /// <param name="direct">끝내 교체가 안 될 때 제자리에 직접 쓰는 동작</param>
    /// <remarks>
    /// OneDrive·백신이 옛 파일을 잠깐 쥐면 rename이 공유 위반·접근 거부로 튕김 → 네 번 재시도함 (합쳐서 0.5초 남짓).
    /// 읽기 전용 대상은 풀지 않음 (사용자가 보호한 것일 수 있어 실패로 알림).
    /// </remarks>
    private static void MoveOrFallback(string tmp, string path, Action direct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { File.Move(tmp, path, overwrite: true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < MoveRetryMs.Length) { Thread.Sleep(MoveRetryMs[attempt]); continue; }
                direct();
                return;
            }
        }
    }

    /// <summary>다 쓴 임시 파일을 제자리로 옮김. 잠깐 막힌 것이면 다시 해 보고 끝내 안 되면 던짐</summary>
    /// <param name="tmp">다 쓴 임시 파일</param>
    /// <param name="path">대상 경로</param>
    /// <param name="replace">있는 파일을 바꿀지</param>
    private static void MoveRetrying(string tmp, string path, bool replace)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { File.Move(tmp, path, overwrite: replace); return; }
            catch (Exception ex) when (attempt < MoveRetryMs.Length && IsTransient(ex))
            {
                Thread.Sleep(MoveRetryMs[attempt]);
            }
        }
    }

    /// <summary>잠깐 막힌 것일 수 있는 오류인지 (접근 거부 5·공유 위반 32·잠금 위반 33 — 이미 있음 183은 아님)</summary>
    private static bool IsTransient(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33);
}
