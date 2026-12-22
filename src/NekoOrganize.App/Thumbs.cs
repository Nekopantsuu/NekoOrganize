using System.Windows.Media;
using System.Windows.Media.Imaging;
using NekoOrganize.Core;
using NekoOrganize.Core.Engine;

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
    public static Task<BitmapSource?> LoadAsync(string path, int maxHeight) => RunAsync(() => ImgIo.ReadThumb(path, maxHeight));

    /// <summary>작품에 입힐 표지를 그려 봄 (입히기와 같은 그림)</summary>
    /// <param name="candidates">표지로 해 볼 쪽들의 경로 (차례대로)</param>
    /// <param name="side">그림의 변</param>
    /// <returns>얼린 비트맵. 그릴 쪽이 없으면 null</returns>
    public static Task<BitmapSource?> LoadCoverAsync(IReadOnlyList<string> candidates, int side) => RunAsync(() => CoverIcon.Preview(candidates, side));

    /// <summary>작품에 달린 표지 아이콘의 그림을 읽음</summary>
    /// <param name="path">.cover.ico의 경로</param>
    /// <param name="side">그림의 변</param>
    /// <returns>얼린 비트맵. 못 읽으면 null</returns>
    public static Task<BitmapSource?> LoadIcoAsync(string path, int side) => RunAsync(() => CoverIcon.PreviewIco(path, side));

    /// <summary>그림 하나를 백그라운드에서 읽어 얼린 비트맵으로 바꿈 (한꺼번에 도는 수는 Gate가 제한)</summary>
    /// <param name="read">그림을 읽는 Core의 함수 (못 읽으면 null)</param>
    private static async Task<BitmapSource?> RunAsync(Func<ImgIo.Thumb?> read)
    {
        await Gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var thumb = read();
                if (thumb == null) return null;
                var bitmap = BitmapSource.Create(thumb.Width, thumb.Height, 96, 96, PixelFormats.Bgr24, null, thumb.Bgr, thumb.Width * 3);
                bitmap.Freeze();
                return (BitmapSource?)bitmap;
            });
        }
        finally { Gate.Release(); }
    }
}
