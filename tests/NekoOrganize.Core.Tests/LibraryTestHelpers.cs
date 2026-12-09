using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests;

/// <summary>임시 폴더에 작품 폴더를 만드는 도우미 — 훑기·옮기기 시험은 파일의 이름·크기만 보므로 쪽은 작은 가짜 파일이다(그림을 읽는 시험은 SyntheticPages로 진짜 그림을 쓴다).</summary>
internal static class LibraryTestHelpers
{
    /// <summary>폴더를 만들고 그 안에 쪽 파일들을 쓴다. 파일마다 내용이 달라 크기도 다르다.</summary>
    public static string MakeBook(string folder, params string[] pageNames)
    {
        Directory.CreateDirectory(folder);
        for (int i = 0; i < pageNames.Length; i++)
            File.WriteAllBytes(Path.Combine(folder, pageNames[i]), new byte[10 + i]);
        return folder;
    }

    /// <summary>쪽이 n장인 작품 폴더(001.jpg …).</summary>
    public static string MakeBook(string folder, int pages) =>
        MakeBook(folder, [.. Enumerable.Range(1, pages).Select(i => $"{i:000}.jpg")]);

    /// <summary>라이브러리 폴더 하나를 훑는다(이름 낱말 없이, 문제는 버린다).</summary>
    public static IReadOnlyList<Book> Scan(string root, BookClass c = BookClass.Raw, NameTags? tags = null) =>
        BookScanner.Scan([new LibraryFolder(c, root)], tags ?? NameTags.None, new List<ScanProblem>());

    /// <summary>정션(이어 붙인 폴더)을 만든다: link가 target을 가리킨다. 지울 때는 Directory.Delete(link) — 가리키는 폴더는 그대로다.</summary>
    public static void MakeJunction(string link, string target)
    {
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
               { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
            p.WaitForExit(15000);
        Assert.True(Directory.Exists(link) && Directory.GetFileSystemEntries(link).Length == Directory.GetFileSystemEntries(target).Length, "전제: 정션을 만들 수 있다(NTFS)");
    }

    /// <summary>훑은 작품 가운데 그 폴더의 것.</summary>
    public static Book BookAt(this IEnumerable<Book> books, string folder) =>
        books.Single(b => string.Equals(b.Path, folder, StringComparison.OrdinalIgnoreCase));
}
