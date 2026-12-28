using System;
using System.Runtime.InteropServices;

namespace FujiDesktop.Setup;

/// <summary>Windows' own window for choosing a folder. The .NET that comes with Windows only has the old one.</summary>
internal static class FolderPicker
{
    private const uint PickFolders = 0x20, FilesOnly = 0x40, KeepDirectory = 0x8, FileSystemPath = 0x80058000;

    /// <param name="start">The folder to begin in, if it exists.</param>
    /// <returns>The chosen folder, or null if the user changed their mind.</returns>
    public static string? Ask(IntPtr owner, string title, string? start)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialog();
        dialog.GetOptions(out var options);
        dialog.SetOptions(options | PickFolders | FilesOnly | KeepDirectory);
        dialog.SetTitle(title);
        var kind = typeof(IShellItem).GUID;
        if (start is not null && SHCreateItemFromParsingName(start, IntPtr.Zero, ref kind, out var folder) == 0) dialog.SetFolder(folder);
        // Anything but success is the user's Cancel.
        if (dialog.Show(owner) != 0) return null;
        dialog.GetResult(out var chosen);
        chosen.GetDisplayName(FileSystemPath, out var path);
        return path;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid kind, out IShellItem item);

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog;

    /// <summary>Only the parts up to the last one used here. Their order matters.</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count, IntPtr types);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    private interface IShellItem
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid kind, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }
}
