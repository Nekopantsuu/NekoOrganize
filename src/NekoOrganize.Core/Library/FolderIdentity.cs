using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NekoOrganize.Core.Library;

/// <summary>두 경로가 사실은 같은 폴더인지 가림 (정션, 네트워크 드라이브와 UNC처럼 이름만 다른 경로)</summary>
/// <remarks>
/// 같은 폴더를 두 작품으로 보면 그림이 100% 같아 하나가 "중복"이 되고, 치우면 하나뿐인 사본이 옮겨짐.
/// 풀어 낸 경로가 같으면 같은 폴더. 이 PC의 볼륨끼리는 그것으로 끝이고(통째로 복제한 디스크는 번호까지 같아서 번호를 안 믿음),
/// 네트워크 경로는 서버를 부르는 이름마다 경로가 달라 볼륨 일련번호 + 파일 번호로 가림.
/// .NET에는 이 값을 주는 API가 없어 Win32를 직접 부름
/// </remarks>
public static class FolderIdentity
{
    /// <summary>폴더의 정체</summary>
    /// <param name="Volume">볼륨 일련번호</param>
    /// <param name="Index">그 볼륨 안의 파일 번호 (0이면 파일 시스템이 번호를 안 줌)</param>
    /// <param name="FinalPath">정션·드라이브 문자를 다 풀어 낸 경로 (못 얻으면 null)</param>
    public sealed record Id(uint Volume, ulong Index, string? FinalPath);

    /// <summary>폴더의 정체를 얻음</summary>
    /// <returns>정체. 폴더가 없거나 못 열면 null</returns>
    public static Id? Of(string folder)
    {
        try
        {
            using var handle = CreateFileW(Extended(Path.GetFullPath(folder)), ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info)) return null;
            return new Id(info.VolumeSerialNumber, (ulong)info.FileIndexHigh << 32 | info.FileIndexLow, FinalPath(handle));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or System.Security.SecurityException) { return null; }
    }

    /// <summary>두 정체가 같은 폴더인지</summary>
    /// <returns>같은 폴더가 확실할 때만 true (하나라도 모르면 false)</returns>
    public static bool Same(Id? a, Id? b)
    {
        if (a == null || b == null) return false;
        if (a.FinalPath != null && string.Equals(a.FinalPath, b.FinalPath, StringComparison.OrdinalIgnoreCase)) return true;
        // 둘 다 이 PC의 볼륨인데 풀어 낸 경로가 다르면 다른 폴더 (복제한 디스크는 번호가 같아도 다른 폴더)
        if (IsLocal(a.FinalPath) && IsLocal(b.FinalPath)) return false;
        // 네트워크 경로는 번호로 가림. 번호가 0이면 파일 시스템이 번호를 안 주는 것 → 모름
        return a.Index != 0 && a.Volume == b.Volume && a.Index == b.Index;
    }

    /// <summary>이 PC의 볼륨에 있는 경로인지 (볼륨 GUID 꼴로 풀림)</summary>
    private static bool IsLocal(string? finalPath) =>
        finalPath != null && finalPath.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase);

    /// <summary>연 폴더의 풀어 낸 경로 (이 PC의 볼륨은 \\?\Volume{GUID}\…, 네트워크는 \\?\UNC\서버\공유\…)</summary>
    /// <returns>경로. 못 얻으면 null</returns>
    private static string? FinalPath(SafeFileHandle handle)
    {
        // 볼륨 GUID 꼴을 먼저 (드라이브 문자·subst와 무관). 네트워크 경로는 GUID가 없어 DOS 꼴로 받음
        foreach (uint flags in (uint[])[VolumeNameGuid, VolumeNameDos])
        {
            var buffer = new char[512];
            uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, flags);
            if (length >= buffer.Length)
            {
                // 모자라면 필요한 크기를 돌려줌 → 그 크기로 다시
                buffer = new char[length + 1];
                length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, flags);
            }
            if (length > 0 && length < buffer.Length) return new string(buffer, 0, (int)length);
        }
        return null;
    }

    /// <summary>두 경로가 같은 폴더인지</summary>
    /// <returns>둘 다 정체를 얻었고 같을 때만 true (모르면 같다고 하지 않음)</returns>
    public static bool Same(string a, string b) => Same(Of(a), Of(b));

    /// <summary>긴 경로(260자 넘음)도 열리게 \\?\ 머리를 붙임</summary>
    private static string Extended(string full) =>
        full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full
        : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..]
        : @"\\?\" + full;

    private const uint ReadAttributes = 0x80;          // FILE_READ_ATTRIBUTES
    private const uint ShareAll = 0x1 | 0x2 | 0x4;     // 읽기·쓰기·지우기를 다 허락 (남이 쓰는 폴더도 열림)
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;   // 폴더를 열려면 필요
    private const uint VolumeNameGuid = 0x1;           // GetFinalPathNameByHandle: 볼륨 GUID 꼴
    private const uint VolumeNameDos = 0x0;            // 드라이브 문자·UNC 꼴

    /// <summary>GetFileInformationByHandle이 채우는 꼴 (Win32 BY_HANDLE_FILE_INFORMATION — 칸의 차례를 바꾸면 안 됨)</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] path, uint length, uint flags);
}
