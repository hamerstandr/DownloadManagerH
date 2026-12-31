using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace HSuite.BrowserHost;
public static class OwnedRegistrationCleanup
{
    // Called only by the application uninstaller, not by the browser protocol.
    public static int Run()
    {
        if(!OperatingSystem.IsWindows())return 2;
        try{
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HSuite","BrowserNative");
            string config=Path.Combine(folder,"registrations.json");
            if(!File.Exists(config))return 0;
            if(new FileInfo(config).Length>65536)return 2;
            var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true};
            var entries=JsonSerializer.Deserialize<List<Protocol.Registration>>(File.ReadAllText(config),options)??new();
            var remove=new List<Protocol.Registration>();
            string exe=Environment.ProcessPath??"";
            foreach(var e in entries){
                string? parent=e.Browser switch {
                    "chrome"=>@"Software\Google\Chrome\NativeMessagingHosts",
                    "edge"=>@"Software\Microsoft\Edge\NativeMessagingHosts",
                    "firefox"=>@"Software\Mozilla\NativeMessagingHosts",
                    _=>null };
                if(parent==null)continue;
                string manifest=Path.Combine(folder,e.Browser+".json");
                if(!string.Equals(manifest,e.Manifest,StringComparison.OrdinalIgnoreCase)||!File.Exists(manifest)||new FileInfo(manifest).Length>65536)continue;
                using var doc=JsonDocument.Parse(File.ReadAllText(manifest));
                if(!doc.RootElement.TryGetProperty("path",out var host)||!string.Equals(host.GetString(),exe,StringComparison.OrdinalIgnoreCase))continue;
                string keyPath=parent+"\\"+Protocol.HostName;
                foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}){
                    using var hive=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,view);
                    using(var key=hive.OpenSubKey(keyPath)){
                        if(key?.GetValue(null) is not string registered || !string.Equals(registered,manifest,StringComparison.OrdinalIgnoreCase))continue;
                    }
                    hive.DeleteSubKey(keyPath,false);
                }
                remove.Add(e);
            }
            if(remove.Count>0){
                entries.RemoveAll(remove.Contains);
                string temp=config+"."+Guid.NewGuid().ToString("N")+".tmp";
                File.WriteAllText(temp,JsonSerializer.Serialize(entries,options),new UTF8Encoding(false));
                File.Move(temp,config,true);
            }
            return 0;
        }catch{return 1;}
    }
}