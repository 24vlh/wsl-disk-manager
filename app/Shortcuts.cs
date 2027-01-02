using System.IO;
using System.Runtime.InteropServices;

namespace WslDisks.App;

/// <summary>A file of Windows that starts this program with an order behind it.</summary>
internal static class Shortcuts
{
    public static bool Make(string folder, string name, string program, string words)
    {
        string file = Path.Combine(folder, name + ".lnk");
        if (Path.Exists(file)) return false;
        var link = (ILink)new Link();
        try
        {
            link.SetPath(program);
            link.SetArguments(words);
            link.SetWorkingDirectory(Path.GetDirectoryName(program)!);
            link.SetIconLocation(program, 0);
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(file, true);
        }
        finally { Marshal.ReleaseComObject(link); }
        return true;
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class Link;

    // The order of the lines is the order in Windows, so none may be left out.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface ILink
    {
        void GetPath(nint text, int length, nint data, int flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription(nint text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory(nint text, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments(nint text, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string words);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(nint text, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, int reserved);
        void Resolve(nint window, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
