using System.IO;
using System.Net.Http;

namespace DownloadManagerH.Models;

/// <summary>Only direct, authorized video files; never a player page, streaming manifest or media extractor.</summary>
public static class VideoDownloadSource
{
    public const string StudioUrl = "https://studio.youtube.com/";
    public const string TakeoutUrl = "https://takeout.google.com/";
    public const string HelpUrl = "https://support.google.com/youtube/answer/56100/";
    private static readonly Dictionary<string, string[]> VideoTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = ["video/mp4"],
        [".m4v"] = ["video/mp4", "video/x-m4v"],
        [".webm"] = ["video/webm"],
        [".mov"] = ["video/quicktime"],
        [".mkv"] = ["video/x-matroska", "video/matroska"],
        [".avi"] = ["video/x-msvideo", "video/avi"],
        [".wmv"] = ["video/x-ms-wmv"],
    };

    // Not the general download engine client. No redirect, cookies, or credentials.
    internal static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false
    }) { Timeout = TimeSpan.FromMinutes(10) };

    public static bool IsYouTubeAddress(Uri uri)
    {
        var host = uri.IdnHost.TrimEnd('.');
        return new[] { "youtube.com", "youtu.be", "youtube-nocookie.com", "googlevideo.com", "ytimg.com", "youtube.googleapis.com", "youtubei.googleapis.com" }
            .Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
    }

    public static bool TryGetDirectFile(string text, out Uri? uri, out string fileName, out string error)
    {
        fileName = "";
        error = "";
        uri = null;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttps && !(parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)))
        {
            error = "نشانی مستقیم HTTPS (یا آزمایشی محلی) وارد کنید.";
            return false;
        }
        if (IsYouTubeAddress(parsed))
        {
            error = "برای ویدیوی یوتیوب از گزینهٔ رسمی YouTube Studio استفاده کنید؛ پیوند پخش یا CDN قابل دریافت نیست.";
            return false;
        }
        if (!string.IsNullOrEmpty(parsed.UserInfo) || !string.IsNullOrEmpty(parsed.Query) ||
            !string.IsNullOrEmpty(parsed.Fragment))
        {
            error = "از نشانی عمومی فایل بدون اطلاعات ورود، توکن، پارامتر یا بخش اضافی استفاده کنید.";
            return false;
        }
        try
        {
            var name = Uri.UnescapeDataString(parsed.Segments.LastOrDefault() ?? "");
            if (!IsValidVideoName(name))
            {
                error = "پیوند باید مستقیماً به فایل ویدیویی MP4، WebM، MOV، MKV، AVI، WMV یا M4V برسد.";
                return false;
            }
            uri = parsed;
            fileName = name;
            return true;
        }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException)
        {
            error = "نام فایل در نشانی معتبر نیست.";
            return false;
        }
    }

    public static bool IsValidVideoName(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName) && fileName.Length <= 200 &&
        fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !fileName.Contains('/') && !fileName.Contains('\\') &&
        Path.GetFileName(fileName) == fileName &&
        !new[] {"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}
            .Contains(Path.GetFileNameWithoutExtension(fileName).Split('.')[0].TrimEnd(' ','.'), StringComparer.OrdinalIgnoreCase) &&
        VideoTypes.ContainsKey(Path.GetExtension(fileName));

    public static bool TryBuildItem(string url, string fileName, string folder, string group, int parallelParts,
        bool hasPermission, out DownloadItem? item, out string error)
    {
        item = null;
        if (!TryGetDirectFile(url, out Uri? uri, out var suggested, out error))
            return false;
        if (!hasPermission)
        {
            error = "ابتدا تأیید کنید که مجوز دریافت این ویدیو را دارید.";
            return false;
        }
        var name = string.IsNullOrWhiteSpace(fileName) ? suggested : fileName.Trim();
        if (!IsValidVideoName(name) ||
            !Path.GetExtension(name).Equals(Path.GetExtension(suggested), StringComparison.OrdinalIgnoreCase))
        {
            error = "نام فایل باید معتبر باشد و پسوند ویدیو را حفظ کند.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
        {
            error = "یک پوشهٔ موجود برای ذخیره انتخاب کنید.";
            return false;
        }
        item = new DownloadItem
        {
            AuthorizedDirectVideo = true,
            Url = uri!.AbsoluteUri,
            FileName = name,
            SavePath = folder,
            Group = string.IsNullOrWhiteSpace(group) ? "ویدیوها" : group,
            Status = DownloadStatus.Pending,
            Speed = "-",
            ParallelParts = Math.Clamp(parallelParts, 1, 32)
        };
        error = "";
        return true;
    }

    internal static Uri ValidateTransferAddress(DownloadItem item)
    {
        if (!TryGetDirectFile(item.Url, out Uri? uri, out var name, out var error))
            throw new IOException(error);
        if (!IsValidVideoName(item.FileName) || !Path.GetExtension(name).Equals(Path.GetExtension(item.FileName), StringComparison.OrdinalIgnoreCase))
            throw new IOException("نام یا پسوند ویدیوی صف نامعتبر است.");
        return uri!;
    }

    internal static void ValidateResponse(DownloadItem item, HttpResponseMessage response)
    {
        var uri = response.RequestMessage?.RequestUri;
        if (uri == null || uri != ValidateTransferAddress(item) ||
            !response.IsSuccessStatusCode)
            throw new IOException("سرور فایل مستقیم ارائه نکرد. تغییر مسیر و پاسخ نیازمند ورود پذیرفته نمی‌شود.");
        string? mime = response.Content.Headers.ContentType?.MediaType;
        if (mime == null || !VideoTypes[Path.GetExtension(item.FileName)].Contains(mime, StringComparer.OrdinalIgnoreCase))
            throw new IOException("نوع فایل دریافتی با پسوند ویدیو سازگار نیست؛ صفحهٔ HTML و جریان پخش پذیرفته نمی‌شوند.");
    }
}
