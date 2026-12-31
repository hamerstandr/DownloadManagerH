using HSuite.BrowserHost;
using System.Text.Json;

if(args.Length==1 && args[0]=="--unregister-owned")return OwnedRegistrationCleanup.Run();
try
{
    // Each browser is registered explicitly by the current user. Do not write logs to stdout.
    var configPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HSuite","BrowserNative","registrations.json");
    if(!File.Exists(configPath) || new FileInfo(configPath).Length>65536)return 2;
    var registrations=JsonSerializer.Deserialize<Protocol.Registration[]>(File.ReadAllText(configPath),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
    if(registrations==null || !Protocol.IsAllowedCaller(args,registrations))return 3;
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(150));
    var input=Console.OpenStandardInput(); var output=Console.OpenStandardOutput();
    var payload=await Protocol.ReadAsync(input,timeout.Token);
    if(payload==null)return 0;
    using var bridge=new DesktopBridge(DesktopBridge.ReadLocalConfiguration,DesktopBridge.LaunchDesktop);
    var result=await Protocol.HandleAsync(payload,bridge.ForwardAsync,timeout.Token);
    await Protocol.WriteAsync(output,result,timeout.Token);
    return 0;
}
catch { return 1; }
