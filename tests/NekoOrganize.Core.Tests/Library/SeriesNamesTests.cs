using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>SeriesNames — 작품 폴더 이름에서 시리즈 제목(열쇠)과 권 번호를 읽음. 글만 다룸(파일 없음).
/// 같은 시리즈의 권들이 같은 열쇠를 얻고, 다른 작품이 같은 열쇠를 얻지 않아야 함.</summary>
public class SeriesNamesTests
{
    [Fact]
    public void Parse_DownloadedNames_OfOneSeries_ShareTheKey_AndReadTheVolume()
    {
        var one = SeriesNames.Parse("[Doji Ro] #Yuuryou Shoujo [Kougaku Shien Ban] ~Okane o Harau to Shite Kureru Onnanoko~ ｜ #유료소녀 [고액지원판] ~ 돈을 (1956359) [Korean]");
        var two = SeriesNames.Parse("[Doji Ro] #Yuuryou Shoujo 2 [Kougaku Shien Ban] ~Okane o Harau to Shite Kureru Onnanoko~ ｜ 유료소녀2 [고액지원판] ~돈 (2326276) [Korean]");
        var three = SeriesNames.Parse("[Doji Ro] #Yuuryou Shoujo 3 [Kougaku Shien Ban] ~Okane~ 〈Kanketsu〉  ｜ 유료소녀 (2354409) [Korean]");
        var extra = SeriesNames.Parse("[Doji Ro] #Yuuryou Shoujo [Tokubetsu Hen] ~Tankoubon o Kau~ ｜ #유료소녀 ~단행본 (2967807) [Korean]");

        Assert.Equal("yuuryoushoujo", one.Key);
        Assert.All(new[] { two, three, extra }, n => Assert.Equal(one.Key, n.Key));
        Assert.Equal((null, 2.0, 3.0), (one.Number, two.Number, three.Number));
        Assert.Equal((false, false, true), (one.Special, two.Special, extra.Special));
        Assert.Equal("[Doji Ro] Yuuryou Shoujo", two.Title);
    }

    [Theory]
    [InlineData("제목 2권", "제목", 2)]
    [InlineData("제목 Vol.3", "제목", 3)]
    [InlineData("Title vol 12", "title", 12)]
    [InlineData("Title Ch. 4", "title", 4)]
    [InlineData("Title #5", "title", 5)]
    [InlineData("Title 2.5", "title", 2.5)]
    [InlineData("タイトル 第3話", "タイトル", 3)]
    [InlineData("タイトル 上", "タイトル", 1)]
    [InlineData("タイトル 下", "タイトル", 3)]
    [InlineData("タイトル 後編", "タイトル", 3)]
    [InlineData("Title Zenpen", "title", 1)]
    [InlineData("제목 후편", "제목", 3)]
    [InlineData("Title II", "title", 2)]
    [InlineData("(C99) [Circle (Artist)] Title 2 [Korean]", "title", 2)]
    public void Parse_ReadsCommonVolumeMarks(string name, string key, double number)
    {
        var parsed = SeriesNames.Parse(name);

        Assert.Equal(key, parsed.Key);
        Assert.Equal(number, parsed.Number);
    }

    [Theory]
    [InlineData("Just A Title")]
    [InlineData("[Artist] 그냥 제목 [Korean]")]
    [InlineData("2023")]                 // 숫자뿐인 이름은 제목이 없음 → 권 번호로 안 읽음
    [InlineData("Title 2023")]           // 네 자리 수는 권 번호가 아님
    public void Parse_NoVolumeMark_HasNoNumber(string name)
    {
        Assert.Null(SeriesNames.Parse(name).Number);
    }

    [Theory]
    [InlineData("[도지로] 유료소녀 4 [Korean]", "도지로")]
    [InlineData("(C99) [サークル (作者)] 題名", "サークル (作者)")]   // 서클 (작가) 꼴은 바깥 괄호 그대로
    [InlineData("  [ 작가 ]  제목", "작가")]
    [InlineData("題名 [作者]", "")]                                  // 맨 앞이 아님
    [InlineData("(1234567) 題名", "")]
    [InlineData("제목만", "")]
    public void ArtistOf_ReadsOnlyTheLeadingBracket(string name, string expected) => Assert.Equal(expected, SeriesNames.ArtistOf(name));

    [Fact]
    public void Parse_DifferentTitles_HaveDifferentKeys_AndPunctuationDoesNotMatter()
    {
        Assert.NotEqual(SeriesNames.Parse("Title A 2").Key, SeriesNames.Parse("Title B 2").Key);
        Assert.Equal(SeriesNames.Parse("Title-A!  2").Key, SeriesNames.Parse("title a 3").Key);
    }

    [Fact]
    public void Parse_OnlyBrackets_HasAnEmptyKey()
    {
        Assert.Equal("", SeriesNames.Parse("[Artist] (123)").Key);
    }
}
