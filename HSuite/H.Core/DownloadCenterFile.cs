using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace H.Core;

// Identity is checked on the opened handle, not just a path and guessed size.
// Reparse points, network/virtual disks, alternate data streams, hard links and
// nonordinary files are not eligible for remote transfer or recycle.
public static class DownloadCenterFile
{
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoNative
    {
        public uint Attributes;public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
        public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInfoNative info);
    static long FileTime(System.Runtime.InteropServices.ComTypes.FILETIME f)=>
        DateTime.FromFileTimeUtc(((long)(uint)f.dwHighDateTime<<32)|(uint)f.dwLowDateTime).Ticks;
    static string Identity(FileInfoNative i)=>$"{i.Volume:X8}:{i.IndexHigh:X8}{i.IndexLow:X8}";
    static bool Local(string path)
    {
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||path.Length>1024||
            !string.Equals(path,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))return false;
        string root=Path.GetPathRoot(path)!;
        if(root.Length!=3||new DriveInfo(root).DriveType!=DriveType.Fixed||path[root.Length..].Contains(':'))return false;
        if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.Device))!=0)return false;
        for(var dir=Path.GetDirectoryName(path);dir!=null&&!dir.Equals(root,StringComparison.OrdinalIgnoreCase);dir=Path.GetDirectoryName(dir))
            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    static FileStream? Open(string path)
    {
        if(!Local(path))return null;
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.RandomAccess);
    }
    public static DownloadCenterEntry? Describe(DownloadCenterEntry row,string path)
    {
        try{
            if(!ManagedDownloadPipe.ValidName(row.Name)||!Path.GetFileName(path).Equals(row.Name,StringComparison.Ordinal))return null;
            using var file=Open(path);
            if(file==null||file.Length!=row.Size||row.Size!=row.Received||
                !GetFileInformationByHandle(file.SafeFileHandle,out var i)||
                (i.Attributes & ((uint)FileAttributes.ReparsePoint|(uint)FileAttributes.Device|(uint)FileAttributes.Directory))!=0||i.Links!=1)return null;
            return row with{LocalPath=path,Identity=Identity(i),LastWriteTicks=FileTime(i.Written),CreationTicks=FileTime(i.Created),CanDelete=true};
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){return null;}
    }
    public static FileStream? OpenVerified(DownloadCenterEntry row)
    {
        if(row.State!="completed"||string.IsNullOrEmpty(row.LocalPath)||string.IsNullOrEmpty(row.Identity))return null;
        try{
            if(!Path.GetFileName(row.LocalPath).Equals(row.Name,StringComparison.Ordinal))return null;
            var file=Open(row.LocalPath);
            if(file==null)return null;
            try{
                if(file.Length==row.Size&&row.Received==row.Size&&GetFileInformationByHandle(file.SafeFileHandle,out var i)&&
                    i.Links==1&&Identity(i)==row.Identity&&FileTime(i.Written)==row.LastWriteTicks&&FileTime(i.Created)==row.CreationTicks&&
                    (i.Attributes & ((uint)FileAttributes.ReparsePoint|(uint)FileAttributes.Device|(uint)FileAttributes.Directory))==0)return file;
            }catch{file.Dispose();throw;}
            file.Dispose();
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){}
        return null;
    }
    public static bool Same(DownloadCenterEntry a,DownloadCenterEntry b)=>a.Key==b.Key&&a.State=="completed"&&b.State=="completed"&&
        a.Name==b.Name&&a.Size==b.Size&&a.Received==b.Received&&a.Identity!=null&&a.Identity==b.Identity&&
        a.LastWriteTicks==b.LastWriteTicks&&a.CreationTicks==b.CreationTicks&&
        string.Equals(a.LocalPath,b.LocalPath,StringComparison.OrdinalIgnoreCase);
    public static string? MediaType(string name)=>Path.GetExtension(name).ToLowerInvariant() switch{
        ".mp3"=>"audio/mpeg",".wav"=>"audio/wav",".flac"=>"audio/flac",".ogg" or ".oga"=>"audio/ogg",
        ".m4a" or ".m4b"=>"audio/mp4",".aac"=>"audio/aac",".mp4" or ".m4v"=>"video/mp4",
        ".webm"=>"video/webm",".3gp"=>"video/3gpp",".mov"=>"video/quicktime",_=>null};
}
