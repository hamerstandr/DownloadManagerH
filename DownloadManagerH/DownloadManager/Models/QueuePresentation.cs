using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Shell;

namespace DownloadManagerH.Models;

// View-only state: never starts, pauses, removes or changes any transfer.
public static class QueuePresentation
{
    public readonly record struct TaskbarState(TaskbarItemProgressState State, double Progress, bool CanPause, bool CanResume);

    public sealed record GroupFilter(string? Name, int Count)
    {
        public override string ToString() => $"{Name ?? "همه گروه‌ها"}  ({Count})";
    }

    public static GroupFilter[] Groups(IEnumerable<DownloadItem> items, IEnumerable<string?> configured)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in configured)
            if (!string.IsNullOrWhiteSpace(name)) counts.TryAdd(name, 0);
        int total = 0;
        foreach (var item in items)
        {
            total++;
            var name = item.Group;
            if (!string.IsNullOrWhiteSpace(name)) counts[name] = counts.GetValueOrDefault(name) + 1;
        }
        return counts.OrderBy(pair => pair.Key)
            .Select(pair => new GroupFilter(pair.Key, pair.Value))
            .Prepend(new GroupFilter(null, total)).ToArray();
    }

    public static string DisplayHost(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
            ? uri.IdnHost : "—";

    public static bool SameDownloadUrl(string? original,string? accepted) =>
        Uri.TryCreate(original,UriKind.Absolute,out var first) && Uri.TryCreate(accepted,UriKind.Absolute,out var second) &&
        string.Equals(first.AbsoluteUri,second.AbsoluteUri,StringComparison.Ordinal);
    public static bool Matches(DownloadItem item, string filter, string query, string category="all", string? group=null)
    {
        var matches = filter switch {
            "active" => item.Status == DownloadStatus.Downloading,
            "waiting" => item.Status == DownloadStatus.Pending,
            "paused" => item.Status is DownloadStatus.Paused or DownloadStatus.Stopped,
            "complete" => item.Status == DownloadStatus.Completed,
            "failed" => item.Status == DownloadStatus.Failed,
            _ => true
        };
        return matches && (category=="all" || Category(item.FileName)==category) && (group==null || string.Equals(item.Group,group,StringComparison.Ordinal)) && (string.IsNullOrWhiteSpace(query) || (item.FileName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) || (item.Group?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    public static string Category(string? fileName) => System.IO.Path.GetExtension(fileName??"").ToLowerInvariant() switch
    {
        ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".m4v" or ".ts" => "video",
        ".mp3" or ".wav" or ".m4a" or ".flac" or ".ogg" or ".aac" or ".opus" => "audio",
        ".pdf" or ".txt" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".epub" or ".csv" => "document",
        ".exe" or ".msi" or ".msix" or ".apk" or ".appx" or ".deb" or ".rpm" => "app",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".iso" => "archive",
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".svg" or ".bmp" or ".ico" => "image",
        _ => "other"
    };

    public static TaskbarState Taskbar(IEnumerable<DownloadItem> transfers, DownloadItem? selected)
    {
        bool canPause = selected is { Status: DownloadStatus.Downloading, CanResume: true };
        bool canResume = selected is { Status: DownloadStatus.Paused, CanResume: true };
        var candidates = transfers.Where(d=>d.Status is DownloadStatus.Downloading or DownloadStatus.Paused).ToArray();
        var active = candidates.Where(d=>d.Status == DownloadStatus.Downloading).ToArray();
        var shown = active.Length > 0 ? active : candidates;
        if (shown.Length == 0) return new(TaskbarItemProgressState.None, 0, canPause, canResume);
        if (shown.Any(d=>d.IsLengthUnknown || d.TotalBytes <= 0))
            return new(active.Length > 0 ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Paused, 0, canPause, canResume);
        var total = shown.Sum(d => (double)d.TotalBytes);
        var done = shown.Sum(d => (double)Math.Clamp(d.DownloadedBytes, 0L, d.TotalBytes));
        return new(active.Length > 0 ? TaskbarItemProgressState.Normal : TaskbarItemProgressState.Paused, Math.Clamp(done / total, 0d, 1d), canPause, canResume);
    }
}