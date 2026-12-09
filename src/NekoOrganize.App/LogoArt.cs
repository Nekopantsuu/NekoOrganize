using System.IO;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Pen = System.Windows.Media.Pen;
using Application = System.Windows.Application;
using System.Windows.Media.Imaging;

namespace NekoOrganize.App;

/// <summary>만화책을 쌓아 정리하는 고양이 로고 — 더미 너머로 내다보며 맨 위 책을 올려놓는 중 (일본 흑백 만화풍: 굵은 먹선 + 종이 흰 면)</summary>
/// <remarks>앱 표시와 app.ico 생성(--render-logo)이 같은 그림을 씀</remarks>
public static class LogoArt
{
    // 좌표계 0..100. 위에 고양이 머리, 아래에 만화책 세 권의 더미 (턱은 더미에 가려지고, 기울어진 맨 위 책의 양 모서리를 앞발로 잡음)
    private static readonly Geometry Head = Geometry.Parse(
        "M 30.4,26.8 L 23.4,3 L 43,12.8 L 57,12.8 L 76.6,3 L 69.6,26.8 " +
        "C 76.6,32.4 78,43.6 72.4,52 C 64,61.8 36,61.8 27.6,52 C 22,43.6 23.4,32.4 30.4,26.8 Z");
    private static readonly Geometry Eyes = Ellipses((39.2, 36.3, 3.7, 5.1), (60.8, 36.3, 3.7, 5.1));
    private static readonly Geometry EyesBig = Ellipses((38.6, 36, 5, 6.4), (61.4, 36, 5, 6.4));
    private static readonly Geometry Mouth = Geometry.Parse("M 50,39.8 L 50,42.6 M 44.4,42.6 Q 47.2,46.6 50,42.6 Q 52.8,46.6 55.6,42.6");
    private static readonly Geometry Whiskers = Geometry.Parse(
        "M 20.5,32.5 L 31.8,35.8 M 21.5,40.3 L 31.8,40 M 79.5,30.5 L 68.2,34.6 M 76.5,36.6 L 68.2,38.4");
    // 맨 위 책의 모서리에 얹은 앞발과 발가락 금 (맨 위 책과 같이 기울어짐)
    private static readonly Geometry Paws = Geometry.Parse("M 10,55.3 C 10,46 24,46 24,55.3 Z M 77,55.3 C 77,46 91,46 91,55.3 Z");
    private static readonly Geometry Toes = Geometry.Parse("M 14.7,50 L 14.7,53.3 M 19.3,50 L 19.3,53.3 M 81.7,50 L 81.7,53.3 M 86.3,50 L 86.3,53.3");
    // 책등의 띠 (먹선) — 맨 위 책(기울어짐)과 맨 아래 책
    private static readonly Geometry TopBands = Geometry.Parse("M 23,54 L 23,68 M 78,54 L 78,68");
    private static readonly Geometry BottomBands = Geometry.Parse("M 18,82 L 18,96 M 80,82 L 80,96");

    /// <summary>타원 여럿을 한 Geometry로 묶음</summary>
    private static Geometry Ellipses(params (double X, double Y, double Rx, double Ry)[] items)
    {
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var (x, y, rx, ry) in items) group.Children.Add(new EllipseGeometry(new Point(x, y), rx, ry));
        return group;
    }

    /// <summary>로고 그림을 만듦</summary>
    /// <param name="ink">먹선 브러시</param>
    /// <param name="paper">종이 면 브러시</param>
    /// <param name="tone">톤(회색) 면 브러시 — 책 한 권에 깔림. 안 주면 종이색</param>
    /// <param name="simple">작게 보일 그림인지 (true면 입·수염·앞발·띠를 빼고 선을 굵게 — 제목 줄·작은 아이콘)</param>
    /// <returns>로고 Drawing (좌표 0..100)</returns>
    public static Drawing Build(Brush ink, Brush paper, Brush? tone = null, bool simple = false)
    {
        tone ??= paper;
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            var bold = new Pen(ink, simple ? 8 : 6) { LineJoin = PenLineJoin.Miter };
            var line = new Pen(ink, simple ? 6.5 : 4.5) { LineJoin = PenLineJoin.Miter };
            var thin = new Pen(ink, 2.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

            // 뒤: 더미 너머로 내다보는 고양이
            dc.DrawGeometry(paper, bold, Head);
            dc.DrawGeometry(ink, null, simple ? EyesBig : Eyes);
            if (!simple)
            {
                dc.DrawGeometry(null, new Pen(ink, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Mouth);
                dc.DrawGeometry(null, thin, Whiskers);
            }
            // 앞: 엇갈려 쌓은 만화책 세 권 (아래에서부터 톤·먹·종이). 맨 위 책은 막 올려놓는 중이라 오른쪽이 살짝 들려 있음
            dc.DrawRectangle(tone, line, new Rect(11, 82, 76, 14));
            dc.DrawRectangle(ink, line, new Rect(21, 68, 70, 14));
            if (!simple)
            {
                dc.DrawGeometry(null, new Pen(ink, 2.6), BottomBands);
                dc.DrawRectangle(paper, null, new Rect(28, 72.6, 6, 5));       // 먹색 책의 딱지
                dc.DrawRectangle(paper, null, new Rect(42, 73.3, 32, 3.6));    // 먹색 책의 제목
                dc.DrawRectangle(ink, null, new Rect(30, 86.8, 34, 4.5));      // 맨 아래 책의 제목
            }
            dc.PushTransform(new RotateTransform(-5, 16, 68));
            dc.DrawRectangle(paper, line, new Rect(16, 54, 68, 14));
            if (!simple)
            {
                dc.DrawGeometry(null, new Pen(ink, 2.6), TopBands);
                dc.DrawRectangle(ink, null, new Rect(32, 58.8, 26, 4.5));      // 맨 위 책의 제목
                // 맨 위 책의 모서리에 얹은 앞발
                dc.DrawGeometry(paper, new Pen(ink, 3.8) { LineJoin = PenLineJoin.Round }, Paws);
                dc.DrawGeometry(null, new Pen(ink, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Toes);
            }
            dc.Pop();
        }
        return g;
    }

    /// <summary>--render-logo용: 흰 종이·검정 먹선 PNG들을 그려 ICO로 묶음</summary>
    /// <param name="path">저장할 .ico 경로</param>
    public static void WriteIco(string path)
    {
        int[] sizes = [256, 64, 48, 40, 32, 24, 20, 16];
        var tone = new SolidColorBrush(Color.FromRgb(0xD6, 0xD6, 0xD6));
        var pngs = new List<byte[]>();
        foreach (var size in sizes)
        {
            var drawing = Build(Brushes.Black, Brushes.White, tone, simple: size <= 32);   // 작은 크기는 단순한 그림 (세부가 1픽셀 아래로 뭉개짐)
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                // 테두리 획이 안 잘리게 안쪽으로 살짝 축소
                double s = size / 112.0;
                dc.PushTransform(new TranslateTransform(size * 0.055, size * 0.055));
                dc.PushTransform(new ScaleTransform(s, s));
                dc.DrawDrawing(drawing);
            }
            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var ms = new MemoryStream();
            enc.Save(ms);
            pngs.Add(ms.ToArray());
        }

        // ICO 컨테이너 (PNG 항목, Vista 이후 지원)
        using var f = new BinaryWriter(File.Create(path));
        f.Write((ushort)0); f.Write((ushort)1); f.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            int sz = sizes[i];
            f.Write((byte)(sz == 256 ? 0 : sz)); f.Write((byte)(sz == 256 ? 0 : sz));
            f.Write((byte)0); f.Write((byte)0);
            f.Write((ushort)1); f.Write((ushort)32);
            f.Write(pngs[i].Length); f.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) f.Write(p);
    }
}
