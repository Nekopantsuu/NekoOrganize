using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>BookClass — 분류의 우선순위와 두 성질(무검열·번역). 우선순위가 뒤집히면 좋은 판이 치워진다.</summary>
public class BookClassTests
{
    [Fact]
    public void Priority_IsUncensoredTranslated_Uncensored_Translated_Raw()
    {
        // 사용자가 정한 차례: 무검열 번역완료 > 무검열 > 번역완료 > 미번역. 숫자가 작을수록 우선이다
        Assert.Equal([BookClass.UncensoredTranslated, BookClass.Uncensored, BookClass.Translated, BookClass.Raw], BookClasses.All);
        Assert.Equal([0, 1, 2, 3], BookClasses.All.Select(c => (int)c));
        Assert.Equal(BookClasses.All, Enum.GetValues<BookClass>().Order());
    }

    [Theory]
    [InlineData(BookClass.UncensoredTranslated, true, true)]
    [InlineData(BookClass.Uncensored, true, false)]
    [InlineData(BookClass.Translated, false, true)]
    [InlineData(BookClass.Raw, false, false)]
    public void Flags_AndOf_AreInverse(BookClass c, bool uncensored, bool translated)
    {
        Assert.Equal(uncensored, BookClasses.IsUncensored(c));
        Assert.Equal(translated, BookClasses.IsTranslated(c));
        Assert.Equal(c, BookClasses.Of(uncensored, translated));
    }

    [Theory]
    [InlineData("UncensoredTranslated", BookClass.UncensoredTranslated)]
    [InlineData("Uncensored", BookClass.Uncensored)]
    [InlineData("Translated", BookClass.Translated)]
    [InlineData("Raw", BookClass.Raw)]
    [InlineData(" raw ", BookClass.Raw)]
    [InlineData("uncensoredtranslated", BookClass.UncensoredTranslated)]
    public void TryParse_KnownCode_InAnyCase(string code, BookClass expected)
    {
        Assert.True(BookClasses.TryParse(code, out var c));
        Assert.Equal(expected, c);
        Assert.Equal(expected.ToString(), BookClasses.Code(c));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]          // 숫자는 코드가 아니다 — Enum.Parse는 숫자도 받는다
    [InlineData("3")]
    [InlineData("7")]
    [InlineData("Censored")]
    [InlineData("Raw,Translated")]
    [InlineData(null)]
    public void TryParse_AnythingElse_IsRefused(string? code) => Assert.False(BookClasses.TryParse(code, out _));

    [Fact]
    public void Name_IsTheKoreanLabel_ForEachClass()
    {
        // 시험은 한국어로 돈다 — 화면 이름은 보여 줄 때 번역한다
        Assert.Equal("무검열 번역완료", BookClasses.Name(BookClass.UncensoredTranslated));
        Assert.Equal("무검열", BookClasses.Name(BookClass.Uncensored));
        Assert.Equal("번역완료", BookClasses.Name(BookClass.Translated));
        Assert.Equal("미번역", BookClasses.Name(BookClass.Raw));
    }
}
