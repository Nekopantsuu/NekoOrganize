using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.LibraryTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>FolderIdentity — 두 경로가 사실은 같은 폴더인가(정션·다른 이름의 경로). 임시 폴더 안에서 정션을 만들어 본다.
/// 같은 폴더를 "중복"으로 보면 하나뿐인 사본을 제 자신을 근거로 치우게 된다.</summary>
public class FolderIdentityTests
{
    [Fact]
    public void SameFolder_ByDifferentSpellings_IsTheSame()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작품 テスト"), 2);

        Assert.True(FolderIdentity.Same(folder, folder));
        Assert.True(FolderIdentity.Same(folder, folder.ToUpperInvariant() + "\\"));
        Assert.True(FolderIdentity.Same(folder, Path.Combine(folder, "..", "작품 テスト")));
    }

    [Fact]
    public void DifferentFolders_EvenWithTheSameContent_AreNotTheSame()
    {
        using var t = new TempDir();

        Assert.False(FolderIdentity.Same(MakeBook(t.At("a", "작품"), 2), MakeBook(t.At("b", "작품"), 2)));
    }

    [Fact]
    public void FolderReachedThroughAJunction_IsTheSame()
    {
        using var t = new TempDir();
        var real = MakeBook(t.At("진짜", "작품"), 2);
        var link = t.At("이어 붙인 폴더");
        MakeJunction(link, t.At("진짜"));
        try
        {
            Assert.True(FolderIdentity.Same(real, Path.Combine(link, "작품")));
            Assert.Equal(FolderIdentity.Of(real), FolderIdentity.Of(Path.Combine(link, "작품")));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void Identity_CarriesTheResolvedPath_OnALocalDisk()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("작품"), 1);

        var id = FolderIdentity.Of(folder)!;

        Assert.NotEqual(0UL, id.Index);
        Assert.StartsWith(@"\\?\Volume{", id.FinalPath);          // 볼륨 GUID 꼴 (드라이브 문자가 달라도 같은 볼륨이면 같다)
        Assert.EndsWith(@"\작품", id.FinalPath);
    }

    [Fact]
    public void SameNumbers_OnTwoLocalVolumes_AreDifferentFolders()
    {
        // 디스크를 통째로 복제하면 볼륨 일련번호와 파일 번호가 원본과 똑같다 — 번호만 보면 복제본의 모든 작품이 "같은 폴더"가 되어 판정에서 빠진다
        var original = new FolderIdentity.Id(0x1234ABCD, 77, @"\\?\Volume{11111111-1111-1111-1111-111111111111}\만화\작품");
        var clone = new FolderIdentity.Id(0x1234ABCD, 77, @"\\?\Volume{22222222-2222-2222-2222-222222222222}\만화\작품");

        Assert.False(FolderIdentity.Same(original, clone));
        Assert.True(FolderIdentity.Same(original, original with { FinalPath = original.FinalPath!.ToUpperInvariant() }));
    }

    [Fact]
    public void SameNumbers_OnNetworkPathsUnderDifferentNames_AreTheSameFolder()
    {
        // 같은 공유 폴더를 서버 이름과 IP 주소로 넣은 경우: 풀어 낸 경로는 다르지만 번호가 같다
        var byName = new FolderIdentity.Id(0x1234ABCD, 77, @"\\?\UNC\nas\share\만화\작품");
        var byAddress = new FolderIdentity.Id(0x1234ABCD, 77, @"\\?\UNC\192.168.0.5\share\만화\작품");
        var local = new FolderIdentity.Id(0x1234ABCD, 77, @"\\?\Volume{11111111-1111-1111-1111-111111111111}\share\만화\작품");

        Assert.True(FolderIdentity.Same(byName, byAddress));
        Assert.True(FolderIdentity.Same(byName, local));          // 제 PC의 공유 폴더를 네트워크 경로로도 넣은 경우
        Assert.False(FolderIdentity.Same(byName, byAddress with { Index = 78 }));
        Assert.False(FolderIdentity.Same(byName, byAddress with { Volume = 1 }));
    }

    [Fact]
    public void FolderWithoutAFileNumber_IsTheSameOnlyByItsResolvedPath()
    {
        // 파일 번호를 안 주는 파일 시스템(일부 네트워크·가상 드라이브)은 번호가 0이다 — 0끼리 같다고 하면 모든 폴더가 한 폴더가 된다
        var a = new FolderIdentity.Id(0, 0, @"\\?\UNC\dav\x\a");
        var b = new FolderIdentity.Id(0, 0, @"\\?\UNC\dav\x\b");

        Assert.False(FolderIdentity.Same(a, b));
        Assert.True(FolderIdentity.Same(a, a with { }));
        Assert.False(FolderIdentity.Same(a with { FinalPath = null }, a with { FinalPath = null }));
        Assert.False(FolderIdentity.Same(a, null));
        Assert.False(FolderIdentity.Same((FolderIdentity.Id?)null, null));
    }

    [Fact]
    public void MissingFolder_HasNoIdentity_AndIsNeverTheSame()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("작품"), 1);

        Assert.Null(FolderIdentity.Of(t.At("없는 폴더")));
        Assert.False(FolderIdentity.Same(folder, t.At("없는 폴더")));
        Assert.False(FolderIdentity.Same(t.At("없는 폴더"), t.At("없는 폴더")));   // 모르면 같다고 하지 않는다
    }

    [Fact]
    public void VeryLongPath_StillHasAnIdentity()
    {
        using var t = new TempDir();
        var deep = MakeBook(t.At(new string('가', 80), new string('나', 80), new string('다', 80), new string('라', 60)), 1);
        Assert.True(deep.Length > 260);

        Assert.NotNull(FolderIdentity.Of(deep));
        Assert.True(FolderIdentity.Same(deep, deep));
    }
}
