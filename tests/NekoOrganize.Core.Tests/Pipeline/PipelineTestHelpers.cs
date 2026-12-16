using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Pipeline;
using OpenCvSharp;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>러너를 모는 시험이 함께 쓰는 도우미 — 캐시·시각의 이음새를 임시 폴더와 고정 값으로 꽂는다(실제 %AppData%를 건드리지 않는다).</summary>
internal static class PipelineTestHelpers
{
    public static readonly DateTime Now = new(2026, 12, 9, 10, 20, 30);

    /// <summary>진행 보고를 받은 차례대로 모은다(Progress&lt;T&gt;는 다른 스레드로 넘겨 차례가 섞인다).</summary>
    public sealed class ListProgress : IProgress<JobProgress>
    {
        private readonly List<JobProgress> _items = [];
        public Action<JobProgress>? OnReport { get; set; }

        public void Report(JobProgress value)
        {
            lock (_items) _items.Add(value);
            OnReport?.Invoke(value);
        }

        public List<JobProgress> Items
        {
            get { lock (_items) return [.. _items]; }
        }
    }

    /// <summary>캐시는 임시 폴더에, 시각은 고정으로 둔 러너.</summary>
    public static PipelineRunner Runner(TempDir t, AppSettings? settings = null) =>
        new(settings ?? new AppSettings()) { CacheDirOverride = t.At("cache"), NowOverride = () => Now };

    /// <summary>그림 없이 도는 지문 대역: 파일 이름이 p12.jpg면 12번 그림, blank…면 빈 쪽, bad…면 못 읽은 쪽.</summary>
    public static PageHash? FakeHash(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.StartsWith("blank")) return HashTestHelpers.Blank();
        if (name.StartsWith("bad")) return null;
        return HashTestHelpers.Picture(int.Parse(name.TrimStart('p')));
    }

    /// <summary>가짜 쪽 파일(p1.jpg …)이 든 작품 폴더 — FakeHash와 짝이다.</summary>
    public static string MakeFakeBook(string folder, params int[] pictureIds) =>
        LibraryTestHelpers.MakeBook(folder, [.. pictureIds.Select(id => $"p{id}.jpg")]);

    /// <summary>가짜 쪽이 first번부터 count장인 작품 폴더.</summary>
    public static string MakeFakeBook(string folder, int first, int count) =>
        MakeFakeBook(folder, [.. Enumerable.Range(first, count)]);

    /// <summary>NekoManga 결과 폴더를 흉내 낸다: 쪽 p{id}.png와 .neko\p{id}.owner(원본 p{id}.jpg의 전체 경로·크기, 해시 없음) + 식자 기록 .neko\p{id}.json(번역한 결과) — FakeHash와 짝이다.</summary>
    public static string MakeFakeResult(string sourceFolder, string resultFolder, params int[] ids)
    {
        LibraryTestHelpers.MakeBook(resultFolder, [.. ids.Select(id => $"p{id}.png")]);
        Directory.CreateDirectory(Path.Combine(resultFolder, ".neko"));
        foreach (int id in ids)
        {
            var source = Path.Combine(sourceFolder, $"p{id}.jpg");
            File.WriteAllText(Path.Combine(resultFolder, ".neko", $"p{id}.owner"),
                System.Text.Json.JsonSerializer.Serialize(new { Source = source, SrcLen = new FileInfo(source).Length }));
            File.WriteAllText(Path.Combine(resultFolder, ".neko", $"p{id}.json"), "{}");
        }
        return resultFolder;
    }

    /// <summary>진짜 그림 파일로 작품 폴더를 쓴다: 쪽마다 합성 쪽을 그리고 edit로 손본 뒤 그 확장자로 저장한다.</summary>
    public static string WriteWork(string folder, IEnumerable<int> arts, string ext = ".png", int text = 1, bool verticalText = true, Func<Mat, int, Mat>? edit = null)
    {
        Directory.CreateDirectory(folder);
        int number = 1;
        foreach (int art in arts)
        {
            using var page = SyntheticPages.Draw(art, text: text, verticalText: verticalText);
            using var final = edit?.Invoke(page, art) ?? page.Clone();
            Assert.True(Cv2.ImEncode(ext, final, out var bytes));
            File.WriteAllBytes(Path.Combine(folder, $"{number++:000}{ext}"), bytes);
        }
        return folder;
    }

    /// <summary>검열된 원본처럼 손본다(모자이크 + 막대).</summary>
    public static Mat Censored(Mat page, int art)
    {
        using var mosaic = SyntheticPages.Mosaic(page, new Rect(page.Cols / 3, page.Rows / 2, page.Cols / 5, page.Rows / 8));
        return SyntheticPages.Bars(mosaic, seed: art, count: 3);
    }

    /// <summary>다른 곳에서 받은 판처럼 손본다(작게 줄임).</summary>
    public static Mat Smaller(Mat page, int art) => SyntheticPages.Resized(page, 0.8);
}
