using System;
using System.Runtime.InteropServices;

namespace Terminus.Native;

/// <summary>
/// The Windows "Open" dialog in share-aware mode. The standard one tries to open the chosen file and refuses it ("file in use")
/// when another program holds it exclusively, which is precisely the file one wants to pick here.
/// </summary>
internal static class FilePicker
{
    private const uint FOS_NOCHANGEDIR = 0x8, FOS_FORCEFILESYSTEM = 0x40, FOS_FILEMUSTEXIST = 0x1000, FOS_SHAREAWARE = 0x4000, FOS_DONTADDTORECENT = 0x2000000;
    private const uint SIGDN_FILESYSPATH = 0x80058000;

    /// <summary>The full path of the chosen file, or null when cancelled.</summary>
    public static string? Pick(IntPtr owner)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialogClass();
        try
        {
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | FOS_NOCHANGEDIR | FOS_FORCEFILESYSTEM | FOS_FILEMUSTEXIST | FOS_SHAREAWARE | FOS_DONTADDTORECENT);
            if (dialog.Show(owner) != 0) return null;
            dialog.GetResult(out var item);
            try { item.GetDisplayName(SIGDN_FILESYSPATH, out string path); return path; }
            finally { Marshal.ReleaseComObject(item); }
        }
        finally { Marshal.ReleaseComObject(dialog); }
    }

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogClass { }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    // Only the methods used have their real signature; the others keep their slot in the table.
    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count, IntPtr specs);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IntPtr item);
        void SetFolder(IntPtr item);
        void GetFolder(out IntPtr item);
        void GetCurrentSelection(out IntPtr item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }
}
