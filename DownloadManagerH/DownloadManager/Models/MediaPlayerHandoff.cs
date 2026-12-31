using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace DownloadManagerH.Models;

/// <summary>Explicit user-directed handoff to the H Suite Studio router.
/// This class never auto-opens a completed download, forwards URLs or launches a shell.</summary>
public static class MediaPlayerHandoff
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3",".wav",".flac",".aac",".ogg",".oga",".opus",".wma",".m4a",".m4b",".aiff",".aif",".alac",".ape",".wv",".amr",".ac3",".eac3",".dts",".mp2",
        ".mp4",".avi",".mkv",".mov",".wmv",".flv",".webm",".mpg",".mpeg",".m4v",".ts",".m2ts",".3gp",".ogv"
    };

    public static bool IsEligibleName(DownloadItem? item) =>
        item is {Status:DownloadStatus.Completed} &&
        !string.IsNullOrWhiteSpace(item.FileName) && item.FileName.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
        item.FileName is not ("." or "..") && Extensions.Contains(Path.GetExtension(item.FileName));

    public static bool TryCreateStartInfo(DownloadItem? item,string downloadsAppDirectory,
        out ProcessStartInfo? info,out string message)
    {
        info=null;message="";
        if(!IsEligibleName(item)) { message="فقط فایل صوتی یا ویدیویی تکمیل‌شده قابل ارسال است."; return false; }
        try
        {
            if(!Path.IsPathFullyQualified(item!.SavePath) || item.SavePath.StartsWith("\\\\",StringComparison.Ordinal) ||
                item.SavePath.StartsWith("//",StringComparison.Ordinal))
            { message="مسیر باید یک فایل محلی باشد، نه نشانی وب یا شبکه."; return false; }
            string folder=Path.GetFullPath(item.SavePath);
            string file=Path.Combine(folder,item.FileName);
            string player=Path.GetFullPath(Path.Combine(downloadsAppDirectory,"..","Center","H.Center.exe"));
            if(!IsLocalFile(file)) { message="فایل محلی در دسترس نیست یا مسیر آن شبکه‌ای/پیوندی است."; return false; }
            if(!IsLocalFile(player)) { message="استودیوی H Suite در کنار دانلود منجر نصب نشده است."; return false; }
            // An argument vector keeps path and command separate, including spaces and Persian names.
            info=new ProcessStartInfo(player){ UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(player)! };
            info.ArgumentList.Add("--open-media");
            info.ArgumentList.Add(file);
            return true;
        }
        catch(ArgumentException) { message="مسیر فایل معتبر نیست."; return false; }
        catch(IOException) { message="مسیر فایل در دسترس نیست."; return false; }
        catch(UnauthorizedAccessException) { message="دسترسی به فایل یا پخش‌کننده وجود ندارد."; return false; }
    }

    private static bool IsLocalFile(string path)
    {
        if(path.StartsWith("\\\\",StringComparison.Ordinal) || path.StartsWith("//",StringComparison.Ordinal) ||
            !Path.IsPathFullyQualified(path))return false;
        string? root=Path.GetPathRoot(path);
        if(string.IsNullOrEmpty(root)||new DriveInfo(root).DriveType==DriveType.Network)return false;
        // Don't resolve indirect paths that could hide remote files or an executable outside the suite.
        var directories=new Stack<DirectoryInfo>();
        for(DirectoryInfo? directory=new DirectoryInfo(Path.GetDirectoryName(path)!);directory!=null;directory=directory.Parent)
            directories.Push(directory);
        foreach(var directory in directories)
            if(!directory.Exists || (directory.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    }

    public static bool TryOpen(DownloadItem? item,out string message)
    {
        if(!TryCreateStartInfo(item,AppContext.BaseDirectory,out var info,out message))return false;
        try
        {
            using var started=Process.Start(info!);
            if(started==null){message="باز کردن پخش‌کننده انجام نشد.";return false;}
            return true;
        }
        catch(System.ComponentModel.Win32Exception){message="اجرای پخش‌کننده ممکن نبود.";return false;}
        catch(InvalidOperationException){message="اجرای پخش‌کننده ممکن نبود.";return false;}
    }
}
