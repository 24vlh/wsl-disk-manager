using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WslDisks;

/// <summary>The calls into Windows. Disks are opened for information only and never attached here.</summary>
internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] internal struct StorageType { public uint Device; public Guid Vendor; }
    [StructLayout(LayoutKind.Sequential)] private struct OpenOptions { public uint Version, InformationOnly, ReadOnly; public Guid Resiliency; }
    [StructLayout(LayoutKind.Explicit, Size = 64)] private struct Info
    {
        [FieldOffset(0)] public uint Version;
        [FieldOffset(8)] public long Size;
        [FieldOffset(8)] public uint Number;
        [FieldOffset(8)] public Guid Id;
    }
    [StructLayout(LayoutKind.Sequential)] private struct CreateOptions
    {
        public uint Version;
        public Guid Id;
        public long Capacity;
        public uint Block, Logical, Physical;
        public nint Parent, Source;
        public uint Flags;
        public StorageType ParentType, SourceType;
        public Guid Resiliency;
    }
    [StructLayout(LayoutKind.Sequential)] private struct FileIdentity { public ulong Volume, Low, High; }
    [StructLayout(LayoutKind.Sequential)] internal struct FileStandard { public long Allocation, End; public uint Links; public byte DeletePending, Directory; }

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode)]
    private static extern int OpenVirtualDisk(ref StorageType type, string path, uint access, uint flags, ref OpenOptions options, out SafeFileHandle handle);
    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode)]
    private static extern int CreateVirtualDisk(ref StorageType type, string path, uint access, nint security, uint flags, uint providerFlags, ref CreateOptions options, nint overlapped, out SafeFileHandle handle);
    [DllImport("virtdisk.dll")] private static extern int GetVirtualDiskInformation(SafeFileHandle disk, ref uint size, ref Info info, nint used);
    [DllImport("virtdisk.dll")] private static extern int SetVirtualDiskInformation(SafeFileHandle disk, ref Info info);
    [StructLayout(LayoutKind.Sequential)] private struct ResizeOptions { public uint Version; public long Size; }
    [StructLayout(LayoutKind.Sequential)] private struct DiskProgress { public int Status; public ulong Current, Total; }
    [DllImport("virtdisk.dll")] private static extern int ResizeVirtualDisk(SafeFileHandle disk, uint flags, ref ResizeOptions options, nint overlapped);
    [DllImport("virtdisk.dll")] private static extern int CompactVirtualDisk(SafeFileHandle disk, uint flags, nint options, nint overlapped);
    [DllImport("virtdisk.dll")] private static extern int GetVirtualDiskOperationProgress(SafeFileHandle disk, nint overlapped, out DiskProgress progress);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CancelIoEx(SafeFileHandle file, nint overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileIdentity id, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileStandard info, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] data, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetVolumeNameForVolumeMountPointW(string root, [Out] char[] name, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, nint input, int size, [Out] byte[] data, int length, out int bytes, nint overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateHardLinkW(string name, string file, nint security);

    /// <summary>Gives a file one more name on the same drive.</summary>
    internal static void Link(string name, string file) => Check(CreateHardLinkW(Exact(name), Exact(file), 0));

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenSCManagerW(string? computer, string? database, uint rights);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenServiceW(nint all, string name, uint rights);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint handle);

    /// <summary>Only "there is no such service" counts as a no.</summary>
    internal static bool HasService(string name)
    {
        nint all = OpenSCManagerW(null, null, 1);
        if (all == 0) return true;
        nint one = OpenServiceW(all, name, 1);
        bool isThere = one != 0 || Marshal.GetLastWin32Error() != 1060;
        if (one != 0) CloseServiceHandle(one);
        CloseServiceHandle(all);
        return isThere;
    }

    internal const int MissingFile = 2, MissingFolder = 3, Denied = 5, OtherDrive = 17, Sharing = 32, Locked = 33, DiskFull = 112, FileExists = 80, AlreadyExists = 183, HandleFull = 39,
        NotReady = 21, NoSuchDevice = 433, NoMedia = 1112, NotConnected = 1167;
    private const uint OpenLink = 0x00200000, DeleteRight = 0x00010000, Attributes = 0x80, Write = 0x40000000;

    private static StorageType Vhdx => new() { Device = 3, Vendor = new("ec984aec-a0f9-47e9-901f-71415a66345b") };
    /// <summary>Takes the path as it is, without the changes that Windows makes to dots and spaces.</summary>
    internal static string Exact(string path) => @"\\?\" + path;
    private static void Check(int code) { if (code != 0) throw new Win32Exception(code); }
    private static void Check(bool done) { if (!done) throw new Win32Exception(Marshal.GetLastWin32Error()); }

    internal static SafeFileHandle OpenDisk(string path)
    {
        var type = Vhdx;
        var options = new OpenOptions { Version = 2, InformationOnly = 1, ReadOnly = 1 };
        int code = OpenVirtualDisk(ref type, Exact(path), 0, 1, ref options, out var handle);  // 1: no parents, so a chain is never followed.
        if (code == 0) return handle;
        handle.Dispose();
        throw new Win32Exception(code);
    }

    private static Info Ask(SafeFileHandle disk, uint version)
    {
        var info = new Info { Version = version };
        uint size = (uint)Marshal.SizeOf<Info>();
        Check(GetVirtualDiskInformation(disk, ref size, ref info, 0));
        return info;
    }

    internal static long Capacity(SafeFileHandle disk) => Ask(disk, 1).Size;
    /// <summary>2 is fixed, 3 grows, 4 needs a parent.</summary>
    internal static uint Kind(SafeFileHandle disk) => Ask(disk, 7).Number;
    internal static bool IsLoaded(SafeFileHandle disk) => Ask(disk, 13).Number != 0;
    /// <summary>The ID that Linux sees as the serial page of the disk.</summary>
    internal static Guid Image(SafeFileHandle disk) => Ask(disk, 14).Id;

    internal static void CreateDisk(string path, Guid image, long capacity)
    {
        var type = Vhdx;
        var options = new CreateOptions { Version = 2, Id = image, Capacity = capacity };
        int code = CreateVirtualDisk(ref type, Exact(path), 0, 0, 0, 0, ref options, 0, out var handle);
        using (handle) Check(code);
        SetImage(path, image);
    }

    /// <summary>Opens a disk to change it. Windows allows that only while nobody has it attached.</summary>
    private static SafeFileHandle OpenToChange(string path)
    {
        var type = Vhdx;
        var options = new OpenOptions { Version = 2 };
        int code = OpenVirtualDisk(ref type, Exact(path), 0, 1, ref options, out var handle);
        if (code == 0) return handle;
        handle.Dispose();
        throw new Win32Exception(code);
    }

    /// <summary>A new ID for a detached copy, after a last look at it.</summary>
    internal static void Renumber(string path, string? id, Guid before, Guid image)
    {
        using (var disk = OpenToChange(path))
        {
            Refusal.Unless(Identity(path).Id == id && Image(disk) == before, Codes.Changed, facts: ("path", path));
            Refusal.Unless(!IsLoaded(disk), Codes.InUse, facts: ("path", path));
        }
        SetImage(path, image);
    }

    private static void SetImage(string path, Guid image)
    {
        using var disk = OpenToChange(path);
        if (Image(disk) == image) return;
        var info = new Info { Version = 5, Id = image };
        Check(SetVirtualDiskInformation(disk, ref info));
    }

    /// <summary>Changes the file of a detached disk after a last look at it: a larger disk, or the same disk in a smaller file when capacity is null.</summary>
    internal static void Reshape(string path, string? id, Guid image, long before, long? capacity, Action<long, long> progress, CancellationToken cancel)
    {
        using var disk = OpenToChange(path);
        var (now, standard) = Identity(path);
        Refusal.Unless(now == id && IsAlone(path, standard) && Image(disk) == image && Capacity(disk) == before, Codes.Changed, facts: ("path", path));
        Refusal.Unless(!IsLoaded(disk), Codes.InUse, facts: ("path", path));
        if (capacity is { } size)
        {
            var options = new ResizeOptions { Version = 1, Size = size };
            Follow(disk, wait => ResizeVirtualDisk(disk, 0, ref options, wait), progress, cancel);
        }
        else Follow(disk, wait => CompactVirtualDisk(disk, 0, 0, wait), progress, cancel);
    }

    /// <summary>Windows works in the background and says how far it is. After a stop the disk is valid, because VHDX writes its changes to a log first.</summary>
    private static void Follow(SafeFileHandle disk, Func<nint, int> start, Action<long, long> progress, CancellationToken cancel)
    {
        const int Pending = 997;
        using var done = new ManualResetEvent(false);
        nint overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
        int code = 0;
        try
        {
            Marshal.StructureToPtr(new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);
            code = start(overlapped);
            for (bool stopping = false; code == Pending;)
            {
                done.WaitOne(250);
                Check(GetVirtualDiskOperationProgress(disk, overlapped, out var now));
                code = now.Status;
                if (code == Pending && cancel.IsCancellationRequested && !stopping) stopping = CancelIoEx(disk, overlapped);
                else if (code == Pending && now.Total > 0) progress((long)now.Current, (long)now.Total);
            }
        }
        finally { if (code != Pending) Marshal.FreeHGlobal(overlapped); }  // Otherwise Windows may still write to it.
        if (code != 0) cancel.ThrowIfCancellationRequested();
        Check(code);
    }

    internal static (string Id, FileStandard Standard) Identity(string path)
    {
        using var file = CreateFileW(Exact(path), 0, 7, 0, 3, OpenLink, 0);
        Check(!file.IsInvalid);
        return (Identity(file), Standard(file));
    }

    internal static string Identity(SafeFileHandle file)
    {
        Check(GetFileInformationByHandleEx(file, 18, out FileIdentity id, Marshal.SizeOf<FileIdentity>()));
        return $"{id.Volume:X16}:{id.High:X16}{id.Low:X16}";
    }

    /// <summary>A file with a second name could change under somebody who knows only that one. The names that this app gave it do not count.</summary>
    internal static bool IsAlone(string path, FileStandard standard) => standard.Links == 1 || standard.Links == 1 + Ways.Usual.Of(path).Length;

    private static FileStandard Standard(SafeFileHandle file)
    {
        Check(GetFileInformationByHandleEx(file, 1, out FileStandard info, Marshal.SizeOf<FileStandard>()));
        return info;
    }

    /// <summary>Opens the file alone, so nobody uses it, and makes sure that it is the one that was meant.</summary>
    private static SafeFileHandle Own(string path, string? id)
    {
        var file = CreateFileW(Exact(path), DeleteRight | Attributes | Write, 0, 0, 3, OpenLink, 0);
        try
        {
            Check(!file.IsInvalid);
            Refusal.Unless(id is not null && Identity(file) == id, Codes.Changed, facts: ("path", path));
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    internal static void Delete(string path, string? id)
    {
        using var file = Own(path, id);
        Check(SetFileInformationByHandle(file, 4, [1, 0, 0, 0], 4));
    }

    /// <summary>False when the new place is on another drive. Windows refuses when the name is taken.</summary>
    internal static bool Rename(string path, string? id, string to)
    {
        using var file = Own(path, id);
        var name = System.Text.Encoding.Unicode.GetBytes(Exact(to));
        var data = new byte[24 + name.Length];  // FILE_RENAME_INFO: no replacing, no root folder, length, name.
        BitConverter.TryWriteBytes(data.AsSpan(16), name.Length);
        name.CopyTo(data, 20);
        if (SetFileInformationByHandle(file, 3, data, data.Length)) return true;
        int code = Marshal.GetLastWin32Error();
        return code == OtherDrive ? false : throw new Win32Exception(code);
    }

    private static SafeFileHandle? Volume(string root)
    {
        var name = new char[64];
        return GetVolumeNameForVolumeMountPointW(root, name, name.Length) ? CreateFileW(new string(name).TrimEnd('\0', '\\'), 0, 7, 0, 3, 0, 0) : null;
    }

    /// <summary>The drive hangs on a cable or is a card, so a person can take it away. For Windows itself a USB disk is as fixed as one inside the PC.</summary>
    internal static bool IsExternal(string root)
    {
        const int Usb = 7, FireWire = 4, SdCard = 12, Mmc = 13;
        using var volume = Volume(root);
        nint question = Marshal.AllocHGlobal(12);  // STORAGE_PROPERTY_QUERY: zeros ask for the description of the device.
        try
        {
            Marshal.Copy(new byte[12], 0, question, 12);
            var data = new byte[1024];
            return volume is { IsInvalid: false } && DeviceIoControl(volume, 0x002D1400, question, 12, data, data.Length, out int bytes, 0) && bytes >= 32
                && (data[10] != 0 || BitConverter.ToInt32(data, 28) is Usb or FireWire or SdCard or Mmc);
        }
        finally { Marshal.FreeHGlobal(question); }
    }

    /// <summary>The numbers of the physical drives under a drive letter. Two letters can be on one drive.</summary>
    internal static int[]? Drives(string root)
    {
        using var volume = Volume(root);
        var data = new byte[8192];
        if (volume is null or { IsInvalid: true } || !DeviceIoControl(volume, 0x00560000, 0, 0, data, data.Length, out int bytes, 0) || bytes < 32) return null;
        int count = BitConverter.ToInt32(data);
        return count < 1 || count > (bytes - 8) / 24 ? null : [.. Enumerable.Range(0, count).Select(i => BitConverter.ToInt32(data, 8 + i * 24)).Distinct()];
    }
}
