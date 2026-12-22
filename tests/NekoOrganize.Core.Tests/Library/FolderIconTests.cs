using System.Security.Cryptography;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>FolderIcon — 작품 폴더에 표지 파일(.cover.ico·desktop.ini)을 쓰고 걷는 차례와, 우리 것이라는 증명이 어디서 멈춰도 남는지.
/// 셸 알림은 늘 받은 동작으로 대신한다 (진짜 알림을 부르지 않는다).</summary>
public class FolderIconTests
{
    private const string Ico = ".cover.ico", Ini = "desktop.ini";
    private const string Key = "0123456789ABCDEF0123456789ABCDEF";

    /// <summary>아이콘 노릇을 하는 바이트 둘 (FolderIcon은 그림을 풀지 않으므로 아무 바이트나 됨)</summary>
    private static readonly byte[] IcoA = [1, 2, 3, 4], IcoB = [5, 6, 7, 8, 9];

    // ── 입히기 ──

    [Fact]
    public void Write_NewFolder_WritesBothFiles_WithAttributes_AddsSystem_NotifiesOnce()
    {
        using var work = new Work();
        var marker = MarkerFor(IcoA);

        Assert.True(work.Write(marker, IcoA));

        Assert.Equal(IcoA, File.ReadAllBytes(work.At(Ico)));
        Assert.Equal(DesktopIni.Build(marker), File.ReadAllBytes(work.At(Ini)));
        Assert.Equal(FileAttributes.Hidden | FileAttributes.Archive, File.GetAttributes(work.At(Ico)));   // 보관은 이름 바꾸기가 더함
        Assert.Equal(FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive, File.GetAttributes(work.At(Ini)));
        Assert.True(work.HasSystem);
        // 증명(desktop.ini)이 먼저, 시스템 비트가 마지막 — 어디서 멈춰도 반쯤 된 모습이 안 보임
        Assert.Equal([CoverStep.WriteIni, CoverStep.WriteIco, CoverStep.AddSystem, CoverStep.Notify], work.Steps);
        Assert.Equal([work.Folder], work.Notified);
        Assert.Equal([Ico, "001.jpg", Ini], work.Names());   // 임시 파일이 안 남음

        var disk = FolderIcon.Inspect(work.Folder);
        Assert.Equal(marker, disk.Marker);
        Assert.Equal(HashOf(IcoA), disk.IcoHash);
        Assert.True(disk is { IniExists: true, IniReadable: true, IcoExists: true, IcoReadable: true, IcoOffline: false });
    }

    [Fact]
    public void Write_FolderAlreadySystem_MarksKept_AndRemoveKeepsTheBit()
    {
        using var work = new Work();
        File.SetAttributes(work.Folder, File.GetAttributes(work.Folder) | FileAttributes.System);

        Assert.True(work.Write(MarkerFor(IcoA) with { SystemAdded = false }, IcoA));

        Assert.DoesNotContain(CoverStep.AddSystem, work.Steps);
        Assert.False(FolderIcon.Inspect(work.Folder).Marker!.SystemAdded);

        Assert.False(work.Remove());   // 원래 있던 비트라 안 뗌
        Assert.True(work.HasSystem);
        Assert.Equal(["001.jpg"], work.Names());
    }

    [Fact]
    public void Write_NeverSetsReadOnly()
    {
        // 폴더 속성은 시스템 비트 하나만 달라져야 함 (읽기 전용을 안 붙이고, 원래 있던 비트를 안 지움)
        using var work = new Work();
        File.SetAttributes(work.Folder, File.GetAttributes(work.Folder) | FileAttributes.NotContentIndexed);
        var before = File.GetAttributes(work.Folder);

        work.Write(MarkerFor(IcoA), IcoA);

        Assert.Equal(before | FileAttributes.System, File.GetAttributes(work.Folder));
        Assert.False(File.GetAttributes(work.Folder).HasFlag(FileAttributes.ReadOnly));
        Assert.False(File.GetAttributes(work.At(Ico)).HasFlag(FileAttributes.ReadOnly));
        Assert.False(File.GetAttributes(work.At(Ini)).HasFlag(FileAttributes.ReadOnly));

        work.Remove();
        Assert.Equal(before, File.GetAttributes(work.Folder));   // 걷으면 원래 속성 그대로
    }

    [Theory]
    [InlineData(CoverStep.WriteIni, false, false)]
    [InlineData(CoverStep.WriteIco, true, false)]
    [InlineData(CoverStep.AddSystem, true, true)]
    public void Write_StoppedBeforeEachStep_LeavesAProvableState(CoverStep stop, bool ini, bool ico)
    {
        using var work = new Work { StopAt = stop };
        var marker = MarkerFor(IcoA);

        Assert.Throws<IOException>(() => work.Write(marker, IcoA));

        var disk = FolderIcon.Inspect(work.Folder);
        Assert.Equal(ini ? marker : null, disk.Marker);   // 남은 것은 모두 우리 것으로 증명됨
        Assert.Equal(ini, disk.IniExists);
        Assert.Equal(ico, disk.IcoExists);
        Assert.Equal(ico ? HashOf(IcoA) : null, disk.IcoHash);
        Assert.False(work.HasSystem);   // 셸이 desktop.ini를 안 보는 채로 남음
        Assert.Empty(work.Notified);

        // 그 자리에서 다시 하면 끝까지 감
        work.StopAt = null;
        Assert.True(work.Write(marker, IcoA));
        Assert.True(work.HasSystem);
        Assert.Equal(HashOf(IcoA), FolderIcon.Inspect(work.Folder).IcoHash);
    }

    [Fact]
    public void Write_ReplacingStoppedBeforeTheIco_KeepsTheOldIcoProvable()
    {
        // 바꾸다 멈추면 새 표식(Was = 옛 해시) + 옛 ICO — 옛 ICO도 우리 것으로 남음
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        work.StopAt = CoverStep.WriteIco;

        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoB, was: IcoA), IcoB));

        var disk = FolderIcon.Inspect(work.Folder);
        Assert.Equal(HashOf(IcoB), disk.Marker!.Ico);
        Assert.Equal(disk.Marker.Was, disk.IcoHash);

        work.StopAt = null;
        Assert.True(work.Write(MarkerFor(IcoB, was: IcoA), IcoB));
        Assert.Equal(IcoB, File.ReadAllBytes(work.At(Ico)));
        Assert.Equal(FileAttributes.Hidden | FileAttributes.Archive, File.GetAttributes(work.At(Ico)));
    }

    [Fact]
    public void Write_FolderGone_ThrowsAndCreatesNothing()
    {
        // 찾은 뒤 작품이 옮겨짐 → 아이콘만 든 껍데기 폴더를 되살리지 않음
        using var work = new Work();
        var before = FolderIcon.Inspect(work.Folder);
        Directory.Delete(work.Folder, recursive: true);

        Assert.ThrowsAny<IOException>(() => work.Write(MarkerFor(IcoA), IcoA, before));

        Assert.False(Directory.Exists(work.Folder));
        Assert.Empty(work.Steps);
    }

    [Fact]
    public void Write_FolderGoneAfterTheCheck_StillCreatesNothing()
    {
        // 다시 확인한 바로 뒤에 옮겨져도 폴더를 만들지 않음
        using var work = new Work();
        work.OnStep = step => { if (step == CoverStep.WriteIni) Directory.Delete(work.Folder, recursive: true); };

        Assert.ThrowsAny<IOException>(() => work.Write(MarkerFor(IcoA), IcoA));

        Assert.False(Directory.Exists(work.Folder));
    }

    [Fact]
    public void Write_HiddenFolder_Throws()
    {
        // 숨긴 폴더에 시스템 비트를 더하면 숨김+시스템이 되어 어떤 훑기도 안 들어감 → 안 입힘
        using var work = new Work();
        File.SetAttributes(work.Folder, File.GetAttributes(work.Folder) | FileAttributes.Hidden);

        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoA), IcoA));

        Assert.Equal(["001.jpg"], work.Names());
        Assert.False(work.HasSystem);
    }

    [Fact]
    public void Write_FilesOrBitChangedSinceTheFind_Throws()
    {
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        var before = FolderIcon.Inspect(work.Folder);
        work.Steps.Clear();

        // 그사이 아이콘이 다른 바이트로 바뀜
        Rewrite(work.At(Ico), IcoB);
        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoB, was: IcoA), IcoB, before));
        Rewrite(work.At(Ico), IcoA);

        // 그사이 시스템 비트가 떨어짐 → 표식의 added/kept가 옛 사실로 지은 것이 됨
        File.SetAttributes(work.Folder, File.GetAttributes(work.Folder) & ~FileAttributes.System);
        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoB, was: IcoA), IcoB, before));

        Assert.Empty(work.Steps);
        Assert.Equal(before.Marker, FolderIcon.Inspect(work.Folder).Marker);
    }

    [Fact]
    public void WriteAndRemove_OursButNotWhatTheFindSaw_Throw()
    {
        // 그사이 다른 창이 표지를 새로 씀 → 우리 것이고 폴더 속성도 같지만 계획의 바탕이 아님
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        var before = FolderIcon.Inspect(work.Folder);
        work.Write(MarkerFor(IcoB, was: IcoA), IcoB);
        work.Steps.Clear();

        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoA), IcoA, before));
        Assert.Throws<IOException>(() => work.Remove(before));

        Assert.Empty(work.Steps);
        Assert.Equal(IcoB, File.ReadAllBytes(work.At(Ico)));
    }

    [Fact]
    public void Write_ForeignFiles_AreNeverReplaced()
    {
        // 부르는 쪽이 잘못 넘겨도 남의 파일은 안 덮음
        using var work = new Work();
        byte[] foreign = [0x5B, 0x2E, 0x5D];
        File.WriteAllBytes(work.At(Ini), foreign);
        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoA), IcoA));
        Assert.Equal(foreign, File.ReadAllBytes(work.At(Ini)));

        // 우리 desktop.ini 옆의 남의 ICO
        File.WriteAllBytes(work.At(Ini), DesktopIni.Build(MarkerFor(IcoA)));
        File.WriteAllBytes(work.At(Ico), foreign);
        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoB), IcoB));
        Assert.Equal(foreign, File.ReadAllBytes(work.At(Ico)));
        Assert.Empty(work.Steps);
    }

    [Fact]
    public void Write_SameIcoHash_SkipsTheIcoFile()
    {
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(work.At(Ico), old);
        work.Steps.Clear();
        var changed = MarkerFor(IcoA, was: IcoA) with { Page = "002.jpg" };

        Assert.True(work.Write(changed, IcoA));

        Assert.Equal([CoverStep.WriteIni, CoverStep.Notify], work.Steps);
        Assert.Equal(old, File.GetLastWriteTimeUtc(work.At(Ico)));
        Assert.Equal(changed, FolderIcon.Inspect(work.Folder).Marker);
    }

    [Fact]
    public void Write_OnlyTheSystemBitMissing_AddsTheBitAlone_AndThenNothing()
    {
        using var work = new Work();
        var marker = MarkerFor(IcoA);
        work.Write(marker, IcoA);
        File.SetAttributes(work.Folder, File.GetAttributes(work.Folder) & ~FileAttributes.System);
        work.Steps.Clear();
        work.Notified.Clear();

        Assert.True(work.Write(marker, null));
        Assert.Equal([CoverStep.AddSystem, CoverStep.Notify], work.Steps);
        Assert.True(work.HasSystem);

        // 다 같으면 아무것도 안 함 (알림도 없음)
        Assert.False(work.Write(marker, null));
        Assert.Equal(2, work.Steps.Count);
        Assert.Single(work.Notified);
    }

    // ── 걷기 ──

    [Fact]
    public void Remove_MovesIcoFirst_IniLast_ClearsOnlyOurBit()
    {
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        File.SetAttributes(work.Folder, File.GetAttributes(work.Folder) | FileAttributes.Hidden);   // 입힌 뒤 사용자가 숨김
        const string temp = ".nekoorg-0a1b2c3d.part";
        string[] notOurs = [".nekoorg-0A1B2C3E.part", ".nekoorg-0a1b2c3.part", ".nekoorg-0a1b2c3d.part.txt"];   // 이름 꼴이 조금씩 다른 것
        foreach (var name in notOurs.Append(temp)) File.WriteAllBytes(work.At(name), [7]);
        File.SetAttributes(work.At(temp), FileAttributes.Hidden | FileAttributes.System);
        work.Steps.Clear();
        work.Notified.Clear();

        Assert.True(work.Remove());

        // 증명(desktop.ini)은 끝까지 남김
        Assert.Equal([CoverStep.MoveIco, CoverStep.MoveTemps, CoverStep.ClearSystem, CoverStep.MoveIni, CoverStep.Notify], work.Steps);
        Assert.Equal([Ico, temp, Ini], work.Moved);
        Assert.Equal([Ico, temp, Ini], NamesIn(work.Aside));
        Assert.Equal(IcoA, File.ReadAllBytes(Path.Combine(work.Aside, Ico)));
        Assert.Equal([.. notOurs, "001.jpg"], work.Names());
        Assert.False(work.HasSystem);
        Assert.True(File.GetAttributes(work.Folder).HasFlag(FileAttributes.Hidden));   // 사용자가 붙인 비트는 그대로
        Assert.Equal([work.Folder], work.Notified);
    }

    [Theory]
    [InlineData(CoverStep.MoveIco, new string[0], true)]
    [InlineData(CoverStep.ClearSystem, new[] { Ico }, true)]
    [InlineData(CoverStep.MoveIni, new[] { Ico }, false)]
    public void Remove_StoppedHalfway_ReportsWhatMoved(CoverStep stop, string[] moved, bool system)
    {
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        work.StopAt = stop;

        Assert.Throws<IOException>(() => work.Remove());

        Assert.Equal(moved, work.Moved);
        Assert.Equal(system, work.HasSystem);
        Assert.NotNull(FolderIcon.Inspect(work.Folder).Marker);   // 남은 것이 우리 것으로 증명됨 → 다시 걷을 수 있음
        Assert.Equal(moved.Length > 0, Directory.Exists(work.Aside));

        work.StopAt = null;
        work.Moved.Clear();
        work.Aside += "-2";
        Assert.Equal(system, work.Remove());
        Assert.Equal(["001.jpg"], work.Names());
        Assert.False(work.HasSystem);
    }

    [Fact]
    public void Remove_NothingMoved_TakesAwayOnlyTheFoldersItMade()
    {
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        var covers = Path.GetDirectoryName(Path.GetDirectoryName(work.Aside))!;
        Directory.CreateDirectory(covers);   // 원래 있던 빈 폴더

        using (new FileStream(work.At(Ico), FileMode.Open, FileAccess.Read, FileShare.Read))   // 읽히지만 옮겨지지 않음
            Assert.ThrowsAny<IOException>(() => work.Remove());

        Assert.Empty(work.Moved);
        Assert.True(Directory.Exists(covers));
        Assert.Empty(Directory.EnumerateFileSystemEntries(covers));
        Assert.True(File.Exists(work.At(Ico)));
    }

    [Fact]
    public void Remove_ForeignIco_IsNotMoved()
    {
        // 표식은 우리 것인데 아이콘을 누가 다른 것으로 바꿈 → 그 아이콘은 두고 우리 것만 걷음
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        Rewrite(work.At(Ico), IcoB);
        work.Steps.Clear();

        Assert.True(work.Remove());

        Assert.DoesNotContain(CoverStep.MoveIco, work.Steps);
        Assert.Equal([Ini], work.Moved);
        Assert.Equal([Ico, "001.jpg"], work.Names());
        Assert.Equal(IcoB, File.ReadAllBytes(work.At(Ico)));
    }

    [Fact]
    public void Remove_InterruptedReplacement_MovesTheOldIco()
    {
        // 바꾸다 멈춘 옛 ICO는 Was로 우리 것
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        work.StopAt = CoverStep.WriteIco;
        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoB, was: IcoA), IcoB));
        work.StopAt = null;

        work.Remove();

        Assert.Equal([Ico, Ini], work.Moved);
        Assert.Equal(["001.jpg"], work.Names());
    }

    [Fact]
    public void Remove_ForeignIni_OrAChangeSinceTheFind_MovesNothing()
    {
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        var before = FolderIcon.Inspect(work.Folder);
        Rewrite(work.At(Ini), [.. DesktopIni.Build(MarkerFor(IcoA)), 0x20, 0x00]);   // 사람이 한 글자 더함
        work.Steps.Clear();

        Assert.Throws<IOException>(() => work.Remove(before));
        Assert.Throws<IOException>(() => work.Remove());   // 새로 봐도 남의 것

        Assert.Empty(work.Steps);
        Assert.Empty(work.Moved);
        Assert.False(Directory.Exists(work.Aside));
    }

    [Fact]
    public void Remove_UnreadableIco_MovesNothing()
    {
        // 우리 것인지 모르는 아이콘을 두고 증명만 옮기면 주인 모를 숨김 아이콘이 남음
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        work.Steps.Clear();

        using (new FileStream(work.At(Ico), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var disk = FolderIcon.Inspect(work.Folder);
            Assert.True(disk is { IcoExists: true, IcoReadable: false, IcoHash: null });
            Assert.Throws<IOException>(() => work.Remove(disk));
        }

        Assert.Empty(work.Steps);
        Assert.NotNull(FolderIcon.Inspect(work.Folder).Marker);
    }

    [Fact]
    public void Remove_AsideTooLong_MovesNothing()
    {
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        work.Steps.Clear();
        // 자리에 가장 긴 이름(desktop.ini)을 더하면 꼭 260자
        work.Aside = work.Aside.PadRight(HoldFolder.MaxExplorerPath - 1 - Ini.Length, 'a');

        Assert.Throws<IOException>(() => work.Remove());

        Assert.Empty(work.Steps);
        Assert.False(Directory.Exists(work.Aside));
    }

    [Fact]
    public void SameVolume_UnknownIsNotTheSame()
    {
        var c = new FolderIdentity.Id(1, 10, null);
        Assert.True(FolderIcon.SameVolume(c, new FolderIdentity.Id(1, 20, null)));
        Assert.False(FolderIcon.SameVolume(c, new FolderIdentity.Id(2, 10, null)));
        Assert.False(FolderIcon.SameVolume(c, null));
        Assert.False(FolderIcon.SameVolume(null, null));
    }

    // ── 보기 ──

    [Fact]
    public void Inspect_ForeignIni_HasNoMarker()
    {
        using var work = new Work();
        Assert.True(FolderIcon.Inspect(work.Folder) is { IniExists: false, Marker: null, IcoExists: false, IcoHash: null, Temps.Count: 0 });

        // 남의 desktop.ini 옆의 .cover.ico는 읽지 않음 (증명할 수 없음)
        File.WriteAllBytes(work.At(Ini), [0xFF, 0xFE, 0x5B, 0x00]);
        File.WriteAllBytes(work.At(Ico), IcoA);
        Assert.True(FolderIcon.Inspect(work.Folder) is { IniExists: true, IniReadable: true, Marker: null, IcoExists: true, IcoHash: null });

        // 8KB를 넘는 것은 읽지도 않고 남의 것 (잠겨 있어도 "못 읽음"이 아님)
        File.WriteAllBytes(work.At(Ini), new byte[DesktopIni.MaxBytes + 1]);
        using (new FileStream(work.At(Ini), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(FolderIcon.Inspect(work.Folder) is { IniExists: true, IniReadable: true, Marker: null });

        // 크기가 맞는데 잠긴 것은 못 읽음
        File.WriteAllBytes(work.At(Ini), DesktopIni.Build(MarkerFor(IcoA)));
        using (new FileStream(work.At(Ini), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(FolderIcon.Inspect(work.Folder) is { IniExists: true, IniReadable: false, Marker: null });
    }

    [Fact]
    public void Inspect_FoldersWithOurNames_AreForeign()
    {
        // 이름만 같은 폴더 → 있지만 우리 것 아님 (던지지 않음)
        using var work = new Work();
        Directory.CreateDirectory(work.At(Ini));
        Assert.True(FolderIcon.Inspect(work.Folder) is { IniExists: true, IniReadable: true, Marker: null });

        Directory.Delete(work.At(Ini));
        File.WriteAllBytes(work.At(Ini), DesktopIni.Build(MarkerFor(IcoA)));
        Directory.CreateDirectory(work.At(Ico));
        Assert.True(FolderIcon.Inspect(work.Folder) is { Marker: not null, IcoExists: true, IcoReadable: true, IcoOffline: false, IcoHash: null });
    }

    [Fact]
    public void Inspect_OfflineIco_IsNotRead()
    {
        // OneDrive 온라인 전용 → 읽으면 내려받게 되므로 해시를 안 냄
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        File.SetAttributes(work.At(Ico), FileAttributes.Hidden | FileAttributes.Offline);

        using (new FileStream(work.At(Ico), FileMode.Open, FileAccess.Read, FileShare.None))   // 읽으려 들면 못 읽음이 됨
            Assert.True(FolderIcon.Inspect(work.Folder) is { Marker: not null, IcoExists: true, IcoReadable: true, IcoOffline: true, IcoHash: null });
    }

    [Theory]
    [InlineData(0x1000, true)]      // Offline
    [InlineData(0x40000, true)]     // RecallOnOpen
    [InlineData(0x400000, true)]    // RecallOnDataAccess
    [InlineData(0x22, false)]       // 숨김 + 보관
    [InlineData(0x80000, false)]    // 이 PC에 고정한 파일 (Pinned) — 이미 내려받아 있음
    public void OnlineOnly_KnowsTheThreeCloudBits(int attributes, bool expected) =>
        Assert.Equal(expected, FolderIcon.OnlineOnly((FileAttributes)attributes));

    [Fact]
    public void OfflineIco_IsProvenRightBeforeItIsTouched()
    {
        // 찾기가 안 읽은 아이콘은 바꾸거나 걷기 바로 앞에서 증명함
        using var work = new Work();
        work.Write(MarkerFor(IcoA), IcoA);
        File.SetAttributes(work.At(Ico), FileAttributes.Hidden | FileAttributes.Offline);
        work.StopAt = CoverStep.WriteIco;

        // 부르는 쪽은 옛 해시를 몰라 Was에 표식의 값을 넣음 → 실제로 읽은 해시로 적힘
        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoB), IcoB));
        Assert.Equal(HashOf(IcoA), FolderIcon.Inspect(work.Folder).Marker!.Was);
        work.StopAt = null;

        // 온라인 전용인데 남의 바이트 → 바꾸지도 옮기지도 않음
        Rewrite(work.At(Ico), [9, 9]);
        File.SetAttributes(work.At(Ico), FileAttributes.Hidden | FileAttributes.Offline);
        Assert.Throws<IOException>(() => work.Write(MarkerFor(IcoB), IcoB));
        Assert.Equal([9, 9], File.ReadAllBytes(work.At(Ico)));

        // 온라인 전용인 우리 아이콘은 걷음
        Rewrite(work.At(Ico), IcoA);
        File.SetAttributes(work.At(Ico), FileAttributes.Hidden | FileAttributes.Offline);
        work.Remove();
        Assert.Equal([Ico, Ini], work.Moved);
    }

    // ── 도우미 ──

    private static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>그 아이콘 바이트의 표식 (시스템 비트는 앱이 붙인 것으로)</summary>
    private static CoverMarker MarkerFor(byte[] ico, byte[]? was = null) =>
        new(Key, "001.jpg", HashOf(ico), was is null ? "" : HashOf(was), SystemAdded: true);

    /// <summary>숨김·시스템 파일의 내용을 바꿈 (속성을 풀고 쓴 뒤 되돌림 — 그런 파일은 제자리 쓰기가 거부됨)</summary>
    private static void Rewrite(string path, byte[] bytes)
    {
        var attributes = File.GetAttributes(path);
        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllBytes(path, bytes);
        File.SetAttributes(path, attributes);
    }

    /// <summary>폴더 안의 이름들 (숨김 포함, 글자 차례)</summary>
    private static string[] NamesIn(string folder) =>
        [.. new DirectoryInfo(folder).EnumerateFileSystemInfos().Select(e => e.Name).Order(StringComparer.Ordinal)];

    /// <summary>작가 폴더 하나와 그 안의 작품 폴더 하나 — 단계·알림을 적어 두고, 끝날 때 건 속성을 되돌린 뒤 지움</summary>
    private sealed class Work : IDisposable
    {
        private readonly TempDir _temp = new();

        public Work()
        {
            Folder = _temp.At("작가", "완료", "作品 하나");
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(At("001.jpg"), [0]);
            Aside = _temp.At("작가", ".nekoorg", "covers", "20260101-000000", "1");
        }

        public string Folder { get; }
        public string Aside { get; set; }
        public List<CoverStep> Steps { get; } = [];
        public List<string> Notified { get; } = [];
        public List<string> Moved { get; } = [];
        /// <summary>이 단계 앞에서 실패를 지어 넣음</summary>
        public CoverStep? StopAt { get; set; }
        public Action<CoverStep>? OnStep { get; set; }
        public bool HasSystem => File.GetAttributes(Folder).HasFlag(FileAttributes.System);

        public string At(string name) => Path.Combine(Folder, name);
        public string[] Names() => NamesIn(Folder);

        public bool Write(CoverMarker marker, byte[]? ico, CoverDisk? before = null) =>
            FolderIcon.Write(Folder, before ?? FolderIcon.Inspect(Folder), marker, ico, Step, Notified.Add);

        public bool Remove(CoverDisk? before = null) =>
            FolderIcon.Remove(Folder, before ?? FolderIcon.Inspect(Folder), Aside, Moved, Step, Notified.Add);

        private void Step(CoverStep step)
        {
            if (step == StopAt) throw new IOException("지어 넣은 실패");
            Steps.Add(step);
            OnStep?.Invoke(step);
        }

        public void Dispose()
        {
            foreach (var entry in new DirectoryInfo(_temp.Root).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                entry.Attributes = FileAttributes.Normal;
            _temp.Dispose();
        }
    }
}
