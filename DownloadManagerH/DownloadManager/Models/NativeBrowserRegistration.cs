using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DownloadManagerH.Models;

// Registration is per-user, opt-in and allowlists exactly one extension per browser.
// The browser's own install/permission UI is never modified.
public static class NativeBrowserRegistration
{
    public const string HostName = "ir.hamed.downloadmanager";
    public const string FirefoxId = "hsuite-download@hamerstandr.github.io";
    public sealed record Entry(string Browser,string Id,string Manifest);
    private static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HSuite","BrowserNative");
    private static readonly string ConfigPath=Path.Combine(Root,"registrations.json");
    private static readonly JsonSerializerOptions Options=new(){WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase,PropertyNameCaseInsensitive=true};
    private static readonly Dictionary<string,string> Paths=new(StringComparer.Ordinal) {
        ["chrome"]=@"Software\Google\Chrome\NativeMessagingHosts",
        ["edge"]=@"Software\Microsoft\Edge\NativeMessagingHosts",
        ["firefox"]=@"Software\Mozilla\NativeMessagingHosts"
    };
    public static bool ValidId(string browser,string id) =>
        browser is "chrome" or "edge" ? Regex.IsMatch(id??"","^[a-p]{32}$",RegexOptions.CultureInvariant) :
        browser=="firefox" && string.Equals(id,FirefoxId,StringComparison.Ordinal);
    public static string BuildManifest(string browser,string id,string hostPath)
    {
        if(!ValidId(browser,id) || !Path.IsPathFullyQualified(hostPath))throw new ArgumentException("Invalid extension ID or host path");
        var data=new Dictionary<string,object>{["name"]=HostName,["description"]="H Suite DownloadManagerH",["path"]=hostPath,["type"]="stdio"};
        if(browser=="firefox")data["allowed_extensions"]=new[]{id};else data["allowed_origins"]=new[]{$"chrome-extension://{id}/"};
        return JsonSerializer.Serialize(data,Options);
    }
    private static List<Entry> ReadEntries() {
        if(!File.Exists(ConfigPath))return new();
        if(new FileInfo(ConfigPath).Length>65536)throw new IOException("Registration configuration too large");
        return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(ConfigPath),Options)??new();
    }
    private static void AtomicWrite(string path,string content) {
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temporary,content,new UTF8Encoding(false));
        File.Move(temporary,path,true);
    }
    private static string ManifestPath(string browser)=>Path.Combine(Root,browser+".json");
    private static string RegistryPath(string browser)=>Paths[browser]+"\\"+HostName;
    public static string? GetId(string browser) => ReadEntries().FirstOrDefault(e=>e.Browser==browser)?.Id;
    public static void Register(string browser,string id)
    {
        if(!ValidId(browser,id))throw new ArgumentException("شناسه افزونه معتبر نیست.");
        string host=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"NativeHost","H.BrowserHost.exe"));
        if(!File.Exists(host))throw new FileNotFoundException("میزبان در این نسخه موجود نیست؛ بسته کامل را نصب کنید.");
        Directory.CreateDirectory(Root);
        var manifest=ManifestPath(browser);
        var registry=RegistryPath(browser);
        var entries=ReadEntries();
        // Do not overwrite another application's or installation's host registration.
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}) {
            using var hive=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,view);
            using var existing=hive.OpenSubKey(registry);
            if(existing?.GetValue(null) is string previous && !string.Equals(previous,manifest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("ثبت دیگری برای این میزبان وجود دارد.");
        }
        AtomicWrite(manifest,BuildManifest(browser,id,host));
        entries.RemoveAll(e=>e.Browser==browser);
        entries.Add(new(browser,id,manifest));
        AtomicWrite(ConfigPath,JsonSerializer.Serialize(entries,Options));
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}) {
            using var hive=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,view);
            using var key=hive.CreateSubKey(registry,true);
            key.SetValue("",manifest,RegistryValueKind.String);
        }
    }
    public static void Unregister(string browser)
    {
        if(!Paths.ContainsKey(browser))throw new ArgumentException("Unknown browser");
        var manifest=ManifestPath(browser);
        var entries=ReadEntries();
        entries.RemoveAll(e=>e.Browser==browser);
        if(Directory.Exists(Root))AtomicWrite(ConfigPath,JsonSerializer.Serialize(entries,Options));
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}) {
            using var hive=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,view);
            var path=RegistryPath(browser);
            using(var key=hive.OpenSubKey(path)) {
                if(key?.GetValue(null) is not string existing || !string.Equals(existing,manifest,StringComparison.OrdinalIgnoreCase))continue;
            }
            hive.DeleteSubKey(path,false);
        }
        // The small manifest is retained as a harmless troubleshooting record; its registry mapping is gone.
    }
}
