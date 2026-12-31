using System;
using System.IO;
using System.Runtime.InteropServices;

namespace DownloadManagerH.Windows;

// FOFX_RECYCLEONDELETE explicitly requests recycling rather than permanent
// deletion (Windows 8+). If the shell cannot recycle, stop; never fall back to
// File.Delete or another destructive operation.
internal static class RecycleDownload
{
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IntPtr sink,out uint cookie);void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)]string text);
        void SetProgressDialog(IntPtr dialog);void SetProperties(IntPtr properties);void SetOwnerWindow(IntPtr hwnd);
        void ApplyPropertiesToItem(IntPtr item);void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item,[MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr sink);
        void RenameItems(IntPtr items,[MarshalAs(UnmanagedType.LPWStr)]string name);
        void MoveItem(IntPtr item,IntPtr dest,[MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr sink);void MoveItems(IntPtr items,IntPtr dest);
        void CopyItem(IntPtr item,IntPtr dest,[MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr sink);void CopyItems(IntPtr items,IntPtr dest);
        void DeleteItem([MarshalAs(UnmanagedType.Interface)]object item,IntPtr sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr dest,uint attributes,[MarshalAs(UnmanagedType.LPWStr)]string name,[MarshalAs(UnmanagedType.LPWStr)]string template,IntPtr sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string path,IntPtr bind,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object item);
    internal static bool MoveToBin(H.Core.DownloadCenterEntry entry)
    {
        using(var check=H.Core.DownloadCenterFile.OpenVerified(entry)){if(check==null)return false;}
        object? shell=null,source=null;
        try{
            if(!OperatingSystem.IsWindowsVersionAtLeast(6,2))return false;
            shell=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"),true)!)!;
            var operation=(IFileOperation)shell;
            // Microsoft Win32 IFileOperation::SetOperationFlags:
            // FOF_ALLOWUNDO | FOF_SILENT | FOF_NOERRORUI | FOF_NOCONFIRMATION |
            // FOFX_RECYCLEONDELETE | FOFX_EARLYFAILURE. No permanent fallback.
            operation.SetOperationFlags(0x0040|0x0004|0x0400|0x0010|0x00080000|0x00100000);
            Guid iid=new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            SHCreateItemFromParsingName(entry.LocalPath!,IntPtr.Zero,ref iid,out source);
            operation.DeleteItem(source,IntPtr.Zero);
            using(var check=H.Core.DownloadCenterFile.OpenVerified(entry)){if(check==null)return false;}
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            return !aborted&&!File.Exists(entry.LocalPath);
        }catch(Exception e) when(e is COMException or InvalidCastException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){return false;}
        finally{if(source!=null&&Marshal.IsComObject(source))Marshal.FinalReleaseComObject(source);if(shell!=null&&Marshal.IsComObject(shell))Marshal.FinalReleaseComObject(shell);}
    }
}
