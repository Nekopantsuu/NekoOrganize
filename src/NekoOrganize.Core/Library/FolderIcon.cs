// 작품 폴더의 표지 파일(.cover.ico·desktop.ini)과 시스템 속성을 보고·쓰고·걷음 — 작품 폴더 안에 쓰는 유일한 곳
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>입히기·걷기의 단계 (하기 바로 앞에서 알림)</summary>
public enum CoverStep { WriteIni, WriteIco, AddSystem, Notify, MoveIco, MoveTemps, ClearSystem, MoveIni }

/// <summary>작품 폴더 하나의 표지 파일이 디스크에 어떻게 있는지</summary>
/// <param name="IniExists">desktop.ini가 있는지 (같은 이름의 폴더도 있는 것)</param>
/// <param name="IniReadable">desktop.ini를 읽었는지 (없거나, 읽지 않고도 남의 것인 줄 알면 true)</param>
/// <param name="Marker">우리 desktop.ini의 표식 (없거나 남의 것이면 null)</param>
/// <param name="IcoExists">.cover.ico가 있는지 (같은 이름의 폴더도 있는 것)</param>
/// <param name="IcoReadable">.cover.ico를 읽었는지 (없거나 안 읽었으면 true)</param>
/// <param name="IcoOffline">.cover.ico가 온라인 전용인지 (읽으면 내려받게 되어 안 읽음)</param>
/// <param name="IcoHash">.cover.ico 바이트의 SHA-256 (표식이 우리 것이고 읽었을 때만)</param>
/// <param name="Folder">폴더의 속성</param>
/// <param name="Temps">우리 임시 파일의 이름들 (쓰다가 멈춰 남은 것)</param>
public sealed record CoverDisk(bool IniExists, bool IniReadable, CoverMarker? Marker, bool IcoExists, bool IcoReadable,
    bool IcoOffline, string? IcoHash, FileAttributes Folder, IReadOnlyList<string> Temps);

/// <summary>작품 폴더에 표지 아이콘을 쓰고 걷음</summary>
/// <remarks>
/// 우리 것이라는 증명(desktop.ini의 표식)을 쓸 때는 가장 먼저, 걷을 때는 가장 나중에 다룸
/// → 어디서 멈춰도 남은 것이 우리 것으로 증명됨. 그래서 실패해도 되돌리지 않고 그 자리에서 멈춤.
/// 폴더에는 시스템 비트만 더하고 뗌 (읽기 전용은 폴더 지우기를 막아 안 붙임).
/// </remarks>
public static class FolderIcon
{
    private const FileAttributes IcoAttributes = FileAttributes.Hidden | FileAttributes.Archive;
    private const FileAttributes IniAttributes = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive;

    /// <summary>읽으면 내려받게 되는 파일의 속성: Offline · RecallOnOpen · RecallOnDataAccess (뒤의 둘은 .NET에 이름이 없음)</summary>
    private const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    /// <summary>ImgIo.WriteHiddenAtomic이 짓는 임시 파일의 이름</summary>
    private static readonly Regex TempName = new(@"^\.nekoorg-[0-9a-f]{8}\.part$", RegexOptions.CultureInvariant);

    /// <summary>작품 폴더의 표지 파일을 봄 (아무것도 안 씀)</summary>
    /// <param name="folder">작품 폴더</param>
    /// <returns>디스크의 상태. 파일 하나를 못 읽은 것은 IniReadable·IcoReadable로, 폴더가 없거나 못 열면 던짐</returns>
    public static CoverDisk Inspect(string folder)
    {
        var attributes = File.GetAttributes(folder);   // 폴더가 없으면 여기서 던짐
        if (!attributes.HasFlag(FileAttributes.Directory)) throw new DirectoryNotFoundException(folder);

        string iniPath = Path.Combine(folder, DesktopIni.FileName), icoPath = Path.Combine(folder, CoverIcon.FileName);
        var ini = AttributesOf(iniPath);
        bool iniReadable = true;
        CoverMarker? marker = null;
        if (ini is { } i && !i.HasFlag(FileAttributes.Directory))
        {
            // 우리 것일 수 없는 크기면 읽지 않음
            try { if (new FileInfo(iniPath).Length <= DesktopIni.MaxBytes) marker = DesktopIni.Read(ImgIo.ReadFileBytes(iniPath)); }
            catch (Exception ex) when (IsReadFailure(ex)) { iniReadable = false; }
        }

        var ico = AttributesOf(icoPath);
        bool icoIsFile = ico is { } a && !a.HasFlag(FileAttributes.Directory);
        bool offline = icoIsFile && OnlineOnly(ico!.Value), icoReadable = true;
        string? hash = null;
        if (marker != null && icoIsFile && !offline)   // 표식이 없으면 어차피 증명 못 함, 온라인 전용이면 내려받지 않음
        {
            try { hash = HashOf(ImgIo.ReadFileBytes(icoPath)); }
            catch (Exception ex) when (IsReadFailure(ex)) { icoReadable = false; }
        }

        var all = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var temps = Directory.EnumerateFiles(folder, ".nekoorg-*", all).Select(f => Path.GetFileName(f)!)
            .Where(n => TempName.IsMatch(n)).Order(StringComparer.Ordinal).ToArray();
        return new CoverDisk(ini != null, iniReadable, marker, ico != null, icoReadable, offline, hash, attributes, temps);
    }

    /// <summary>작품 폴더에 표지 아이콘을 씀: desktop.ini → .cover.ico → 시스템 비트 → 셸 알림 (이미 같은 것은 건너뜀)</summary>
    /// <param name="folder">작품 폴더 (없으면 던짐 — 만들지 않음)</param>
    /// <param name="before">찾았을 때 Inspect한 것. 그사이 달라졌으면 안 씀</param>
    /// <param name="marker">적을 표식 (Ico = ico의 해시, SystemAdded = before의 폴더 속성으로 정한 것)</param>
    /// <param name="ico">.cover.ico의 바이트. null이면 아이콘은 그대로 둠</param>
    /// <param name="step">단계마다 하기 바로 앞에서 부름</param>
    /// <param name="notify">바뀐 폴더를 셸에 알리는 동작 (Notify)</param>
    /// <returns>무엇이든 바꿨으면 true. 막히면 IOException·UnauthorizedAccessException을 던지고 그 자리에서 멈춤</returns>
    public static bool Write(string folder, CoverDisk before, CoverMarker marker, byte[]? ico, Action<CoverStep>? step, Action<string> notify)
    {
        var now = Recheck(folder, before);
        // 숨긴 폴더에 시스템 비트를 더하면 어떤 훑기도 안 들어감. 시스템 비트가 그사이 달라졌으면 표식의 SystemAdded가 거짓이 됨
        if (now.Folder.HasFlag(FileAttributes.Hidden) || HasSystem(now.Folder) != HasSystem(before.Folder)) throw Changed();
        if (now.IcoOffline && now.Marker != null && ico != null)
        {
            // 찾을 때 안 읽은 온라인 전용 아이콘 → 바꾸기 바로 앞에서만 읽어 증명하고, 옛 해시도 실제 것으로 적음
            now = now with { IcoHash = HashOf(ImgIo.ReadFileBytes(Path.Combine(folder, CoverIcon.FileName))) };
            marker = marker with { Was = now.IcoHash };
        }
        bool leavesIco = ico == null && now.IcoOffline;   // 안 읽었고 안 건드릴 아이콘
        if ((now.IniExists && now.Marker == null) || (now.IcoExists && !leavesIco && !OwnsIco(now)))
            throw new IOException(Loc.T("앱이 만든 표지 파일이 아니라서 손대지 않는다냥"));

        bool changed = false;
        if (now.Marker != marker)
        {
            step?.Invoke(CoverStep.WriteIni);
            ImgIo.WriteHiddenAtomic(Path.Combine(folder, DesktopIni.FileName), DesktopIni.Build(marker), IniAttributes, replace: now.IniExists);
            changed = true;
        }
        if (ico != null && now.IcoHash != HashOf(ico))
        {
            step?.Invoke(CoverStep.WriteIco);
            ImgIo.WriteHiddenAtomic(Path.Combine(folder, CoverIcon.FileName), ico, IcoAttributes, replace: now.IcoExists);
            changed = true;
        }
        if (!HasSystem(now.Folder))
        {
            step?.Invoke(CoverStep.AddSystem);
            ChangeAttributes(folder, a => a | FileAttributes.System);
            changed = true;
        }
        if (!changed) return false;
        step?.Invoke(CoverStep.Notify);
        notify(folder);
        return true;
    }

    /// <summary>작품 폴더의 우리 표지 파일을 걷은 자리로 옮김: .cover.ico → 임시 파일 → 시스템 비트 → desktop.ini → 셸 알림</summary>
    /// <param name="folder">작품 폴더</param>
    /// <param name="before">찾았을 때 Inspect한 것 (우리 표식이 있어야 함). 그사이 달라졌으면 안 걷음</param>
    /// <param name="aside">걷은 자리 (첫 파일을 옮기기 바로 앞에 만듦. 하나도 못 옮기면 이번에 만든 폴더만 치움)</param>
    /// <param name="moved">옮긴 파일 이름을 그때그때 더함 (던져도 남음)</param>
    /// <param name="step">단계마다 하기 바로 앞에서 부름</param>
    /// <param name="notify">바뀐 폴더를 셸에 알리는 동작 (Notify)</param>
    /// <returns>시스템 비트를 뗐으면 true (앱이 붙인 것일 때만 뗌). 막히면 던지고 그 자리에서 멈춤</returns>
    public static bool Remove(string folder, CoverDisk before, string aside, ICollection<string> moved, Action<CoverStep>? step, Action<string> notify)
    {
        var now = Recheck(folder, before);
        if (now.Marker == null) throw new IOException(Loc.T("앱이 만든 표지 파일이 아니라서 손대지 않는다냥"));
        if (!now.IcoReadable) throw new IOException(Loc.T("표지 파일을 읽지 못했다냥 — 다시 찾아 줘냥"));   // 우리 것인지 모르는 아이콘만 남기고 증명을 옮기지 않음
        if (now.IcoOffline) now = now with { IcoHash = HashOf(ImgIo.ReadFileBytes(Path.Combine(folder, CoverIcon.FileName))) };   // 찾을 때 안 읽은 것은 지금 증명함
        bool ownsIco = now.IcoExists && OwnsIco(now);

        string[] names = [.. ownsIco ? [CoverIcon.FileName] : Array.Empty<string>(), .. now.Temps, DesktopIni.FileName];
        if (names.Any(n => Path.Combine(aside, n).Length >= HoldFolder.MaxExplorerPath))
            throw new IOException(Loc.F($"걷은 표지를 둘 자리의 경로가 {HoldFolder.MaxExplorerPath}자를 넘어 걷지 않는다냥 — 작가 폴더 이름을 줄여 줘냥"));
        // 만들 폴더들 (깊은 것부터). 그 위의 이미 있는 폴더로 볼륨을 견줌
        var made = new List<string>();
        string? parent = aside;
        for (; parent != null && !Directory.Exists(parent); parent = Path.GetDirectoryName(parent)) made.Add(parent);
        if (parent == null || !SameVolume(FolderIdentity.Of(folder), FolderIdentity.Of(parent)))
            throw new IOException(Loc.T("걷은 표지를 둘 자리가 작품과 다른 드라이브라서 걷지 않는다냥"));

        bool any = false;
        void Move(string name)
        {
            Directory.CreateDirectory(aside);
            HoldFolder.Retrying(() => File.Move(Path.Combine(folder, name), Path.Combine(aside, name), overwrite: false));
            any = true;
            moved.Add(name);
        }

        bool cleared = false;
        try
        {
            if (ownsIco)
            {
                step?.Invoke(CoverStep.MoveIco);
                Move(CoverIcon.FileName);
            }
            if (now.Temps.Count > 0)
            {
                step?.Invoke(CoverStep.MoveTemps);
                foreach (var name in now.Temps) Move(name);
            }
            if (now.Marker.SystemAdded && HasSystem(now.Folder))
            {
                step?.Invoke(CoverStep.ClearSystem);
                ChangeAttributes(folder, a => a & ~FileAttributes.System);
                cleared = true;
            }
            step?.Invoke(CoverStep.MoveIni);
            Move(DesktopIni.FileName);
        }
        finally
        {
            // 하나도 못 옮겼으면 이번에 만든 빈 폴더만 치움
            if (!any)
                foreach (var dir in made)
                    try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        }
        step?.Invoke(CoverStep.Notify);
        notify(folder);
        return cleared;
    }

    /// <summary>폴더의 아이콘이 바뀌었다고 셸에 알림 (기다리지 않음)</summary>
    /// <param name="folder">폴더 경로 (\\?\ 머리가 붙은 경로는 셸이 못 받음)</param>
    public static void Notify(string folder) => SHChangeNotify(UpdateItem, PathW, folder, IntPtr.Zero);

    /// <summary>표식의 Ico·Was에 적는 해시</summary>
    /// <returns>SHA-256 (64자 16진 대문자)</returns>
    internal static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>읽으면 내려받게 되는 온라인 전용 파일인지</summary>
    internal static bool OnlineOnly(FileAttributes attributes) => (attributes & CloudOnly) != 0;

    /// <summary>두 폴더가 같은 볼륨에 있는지 (하나라도 모르면 false)</summary>
    internal static bool SameVolume(FolderIdentity.Id? a, FolderIdentity.Id? b) => a != null && b != null && a.Volume == b.Volume;

    /// <summary>쓰거나 걷기 바로 앞에서 폴더를 다시 봄</summary>
    /// <returns>지금 상태. 폴더가 없거나 두 파일이 before와 다르면 IOException</returns>
    private static CoverDisk Recheck(string folder, CoverDisk before)
    {
        CoverDisk now;
        try { now = Inspect(folder); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { throw Changed(); }
        // 폴더 속성·임시 파일은 견주지 않음 (두 파일만)
        return now with { Folder = before.Folder, Temps = before.Temps } == before ? now : throw Changed();
    }

    private static IOException Changed() => new(Loc.T("찾은 뒤에 작품이 바뀌었다냥 — 다시 찾아 줘냥"));

    /// <summary>.cover.ico가 우리 것인지 (해시가 표식의 Ico, 또는 바꾸다 멈췄을 때의 옛 것 Was)</summary>
    internal static bool OwnsIco(CoverDisk disk) =>
        disk is { Marker: { } marker, IcoHash: { } hash } && (hash == marker.Ico || hash == marker.Was);

    private static bool HasSystem(FileAttributes attributes) => attributes.HasFlag(FileAttributes.System);

    /// <summary>폴더의 지금 속성에서 비트만 바꿈 (OneDrive 고정 같은 다른 비트를 지킴)</summary>
    private static void ChangeAttributes(string folder, Func<FileAttributes, FileAttributes> change)
    {
        try { File.SetAttributes(folder, change(File.GetAttributes(folder))); }
        catch (ArgumentException ex) { throw new IOException(Loc.F($"폴더 속성을 바꾸지 못했다냥 — {ex.Message}"), ex); }   // 파일 시스템이 안 받는 속성 → 그 작품의 실패로
    }

    /// <summary>파일이나 폴더의 속성</summary>
    /// <returns>속성. 없으면 null (권한이 없으면 던짐)</returns>
    private static FileAttributes? AttributesOf(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static bool IsReadFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;

    private const int UpdateItem = 0x2000;   // SHCNE_UPDATEITEM
    private const uint PathW = 0x0005;       // SHCNF_PATHW (FLUSH 없음 → 안 기다림)

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);
}
