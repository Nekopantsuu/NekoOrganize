using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>CoverPlanner — 모은 사실만으로 폴더마다 표지 줄의 상태를 정함 (파일 없음).
/// 잘못 정하면 남의 desktop.ini를 덮거나, NekoManga가 쓰는 작품을 건드리거나, 앱이 단 표지를 못 걷음.</summary>
public class CoverPlannerTests
{
    private const string Artist = @"C:\lib\A";
    private static readonly string Work = Path.Combine(Artist, "완료", "x");
    private static readonly string IcoA = new('A', 64), IcoB = new('B', 64), IcoC = new('C', 64);
    private static readonly IReadOnlyList<BookPage> Pages = [new("001.jpg", 100, 1), new("002.jpg", 200, 2), new("003.jpg", 300, 3)];

    /// <summary>표지 파일이 없는 보통 폴더</summary>
    private static readonly CoverDisk Bare = new(false, true, null, false, true, false, null, FileAttributes.Directory, []);

    /// <summary>입힐 수 있고 표지가 없는 완료 작품 (시험마다 한 가지만 바꿈)</summary>
    private static readonly CoverFolder Clean = new(Work, Pages, InDone: true, IsDoneRoot: false, IsLeaf: true, Hidden: false, HasOther: false, Tied: false, Bare);

    /// <summary>표지가 다 맞게 달린 디스크: 첫 쪽의 열쇠, 표식과 같은 ICO, 시스템 비트</summary>
    private static CoverDisk Ours(CoverMarker? marker = null) => new(true, true, marker ?? Marker(), true, true, false, IcoA, FileAttributes.Directory | FileAttributes.System, []);

    private static CoverMarker Marker() => new(CoverPlanner.KeyOf(Pages, 0), "001.jpg", IcoA, IcoB, SystemAdded: true);

    private static CoverItem Plan(CoverFolder folder, IReadOnlyList<CoverRemoval>? removed = null, bool readable = true) =>
        Assert.Single(CoverPlanner.Plan(new CoverFacts(Artist, [folder], removed ?? [], readable)));

    private static void AssertState(CoverItem item, CoverState state, CoverReason reason, bool apply, bool remove)
    {
        Assert.Equal((state, reason, apply, remove), (item.State, item.Reason, item.CanApply, item.CanRemove));
    }

    // ── 6.3 표의 줄마다 ──

    [Fact]
    public void Tied_IsLeftAlone_EvenWithOurMarker()
    {
        AssertState(Plan(Clean with { Tied = true }), CoverState.Tied, CoverReason.Tied, false, false);
        AssertState(Plan(Clean with { Tied = true, Disk = Ours() }), CoverState.Tied, CoverReason.Tied, false, false);
    }

    [Fact]
    public void UnreadableFiles_AreLeftAlone()
    {
        AssertState(Plan(Clean with { Disk = Bare with { IniExists = true, IniReadable = false } }), CoverState.Unreadable, CoverReason.None, false, false);
        AssertState(Plan(Clean with { Disk = Ours() with { IcoReadable = false, IcoHash = null } }), CoverState.Unreadable, CoverReason.None, false, false);
    }

    [Fact]
    public void DesktopIniNotOurs_IsForeign()
    {
        AssertState(Plan(Clean with { Disk = Bare with { IniExists = true } }), CoverState.ForeignIni, CoverReason.None, false, false);
        AssertState(Plan(Clean with { Disk = Bare with { IniExists = true, IcoExists = true } }), CoverState.ForeignIni, CoverReason.None, false, false);
    }

    [Fact]
    public void IconNotProvenOurs_IsForeign()
    {
        // desktop.ini 없이 아이콘만 · 해시가 다름 · 같은 이름의 폴더 (해시 없음)
        AssertState(Plan(Clean with { Disk = Bare with { IcoExists = true } }), CoverState.ForeignIco, CoverReason.None, false, false);
        AssertState(Plan(Clean with { Disk = Ours() with { IcoHash = IcoC } }), CoverState.ForeignIco, CoverReason.None, false, false);
        AssertState(Plan(Clean with { Disk = Ours() with { IcoHash = null } }), CoverState.ForeignIco, CoverReason.None, false, false);
    }

    [Fact]
    public void EverythingMatches_IsCurrent()
    {
        AssertState(Plan(Clean with { Disk = Ours() }), CoverState.Current, CoverReason.None, false, true);
    }

    [Fact]
    public void Stale_PageChanged_WhenThePageIsGoneOrItsKeyDiffers()
    {
        var gone = Marker() with { Page = "000.jpg" };
        AssertState(Plan(Clean with { Disk = Ours(gone) }), CoverState.Stale, CoverReason.PageChanged, true, true);
        AssertState(Plan(Clean with { Disk = Ours(), Pages = [Pages[0] with { WriteTicks = 9 }, Pages[1]] }), CoverState.Stale, CoverReason.PageChanged, true, true);
        // 표지 쪽 뒤가 바뀐 것은 상관없음
        AssertState(Plan(Clean with { Disk = Ours(), Pages = [Pages[0], Pages[1] with { WriteTicks = 9 }] }), CoverState.Current, CoverReason.None, false, true);
        // 표식의 쪽까지 봄 — 둘째 쪽으로 만든 표지는 첫 쪽이 바뀌면 낡음
        var second = Marker() with { Page = "002.jpg", Key = CoverPlanner.KeyOf(Pages, 1) };
        AssertState(Plan(Clean with { Disk = Ours(second) }), CoverState.Current, CoverReason.None, false, true);
        AssertState(Plan(Clean with { Disk = Ours(second), Pages = [Pages[0] with { Length = 9 }, Pages[1]] }), CoverState.Stale, CoverReason.PageChanged, true, true);
    }

    [Fact]
    public void Stale_IconMissing_IconOld_SystemMissing()
    {
        AssertState(Plan(Clean with { Disk = Ours() with { IcoExists = false, IcoHash = null } }), CoverState.Stale, CoverReason.IconMissing, true, true);
        AssertState(Plan(Clean with { Disk = Ours() with { IcoHash = IcoB } }), CoverState.Stale, CoverReason.IconOld, true, true);
        AssertState(Plan(Clean with { Disk = Ours() with { Folder = FileAttributes.Directory } }), CoverState.Stale, CoverReason.SystemMissing, true, true);
        // 다시 그렸더니 같은 바이트 (Ico == Was)는 낡은 것이 아님
        AssertState(Plan(Clean with { Disk = Ours(Marker() with { Was = IcoA }) }), CoverState.Current, CoverReason.None, false, true);
    }

    [Fact]
    public void IconPath_OnlyForAnIconProvenOursAndRead()
    {
        // 맞는 것 · 바꾸다 멈춘 옛 것(Was)은 창이 보여도 됨
        Assert.Equal(Path.Combine(Work, ".cover.ico"), Plan(Clean with { Disk = Ours() }).IconPath);
        Assert.Equal(Path.Combine(Work, ".cover.ico"), Plan(Clean with { Disk = Ours() with { IcoHash = IcoB } }).IconPath);
        // 없음 · 남의 것 · 온라인 전용(열면 내려받음)
        Assert.Null(Plan(Clean).IconPath);
        Assert.Null(Plan(Clean with { Disk = Ours() with { IcoHash = IcoC } }).IconPath);
        Assert.Null(Plan(Clean with { Disk = Ours() with { IcoOffline = true, IcoHash = null } }).IconPath);
    }

    [Fact]
    public void OfflineIcon_IsDecidedByTheKeyAlone()
    {
        var offline = Ours() with { IcoOffline = true, IcoHash = null };

        AssertState(Plan(Clean with { Disk = offline }), CoverState.Current, CoverReason.IcoOffline, false, true);
        AssertState(Plan(Clean with { Disk = offline, Pages = [Pages[1]] }), CoverState.Stale, CoverReason.PageChanged, true, true);
        // 표식이 없으면 온라인 전용이어도 남의 것
        AssertState(Plan(Clean with { Disk = Bare with { IcoExists = true, IcoOffline = true } }), CoverState.ForeignIco, CoverReason.None, false, false);
    }

    [Fact]
    public void OfflineIcon_WithoutTheSystemBit_IsStale()
    {
        // 아이콘을 안 읽었어도 시스템 비트가 없으면 탐색기에 안 보임 → 다시 달 수 있어야 함
        var offline = Ours() with { IcoOffline = true, IcoHash = null, Folder = FileAttributes.Directory };

        AssertState(Plan(Clean with { Disk = offline }), CoverState.Stale, CoverReason.SystemMissing, true, true);
    }

    [Fact]
    public void OurMarkerWhereNoCoverCanGo_IsLeftover_WithTheReason()
    {
        var ours = Clean with { Disk = Ours() };
        AssertState(Plan(ours with { InDone = false }), CoverState.Leftover, CoverReason.OutsideDone, false, true);
        AssertState(Plan(ours with { Pages = [] }), CoverState.Leftover, CoverReason.NoPages, false, true);
        AssertState(Plan(ours with { Hidden = true }), CoverState.Leftover, CoverReason.Hidden, false, true);
        AssertState(Plan(ours with { HasOther = true }), CoverState.Leftover, CoverReason.OtherContent, false, true);
        // 아이콘이 없어진 채여도 남은 표지로 걷을 수 있음
        AssertState(Plan(ours with { InDone = false, Disk = Ours() with { IcoExists = false, IcoHash = null } }), CoverState.Leftover, CoverReason.OutsideDone, false, true);
    }

    [Fact]
    public void NoCoverYet_IsNew_AndGuessesTheFirstReadablePage()
    {
        var item = Plan(Clean);
        AssertState(item, CoverState.New, CoverReason.None, true, false);
        Assert.Equal((0, false, Work, Artist), (item.GuessPage, item.NeedsReview, item.Folder, item.Artist));

        Assert.Equal(1, Plan(Clean with { Pages = [new("001.avif", 1, 1), Pages[1]] }).GuessPage);
    }

    // ── 6.1 조건마다 그것만 어김 ──

    [Fact]
    public void Blocked_EachConditionAlone()
    {
        Check(Clean with { IsDoneRoot = true }, CoverReason.DoneRoot);
        Check(Clean with { IsLeaf = false }, CoverReason.NotLeaf);
        Check(Clean with { Hidden = true }, CoverReason.Hidden);
        Check(Clean with { HasOther = true }, CoverReason.OtherContent);
        Check(Clean with { Pages = [new("001.avif", 1, 1)] }, CoverReason.NoReadablePage);
        // 처음 걸린 조건이 까닭
        Check(Clean with { IsDoneRoot = true, IsLeaf = false, HasOther = true }, CoverReason.DoneRoot);
        Assert.Equal(-1, Plan(Clean with { Pages = [new("001.avif", 1, 1)] }).GuessPage);

        static void Check(CoverFolder folder, CoverReason reason) => AssertState(Plan(folder), CoverState.Blocked, reason, false, false);
    }

    [Fact]
    public void Blocked_WhenExplorerCouldNotReadTheDesktopIni()
    {
        // 폴더 + \desktop.ini 가 259자면 되고 260자면 안 됨
        string At(int length) => Artist + @"\완료\" + new string('x', length - Artist.Length - 4);
        AssertState(Plan(Clean with { Path = At(247) }), CoverState.New, CoverReason.None, true, false);
        AssertState(Plan(Clean with { Path = At(248) }), CoverState.Blocked, CoverReason.LongPath, false, false);
    }

    // ── 열쇠 ──

    [Fact]
    public void KeyOf_SeesOnlyThePagesUpToTheCover()
    {
        var key = CoverPlanner.KeyOf(Pages, 1);
        Assert.Equal(key, CoverPlanner.KeyOf([Pages[0], Pages[1]], 1));
        Assert.Equal(key, CoverPlanner.KeyOf([Pages[0], Pages[1], Pages[2] with { Length = 9 }], 1));
        Assert.NotEqual(key, CoverPlanner.KeyOf(Pages, 0));
        Assert.NotEqual(key, CoverPlanner.KeyOf([Pages[0] with { Name = "000.jpg" }, Pages[1]], 1));
        Assert.NotEqual(key, CoverPlanner.KeyOf([Pages[0] with { Length = 9 }, Pages[1]], 1));
        Assert.NotEqual(key, CoverPlanner.KeyOf([Pages[0], Pages[1] with { WriteTicks = 9 }], 1));
    }

    [Fact]
    public void KeyOf_IsTheHashOfTheVersionedPageList()
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"cover{CoverIcon.RenderVersion}|001.jpg:100:1;002.jpg:200:2");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32], CoverPlanner.KeyOf(Pages, 1));
    }

    // ── 걷은 기록 ──

    [Fact]
    public void RemovedBefore_ByPathOrKey_NeedsReview()
    {
        CoverRemoval Removal(string folder, string key) => new(folder, @"C:\lib\A\.nekoorg\covers\t\1", ["desktop.ini"], true, key, "2026-12-22T00:00:00");
        var key = CoverPlanner.KeyOf(Pages, 0);

        Assert.True(Plan(Clean, [Removal(Work.ToUpperInvariant(), "다른 열쇠")]) is { State: CoverState.New, CanApply: true, NeedsReview: true });
        Assert.True(Plan(Clean, [Removal(@"C:\old\y", key)]).NeedsReview);
        Assert.False(Plan(Clean, [Removal(@"C:\old\y", "다른 열쇠")]).NeedsReview);
        // 이미 표지가 있는 줄은 걷은 적이 있어도 확인 필요가 아님
        Assert.False(Plan(Clean with { Disk = Ours() }, [Removal(Work, key)]).NeedsReview);
    }

    [Fact]
    public void RemovalRecordsUnreadable_EveryNewItemOfTheArtistNeedsReview()
    {
        var facts = new CoverFacts(Artist, [Clean, Clean with { Path = Work + "2" }, Clean with { Path = Work + "3", Disk = Ours() }], [], RemovedReadable: false);

        Assert.Equal([true, true, false], CoverPlanner.Plan(facts).Select(i => i.NeedsReview));
    }

    [Fact]
    public void Plan_OneItemPerFolder_InPathOrder()
    {
        var other = Path.Combine(Artist, "완료", "a");
        var facts = new CoverFacts(Artist, [Clean, Clean with { Path = Work.ToUpperInvariant() }, Clean with { Path = other }], [], true);

        Assert.Equal([other, Work], CoverPlanner.Plan(facts).Select(i => i.Folder));
    }

    // ── 바탕 ──

    [Fact]
    public void Basis_FollowsTheRootsAndClassNames()
    {
        var settings = new AppSettings { ArtistRoots = @"C:\lib" };
        var plan = new CoverPlan([], CoverPlan.BasisOf([@"c:\LIB\"], settings));

        Assert.True(plan.IsCurrentFor(settings));
        Assert.StartsWith("covers\n", plan.Basis);
        Assert.False(new CoverPlan([]).IsCurrentFor(settings));   // 바탕을 모르는 계획
        Assert.False(plan.IsCurrentFor(new AppSettings { ArtistRoots = @"C:\other" }));
        Assert.False(plan.IsCurrentFor(new AppSettings { ArtistRoots = @"C:\lib", ArtistRawNames = "raw" }));
    }
}
