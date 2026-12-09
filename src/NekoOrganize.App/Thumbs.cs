using System.Windows.Media;
using System.Windows.Media.Imaging;
using NekoOrganize.Core;

namespace NekoOrganize.App;

/// <summary>미리보기용 작은 그림을 백그라운드에서 읽음 (그림 풀기는 Core의 ImgIo)</summary>
public static class Thumbs
{
    /// <summary>한꺼번에 푸는 그림 수 제한 (큰 PNG를 여러 장 같이 풀면 화면이 밀림)</summary>
    private static readonly SemaphoreSlim Gate = new(3);

    /// <summary>그림 파일을 줄여 읽음</summary>
    /// <param name="path">그림 파일 경로</param>
    /// <param name="maxHeight">세로의 한도</param>
    /// <returns>얼린 비트맵 (다른 스레드에서 써도 됨). 못 읽으면 null</returns>
    public static async Task<BitmapSource?> LoadAsync(string path, int maxHeight)
    {
        await Gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var thumb = ImgIo.ReadThumb(path, maxHeight);
                if (thumb == null) return null;
                var bitmap = BitmapSource.Create(thumb.Width, thumb.Height, 96, 96, PixelFormats.Bgr24, null, thumb.Bgr, thumb.Width * 3);
                bitmap.Freeze();
                return (BitmapSource?)bitmap;
            });
        }
        finally { Gate.Release(); }
    }
}
