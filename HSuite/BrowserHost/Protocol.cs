using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace HSuite.BrowserHost;

public static class Protocol
{
    public const int MaxFrame = 256 * 1024;
    public const string HostName = "ir.hamed.downloadmanager";
    public static readonly object Invalid = new { error = "درخواست نامعتبر افزونه" };

    public static async Task<byte[]?> ReadAsync(Stream input, CancellationToken ct)
    {
        byte[] header = new byte[4];
        int first = await input.ReadAsync(header.AsMemory(0, 1), ct);
        if(first == 0) return null;
        await input.ReadExactlyAsync(header.AsMemory(1), ct);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxFrame) throw new InvalidDataException("frame limit");
        byte[] data = new byte[length];
        await input.ReadExactlyAsync(data, ct);
        return data;
    }

    public static async Task WriteAsync(Stream output, object result, CancellationToken ct)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(result);
        if(data.Length > MaxFrame) throw new InvalidDataException("response limit");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
        await output.WriteAsync(header, ct);
        await output.WriteAsync(data, ct);
        await output.FlushAsync(ct);
    }

    public static bool IsAllowedCaller(string[] args, IEnumerable<Registration> registrations)
    {
        // Chromium supplies the extension origin first. Firefox supplies its manifest path and add-on id.
        foreach (var registration in registrations)
        {
            if (registration.Browser is "chrome" or "edge")
            {
                if (args.Length > 0 && (args[0] == $"chrome-extension://{registration.Id}/" || args[0] == $"chrome-extension://{registration.Id}")) return true;
            }
            else if(registration.Browser == "firefox" && args.Length >= 2 &&
                   args[1] == registration.Id &&
                   Path.IsPathFullyQualified(args[0]) &&
                   Path.GetFullPath(args[0]).Equals(Path.GetFullPath(registration.Manifest), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public sealed record Registration(string Browser, string Id, string Manifest);

    public static async Task<object> HandleAsync(byte[] payload, Func<string,IReadOnlyList<string>,CancellationToken,Task<object>> forward, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if(root.ValueKind != JsonValueKind.Object) return Invalid;
            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach(var p in root.EnumerateObject())
                if(!properties.Add(p.Name) || p.Name is not ("version" or "action" or "urls"))return Invalid;
            if(!root.TryGetProperty("version",out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int v) || v != 1)
                return Invalid;
            if(!root.TryGetProperty("action",out var action) || action.ValueKind != JsonValueKind.String)return Invalid;
            string? method=action.GetString();
            if(method is not ("status" or "review"))return Invalid;
            if(method=="status") {
                if(root.TryGetProperty("urls",out var extra) && (extra.ValueKind != JsonValueKind.Array || extra.GetArrayLength()!=0))return Invalid;
                return await forward("status",Array.Empty<string>(),ct);
            }
            if(!root.TryGetProperty("urls",out var urls) || urls.ValueKind != JsonValueKind.Array || urls.GetArrayLength() is <1 or >50)return Invalid;
            var clean = new HashSet<string>(StringComparer.Ordinal);
            foreach(var entry in urls.EnumerateArray()) {
                if(entry.ValueKind != JsonValueKind.String) return Invalid;
                var text = entry.GetString();
                if(text is null || text.Length >4096 || !Uri.TryCreate(text,UriKind.Absolute,out var uri) ||
                   uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo) ||
                   uri.IsLoopback || uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.') ||
                   uri.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".localhost",StringComparison.OrdinalIgnoreCase))return Invalid;
                clean.Add(uri.AbsoluteUri);
            }
            return await forward("review",clean.ToArray(),ct);
        }
        catch(JsonException) { return Invalid; }
        catch(OperationCanceledException) { return new { error = "زمان پاسخ به پایان رسید؛ وضعیت دانلود را بررسی کنید." }; }
        catch(Exception) { return new { error = "ارتباط با مدیر دانلود برقرار نشد." }; }
    }
}