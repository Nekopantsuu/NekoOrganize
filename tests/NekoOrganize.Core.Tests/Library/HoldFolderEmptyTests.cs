using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.LibraryTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>HoldFolder.Usage·Empty — 보관 폴더(_nekoorg)에 든 양을 세고, 사용자가 시키면 보관 폴더만 영구 삭제함. 전부 임시 폴더 안에서 돎.
/// 보관 폴더 밖의 것(라이브러리의 작품, 정션이 가리키는 폴더)이 하나라도 지워지면 안 됨.</summary>
public class HoldFolderEmptyTests
{
    /// <summary>라이브러리 폴더 하나: 살아 있는 작품 keep + 보관 폴더에 옮겨 둔 작품 둘(쪽 3장씩)과 기록</summary>
    private static string Library(TempDir t, string name)
    {
        var lib = t.At(name);
        MakeBook(Path.Combine(lib, "keep"), 3);
        MakeBook(Path.Combine(lib, "_nekoorg", "20261209-102030", "dup1"), 3);
        MakeBook(Path.Combine(lib, "_nekoorg", "20261210-090000", "sub", "dup2"), 3);
        File.WriteAllText(Path.Combine(lib, "_nekoorg", "20261209-102030", "moved.json"), "[]");
        return lib;
    }

    [Fact]
    public void Usage_CountsOnlyWhatIsInsideTheHoldFolders()
    {
        using var t = new TempDir();
        var a = Library(t, "a");
        var empty = t.At("no-hold");
        MakeBook(Path.Combine(empty, "keep"), 3);

        var usage = HoldFolder.Usage([a, empty, t.At("missing")]);

        Assert.Equal(1, usage.Folders);
        Assert.Equal(7, usage.Files);   // 쪽 6장 + 기록 1
        Assert.True(usage.Bytes > 0);
    }

    [Fact]
    public void Empty_DeletesTheHoldFolders_AndNothingElse()
    {
        using var t = new TempDir();
        var a = Library(t, "a");
        var b = Library(t, "b");

        var result = HoldFolder.Empty([a, b], CancellationToken.None);

        Assert.Equal(14, result.Deleted);
        Assert.Empty(result.Failed);
        Assert.False(Directory.Exists(Path.Combine(a, "_nekoorg")));
        Assert.False(Directory.Exists(Path.Combine(b, "_nekoorg")));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(a, "keep")).Length);   // 살아 있는 작품은 그대로
        Assert.Equal(3, Directory.GetFiles(Path.Combine(b, "keep")).Length);
        Assert.Equal(0, HoldFolder.Usage([a, b]).Files);
    }

    [Fact]
    public void DeleteRuns_DeletesOnlyThoseRunFolders_AndTheHoldFolderWhenItIsLeftEmpty()
    {
        using var t = new TempDir();
        var a = Library(t, "a");
        var b = Library(t, "b");
        var first = Path.Combine(a, "_nekoorg", "20261209-102030");

        var result = HoldFolder.DeleteRuns([first, Path.Combine(b, "_nekoorg", "20261209-102030"), Path.Combine(b, "_nekoorg", "20261210-090000")], CancellationToken.None);

        Assert.Equal(4 + 7, result.Deleted);
        Assert.Empty(result.Failed);
        Assert.False(Directory.Exists(first));
        Assert.True(Directory.Exists(Path.Combine(a, "_nekoorg", "20261210-090000")));   // 다른 실행의 보관분은 그대로
        Assert.False(Directory.Exists(Path.Combine(b, "_nekoorg")));                       // 다 비었으면 보관 폴더도 치움
        Assert.Equal(3, Directory.GetFiles(Path.Combine(a, "keep")).Length);
    }

    [Fact]
    public void DeleteRuns_AFolderThatIsNotARunFolderOfAHoldFolder_IsRefused()
    {
        // 보관 폴더 바로 아래의 폴더가 아니면 지우지 않음 (경로가 잘못 넘어와도 라이브러리가 지워지지 않게)
        using var t = new TempDir();
        var a = Library(t, "a");

        var result = HoldFolder.DeleteRuns([Path.Combine(a, "keep"), a, Path.Combine(a, "_nekoorg"), Path.Combine(a, "_nekoorg", "20261210-090000", "sub")], CancellationToken.None);

        Assert.Equal(0, result.Deleted);
        Assert.Equal(4, result.Failed.Count);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(a, "keep")).Length);
        Assert.Equal(7, HoldFolder.Usage([a]).Files);
    }

    [Fact]
    public void Empty_ReadOnlyFiles_AreDeletedToo()
    {
        using var t = new TempDir();
        var a = Library(t, "a");
        var page = Directory.GetFiles(Path.Combine(a, "_nekoorg", "20261209-102030", "dup1"))[0];
        File.SetAttributes(page, FileAttributes.ReadOnly);

        var result = HoldFolder.Empty([a], CancellationToken.None);

        Assert.Empty(result.Failed);
        Assert.False(Directory.Exists(Path.Combine(a, "_nekoorg")));
    }

    [Fact]
    public void Empty_AJunctionInsideTheHoldFolder_IsUnlinked_NotFollowed()
    {
        // 보관 폴더 안의 정션이 살아 있는 폴더를 가리켜도 그 안은 지우지 않음
        using var t = new TempDir();
        var a = Library(t, "a");
        var outside = MakeBook(t.At("outside", "precious"), 3);
        var link = Path.Combine(a, "_nekoorg", "20261209-102030", "link");
        MakeJunction(link, outside);
        try
        {
            var result = HoldFolder.Empty([a], CancellationToken.None);

            Assert.Empty(result.Failed);
            Assert.Equal(3, Directory.GetFiles(outside).Length);
            Assert.False(Directory.Exists(Path.Combine(a, "_nekoorg")));
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
        }
    }

    [Fact]
    public void Empty_TheHoldFolderItselfIsAJunction_IsLeftAlone()
    {
        // _nekoorg가 다른 곳을 가리키는 정션이면 무엇이 지워질지 몰라 건드리지 않고 알림
        using var t = new TempDir();
        var lib = t.At("lib");
        MakeBook(Path.Combine(lib, "keep"), 3);
        var outside = MakeBook(t.At("outside", "precious"), 3);
        var link = Path.Combine(lib, "_nekoorg");
        MakeJunction(link, t.At("outside"));
        try
        {
            var result = HoldFolder.Empty([lib], CancellationToken.None);

            Assert.Single(result.Failed);
            Assert.Equal(0, result.Deleted);
            Assert.Equal(3, Directory.GetFiles(outside).Length);
            Assert.Equal(0, HoldFolder.Usage([lib]).Files);   // 세지도 않음
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
        }
    }

    [Fact]
    public void Empty_AFileThatIsHeldOpen_IsReported_AndTheRestIsStillDeleted()
    {
        using var t = new TempDir();
        var a = Library(t, "a");
        var held = Directory.GetFiles(Path.Combine(a, "_nekoorg", "20261209-102030", "dup1"))[0];
        (int Deleted, IReadOnlyList<string> Failed) result;
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
            result = HoldFolder.Empty([a], CancellationToken.None);

        Assert.Single(result.Failed);
        Assert.Equal(6, result.Deleted);
        Assert.True(File.Exists(held));
        Assert.False(Directory.Exists(Path.Combine(a, "_nekoorg", "20261210-090000")));   // 다른 실행의 폴더는 지워짐
    }
}
