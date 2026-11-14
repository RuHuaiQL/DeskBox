using System.Runtime.InteropServices;
using System.Text;

namespace DeskBox.Interop;

/// <summary>IShellLinkW / IPersistFile 的最小互操作声明。</summary>
internal static class ShellLinkInterop
{
    public static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");

    public const uint SlgpShortPath = 0x1;
    public const uint SlgpRawPath = 0x4;
    public const uint SlgpUncPriority = 0x8;

    public const uint StgmRead = 0;
    public const uint StgmReadWrite = 2;

    public static IShellLinkW Create()
    {
        var clsid = ClsidShellLink;
        var type = Type.GetTypeFromCLSID(clsid, throwOnError: true)!;
        return (IShellLinkW)Activator.CreateInstance(type)!;
    }

    public static string ReadString(Action<StringBuilder> read, int capacity = 1024)
    {
        var buffer = new StringBuilder(capacity);
        read(buffer);
        return buffer.ToString();
    }
}

[ComImport]
[Guid("000214F9-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLinkW
{
    [PreserveSig]
    int GetPath(
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile,
        int cch, IntPtr pfd, uint fFlags);

    [PreserveSig]
    int GetIDList(out IntPtr ppidl);

    [PreserveSig]
    int SetIDList(IntPtr pidl);

    [PreserveSig]
    int GetDescription(
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);

    [PreserveSig]
    int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

    [PreserveSig]
    int GetWorkingDirectory(
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);

    [PreserveSig]
    int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

    [PreserveSig]
    int GetArguments(
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);

    [PreserveSig]
    int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

    [PreserveSig]
    int GetHotkey(out short pwHotkey);

    [PreserveSig]
    int SetHotkey(short wHotkey);

    [PreserveSig]
    int GetShowCmd(out int piShowCmd);

    [PreserveSig]
    int SetShowCmd(int iShowCmd);

    [PreserveSig]
    int GetIconLocation(
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,
        int cch, out int piIcon);

    [PreserveSig]
    int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

    [PreserveSig]
    int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

    [PreserveSig]
    int Resolve(IntPtr hwnd, uint fFlags);

    [PreserveSig]
    int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

[ComImport]
[Guid("0000010B-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPersistFile
{
    [PreserveSig]
    int GetClassID(out Guid pClassID);

    [PreserveSig]
    int IsDirty();

    [PreserveSig]
    int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

    [PreserveSig]
    int Save(
        [MarshalAs(UnmanagedType.LPWStr)] string? pszFileName,
        [MarshalAs(UnmanagedType.Bool)] bool fRemember);

    [PreserveSig]
    int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName);

    [PreserveSig]
    int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string? ppszFileName);
}
