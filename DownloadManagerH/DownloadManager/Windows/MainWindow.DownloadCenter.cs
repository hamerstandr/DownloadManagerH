using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using H.Core;
using DownloadManagerH.Models;

namespace DownloadManagerH.Windows;

public partial class MainWindow
{
    // The ID belongs to the actual row, not its index or an externally supplied
    // path. IDs are discarded when the manager process restarts.
    private readonly Dictionary<DownloadItem,Guid> centerKeys=new();
    DownloadCenterEntry DescribeCenterRow(DownloadItem item)
    {
        if(!centerKeys.TryGetValue(item,out var key))centerKeys[item]=key=Guid.NewGuid();
        var name=item.FileName;
        if(!ManagedDownloadPipe.ValidName(name))name="download.bin";
        long size=Math.Max(0,item.TotalBytes),received=Math.Max(0,item.DownloadedBytes);
        var row=new DownloadCenterEntry(key,name,size,received,item.Status.ToString().ToLowerInvariant(),
            !manager.IsRunning(item)&&item.Status!=DownloadStatus.Downloading);
        if(item.Status==DownloadStatus.Completed)
        {
            try{
                if(name!=item.FileName||!Path.IsPathFullyQualified(item.SavePath))return row with{State="missing"};
                string path=Path.GetFullPath(Path.Combine(item.SavePath,item.FileName));
                var described=DownloadCenterFile.Describe(row,path);
                if(described==null)return row with{State="missing"};
                return described with{CanDelete=!manager.Downloads.Any(other=>other!=item&&SamePath(other,path))};
            }catch(Exception e) when(e is IOException or ArgumentException or UnauthorizedAccessException){return row with{State="missing"};}
        }
        return row;
    }
    static bool SamePath(DownloadItem other,string path){
        try{return Path.IsPathFullyQualified(other.SavePath)&&string.Equals(Path.GetFullPath(Path.Combine(other.SavePath,other.FileName)),path,StringComparison.OrdinalIgnoreCase);}
        catch(Exception e) when(e is ArgumentException or IOException or NotSupportedException){return false;}
    }
    static string SafeRemoteName(Uri uri)
    {
        string name=Uri.UnescapeDataString(uri.Segments.LastOrDefault()??"").Trim();
        if(!ManagedDownloadPipe.ValidName(name)||name.Any(ch=>char.GetUnicodeCategory(ch)==System.Globalization.UnicodeCategory.Format)||name.Split('.')[0].TrimEnd(' ','.').ToUpperInvariant() is
            ("CONIN$" or "CONOUT$" or "COM¹" or "COM²" or "COM³" or "LPT¹" or "LPT²" or "LPT³" or "CON" or "PRN" or "AUX" or "NUL" or "COM1" or "COM2" or "COM3" or "COM4" or "COM5" or "COM6" or "COM7" or "COM8" or "COM9" or "LPT1" or "LPT2" or "LPT3" or "LPT4" or "LPT5" or "LPT6" or "LPT7" or "LPT8" or "LPT9"))name="download.bin";
        return name.Length>160?"download.bin":name;
    }
    // Existing DownloadManagerH queue, persistence and actual transfer engine are
    // reused. The isolated Studio transport cannot start another executable.
    DownloadCenterReply HandleCenterDownload(DownloadCenterRequest q,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(!Bus.Enabled)return new(false);
        foreach(var stale in centerKeys.Keys.Where(item=>!manager.Downloads.Contains(item)).ToArray())centerKeys.Remove(stale);
        if(q.Action=="list")
            return new(true,manager.Downloads.AsEnumerable().Reverse().Take(DownloadCenterPipe.MaxRows).Select(DescribeCenterRow).ToArray());
        if(q.Action=="enqueue"&&RemoteDownloadPolicy.TryAddress(q.Url,out var uri))
        {
            var folder=Path.GetFullPath(Settings.DefaultDownloadPath);
            if(folder.StartsWith(@"\\",StringComparison.Ordinal)||!Path.IsPathFullyQualified(folder)||
                new DriveInfo(Path.GetPathRoot(folder)!).DriveType!=DriveType.Fixed)return new(false);
            Directory.CreateDirectory(folder);
            for(string? dir=folder;dir!=null;dir=Path.GetDirectoryName(dir))
                if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return new(false);
            string original=SafeRemoteName(uri!),name=original;
            string stem=Path.GetFileNameWithoutExtension(original),ext=Path.GetExtension(original);
            for(int n=1;File.Exists(Path.Combine(folder,name))||manager.Downloads.Any(d=>string.Equals(d.SavePath,folder,StringComparison.OrdinalIgnoreCase)&&string.Equals(d.FileName,name,StringComparison.OrdinalIgnoreCase));n++){
                if(n>999)return new(false);
                name=stem+" ("+n+")"+ext;
            }
            if(!ManagedDownloadPipe.ValidName(name))return new(false);
            var item=new DownloadItem{Url=uri!.AbsoluteUri,FileName=name,SavePath=folder,Group="دانلود گوشی",Status=DownloadStatus.Pending,
                Speed="-",RemotePublicDownload=true,ParallelParts=Math.Clamp(Settings.ParallelParts,1,8)};
            ct.ThrowIfCancellationRequested();
            AddDownloadWithGroupSync(item);
            manager.SaveDownloads();_ = manager.StartDownloadAsync(item);
            return new(true);
        }
        var selected=centerKeys.FirstOrDefault(p=>p.Value==q.Key).Key;
        if(selected==null||!manager.Downloads.Contains(selected)||manager.IsRunning(selected))return new(false);
        if(q.Action=="remove"&&q.Expected!=null){
            var current=DescribeCenterRow(selected);
            if(!current.CanRemove||current.Name!=q.Expected.Name||current.State!=q.Expected.State||current.LocalPath!=q.Expected.LocalPath||current.Identity!=q.Expected.Identity||current.Size!=q.Expected.Size||current.Received!=q.Expected.Received||current.LastWriteTicks!=q.Expected.LastWriteTicks||current.CreationTicks!=q.Expected.CreationTicks)return new(false);
            // No file is deleted and no running transfer is interrupted.
            ct.ThrowIfCancellationRequested();if(!Bus.Enabled)return new(false);manager.RemoveDownload(selected);downloadList.Remove(selected);
            manager.SaveDownloads();centerKeys.Remove(selected);OnPropertyChanged(nameof(DownloadCount));return new(true);
        }
        if(q.Action=="delete"&&q.Expected!=null){
            var row=DescribeCenterRow(selected);
            if(!row.CanDelete||!DownloadCenterFile.Same(row,q.Expected))return new(false);
            using(var pin=DownloadCenterFile.OpenVerified(row)){if(pin==null)return new(false);}
            ct.ThrowIfCancellationRequested();
            // Keep the history row; recycle-only, no permanent fallback.
            if(!Bus.Enabled||!RecycleDownload.MoveToBin(row))return new(false);
            manager.UpdateDownload(selected);
            return new(true);
        }
        return new(false);
    }
}
