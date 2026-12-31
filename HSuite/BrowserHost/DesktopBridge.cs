using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HSuite.BrowserHost;

// Browser has no network access to this host and never receives the local bridge key.
public sealed class DesktopBridge : IDisposable
{
    private readonly HttpClient client;
    private readonly Func<(bool Enabled,string Token)> configuration;
    private readonly Action launch;
    private readonly Func<bool> isDesktopRunning;
    public DesktopBridge(Func<(bool Enabled,string Token)> configuration, Action launch, HttpMessageHandler? handler = null, Func<bool>? isDesktopRunning = null)
    {
        this.configuration = configuration;
        this.launch = launch;
        this.isDesktopRunning = isDesktopRunning ?? IsDesktopRunning;
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false, UseProxy=false });
        client.BaseAddress = new Uri("http://127.0.0.1:24680/");
        client.Timeout = TimeSpan.FromSeconds(110);
    }
    private async Task<JsonDocument?> Request(string method, IReadOnlyList<string> urls, string token, CancellationToken ct)
    {
        using var request=new HttpRequestMessage(method=="status"?HttpMethod.Get:HttpMethod.Post,method=="status"?"status/":"add/");
        request.Headers.Add("X-DMH-Api-Token",token);
        if(method=="review")request.Content=JsonContent.Create(new { links=urls.Select(url=>new { url }),type="review",extensionVersion="3.4.0" });
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!response.IsSuccessStatusCode) return null;
        if(response.Content.Headers.ContentLength>1024*1024)return null;
        using var stream=await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        byte[] chunk=new byte[8192];
        int n;
        while((n=await stream.ReadAsync(chunk,ct))>0){if(buffer.Length+n>1024*1024)return null;await buffer.WriteAsync(chunk.AsMemory(0,n),ct);}
        return JsonDocument.Parse(buffer.ToArray(),new JsonDocumentOptions{MaxDepth=20});
    }
    private async Task<JsonDocument?> Status(string token,CancellationToken ct)
    {
        using var shortTimeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        shortTimeout.CancelAfter(TimeSpan.FromSeconds(2));
        try { return await Request("status",Array.Empty<string>(),token,shortTimeout.Token); }
        catch(HttpRequestException) { return null; }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return null;}
    }
    public async Task<object> ForwardAsync(string method,IReadOnlyList<string> urls,CancellationToken ct)
    {
        var config=configuration();
        if(!config.Enabled || string.IsNullOrWhiteSpace(config.Token) || config.Token.Length!=64 || config.Token.Any(c=>!Uri.IsHexDigit(c)))
            return new { error = "ابتدا ارتباط افزونه را در تنظیمات مدیر دانلود فعال کنید." };
        JsonDocument? status=await Status(config.Token,ct);
        if(status==null && method=="review")
        {
            // Only a user-initiated review wakes the application; status checks never launch it.
            launch();
            for(int i=0;i<15 && status==null;i++){await Task.Delay(750,ct);config=configuration();if(!config.Enabled) break;status=await Status(config.Token,ct);}
        }
        if(status==null && method=="status" && !isDesktopRunning())return new {status="ready",reviewDialog=true,reviewBatch=true,transport="native",version=1};
        if(status==null)return new { error="مدیر دانلود در دسترس نیست یا اتصال غیرفعال است." };
        using(status)
        {
            var root=status.RootElement;
            if(!root.TryGetProperty("status",out var running) || running.GetString()!="running" ||
               !Flag(root,"reviewDialog") || !Flag(root,"reviewBatch"))
                return new { error="نسخهٔ مدیر دانلود با افزونه سازگار نیست." };
            if(method=="status")return new {status="running",reviewDialog=true,reviewBatch=true,transport="native",version=1};
        }
        // Never retry a review after it was submitted; it may already be visible.
        using var review=await Request("review",urls,config.Token,ct);
        if(review==null)return new { error="پاسخ قطعی دریافت نشد؛ پنجره و صف مدیر دانلود را بررسی کنید." };
        var body=review.RootElement;
        int added=IntValue(body,"addedCount");
        int errors=IntValue(body,"errorCount");
        if(added<0 || added>urls.Count || errors<0) return new { error="پاسخ نامعتبر مدیر دانلود" };
        if(added==0 && errors>0)return new {error="پیوند پذیرفته نشد؛ تنظیمات فیلتر دانلود را بررسی کنید."};
        return new {success=added>0,addedCount=added,cancelled=added==0 && errors==0,handoffApproved=added==1 && errors==0 && urls.Count==1 && Flag(body,"handoffApproved")};
    }
    private static bool Flag(JsonElement e,string key)=>e.TryGetProperty(key,out var p)&&p.ValueKind==JsonValueKind.True;
    private static int IntValue(JsonElement e,string key)=>e.TryGetProperty(key,out var p)&&p.TryGetInt32(out var n)?n:0;
    public void Dispose()=>client.Dispose();

    public static (bool Enabled,string Token) ReadLocalConfiguration()
    {
        try
        {
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DownloadManagerH","settings.json");
            if(!File.Exists(path) || new FileInfo(path).Length>1024*1024)return (false,"");
            using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
            var root=doc.RootElement;
            return (Flag(root,"BrowserBridgeEnabled"),root.TryGetProperty("PluginApiToken",out var token)?token.GetString()??"":"");
        }
        catch {return (false,"");}
    }

    private static bool IsDesktopRunning()
    {
        try { using var processes=new ProcessCollection(Process.GetProcessesByName("DownloadManagerH")); return processes.Items.Length>0; }
        catch {return true;}
    }
    public static void LaunchDesktop()
    {
        try
        {
            using var gate=new Mutex(false,@"Local\HSuiteBrowserHostLaunch");
            bool entered=false;
            try {
                try { entered=gate.WaitOne(TimeSpan.FromSeconds(2)); }
                catch(AbandonedMutexException){entered=true;}
                if(!entered)return;
                using var running=new ProcessCollection(Process.GetProcessesByName("DownloadManagerH"));
                if(running.Items.Length>0)return;
                var executable=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","DownloadManagerH.exe"));
                if(!File.Exists(executable))return;
                Process.Start(new ProcessStartInfo(executable){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(executable)!})?.Dispose();
            }finally{if(entered)gate.ReleaseMutex();}
        }catch{}
    }
    private sealed class ProcessCollection(Process[] items):IDisposable
    {
        public Process[] Items=>items;
        public void Dispose(){foreach(var p in items)p.Dispose();}
    }
}