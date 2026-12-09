using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>LibraryFolder — 설정의 "분류코드|경로" 줄과 목록 사이의 변환. 잘못 읽힌 줄이 엉뚱한 분류로 들어가면 그 폴더의 작품이 잘못 치워진다.</summary>
public class LibraryFolderTests
{
    [Fact]
    public void Parse_OneFolderPerLine_KeepsTheOrder()
    {
        var text = "Uncensored|D:\\만화\\무검열\nRaw|D:\\만화\\원본\r\nUncensoredTranslated|E:\\완성 テスト";

        var folders = LibraryFolder.Parse(text);

        Assert.Equal(
            [new LibraryFolder(BookClass.Uncensored, @"D:\만화\무검열"), new LibraryFolder(BookClass.Raw, @"D:\만화\원본"), new LibraryFolder(BookClass.UncensoredTranslated, @"E:\완성 テスト")],
            folders);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("\n\n  \n")]
    public void Parse_NothingUsable_IsEmpty(string? text) => Assert.Empty(LibraryFolder.Parse(text));

    [Fact]
    public void Parse_LinesItCannotTrust_AreDropped_NotGuessed()
    {
        // 모르는 분류를 아무 분류로나 받으면 그 폴더의 작품이 엉뚱한 우선순위로 견줘진다 — 줄째로 버린다(그 폴더는 훑지 않는다)
        var text = string.Join("\n",
            "Censored|D:\\a",          // 모르는 코드
            "2|D:\\b",                 // 숫자 코드
            "D:\\c",                   // 가름 글자 없음
            "Raw|",                    // 빈 경로
            "Raw|   ",                 // 빈칸뿐인 경로
            "|D:\\d",                  // 빈 코드
            "Translated|D:\\ok");

        Assert.Equal([new LibraryFolder(BookClass.Translated, @"D:\ok")], LibraryFolder.Parse(text));
    }

    [Fact]
    public void Parse_TrimsSpaces_AndTrailingSeparators_ButKeepsADriveRoot()
    {
        var folders = LibraryFolder.Parse("  raw  |  D:\\만화\\원본\\  \nUncensored|E:\\\nTranslated|F:/번역/");

        Assert.Equal(
            [new LibraryFolder(BookClass.Raw, @"D:\만화\원본"), new LibraryFolder(BookClass.Uncensored, @"E:\"), new LibraryFolder(BookClass.Translated, @"F:\번역")],
            folders);
    }

    [Fact]
    public void Parse_SameFolderTwice_KeepsTheFirstLine()
    {
        // 한 폴더에 분류가 둘일 수는 없다 — 대소문자·끝의 역슬래시만 다른 줄도 같은 폴더다
        var folders = LibraryFolder.Parse("Uncensored|D:\\만화\\A\nRaw|d:\\만화\\a\\\nRaw|D:\\만화\\B");

        Assert.Equal([new LibraryFolder(BookClass.Uncensored, @"D:\만화\A"), new LibraryFolder(BookClass.Raw, @"D:\만화\B")], folders);
    }

    [Fact]
    public void Parse_PathWithThePipeLaterInTheLine_SplitsAtTheFirstOne()
    {
        // Windows 경로에는 | 가 올 수 없지만, 손으로 고친 줄이 앱을 죽이면 안 된다
        var folders = LibraryFolder.Parse("Raw|D:\\a|b");

        Assert.Equal([new LibraryFolder(BookClass.Raw, @"D:\a|b")], folders);
    }

    [Fact]
    public void Format_ThenParse_RoundTrips()
    {
        LibraryFolder[] folders = [new(BookClass.UncensoredTranslated, @"D:\만화\완성"), new(BookClass.Raw, @"E:\raw 原本"), new(BookClass.Translated, @"\\nas\share\번역")];

        var text = LibraryFolder.Format(folders);

        Assert.Equal("UncensoredTranslated|D:\\만화\\완성\nRaw|E:\\raw 原本\nTranslated|\\\\nas\\share\\번역", text);
        Assert.Equal(folders, LibraryFolder.Parse(text));
    }

    [Fact]
    public void Format_Nothing_IsEmptyText() => Assert.Equal("", LibraryFolder.Format([]));
}
