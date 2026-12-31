using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.IO;

namespace H.Core;

// Remote requests are not ordinary desktop Web sessions: no cookies, proxies,
// local addresses, authentication, signed URLs, or protected playback manifests.
// DNS is checked at the actual socket connect (not an earlier vulnerable lookup).
public static class RemoteDownloadPolicy
{
    public static bool PublicAddress(IPAddress a)
    {
        if(a.IsIPv4MappedToIPv6)a=a.MapToIPv4();
        byte[] b=a.GetAddressBytes();
        if(b.Length==4){
            int x=b[0],y=b[1],z=b[2];
            return x is >0 and <224 && x!=10&&x!=127&&!(x==100&&y is >=64 and <=127)&&
                !(x==169&&y==254)&&!(x==172&&y is >=16 and <=31)&&
                !(x==192&&(y==168||y==0||y==88&&z==99))&&
                !(x==198&&(y is 18 or 19||y==51&&z==100))&&!(x==203&&y==0&&z==113);
        }
        // Current globally routable unicast IPv6 only; reject special-purpose,
        // transition and documentation blocks (including NAT64's non-global prefix).
        return b.Length==16 && (b[0]&0xe0)==0x20&&
            !(b[0]==0x20&&b[1]==0x01&&(b[2]<=0x01||b[2]==0x0d&&b[3]==0xb8))&&
            !(b[0]==0x20&&b[1]==0x02)&&!(b[0]==0x3f&&b[1]==0xff);
    }
    public static bool TryAddress(string? text,out Uri? uri)
    {
        uri=null;
        if(string.IsNullOrWhiteSpace(text)||text.Length>2048||text!=text.Trim()||text.Any(char.IsControl)||
            !Uri.TryCreate(text,UriKind.Absolute,out var parsed)||parsed.Scheme is not ("http" or "https")||
            !parsed.IsDefaultPort||parsed.IsLoopback||parsed.UserInfo.Length!=0||parsed.Query.Length!=0||parsed.Fragment.Length!=0)
            return false;
        string host=parsed.IdnHost.TrimEnd('.').ToLowerInvariant();
        if(host.Length==0||host=="localhost"||host.EndsWith(".localhost")||host.EndsWith(".local")||host.EndsWith(".internal")||
            new[]{"youtube.com","youtu.be","youtube-nocookie.com","googlevideo.com","ytimg.com","youtube.googleapis.com","youtubei.googleapis.com"}
            .Any(d=>host==d||host.EndsWith("."+d,StringComparison.Ordinal)))return false;
        if(IPAddress.TryParse(parsed.DnsSafeHost.Trim('[',']'),out var address)){if(!PublicAddress(address))return false;}
        else if(parsed.HostNameType!=UriHostNameType.Dns||!host.Contains('.'))return false;
        try{
            var name=Uri.UnescapeDataString(parsed.AbsolutePath);
            if(name.EndsWith(".m3u8",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".mpd",StringComparison.OrdinalIgnoreCase)||
                name.EndsWith(".m3u",StringComparison.OrdinalIgnoreCase))return false;
        }catch(UriFormatException){return false;}
        uri=parsed;return true;
    }
    public static bool AllPublic(IReadOnlyCollection<IPAddress> addresses)=>addresses.Count>0&&addresses.All(PublicAddress);
    public static readonly HttpClient Client=CreateClient();
    static HttpClient CreateClient()
    {
        var transport=new SocketsHttpHandler{
            AllowAutoRedirect=false,UseCookies=false,UseProxy=false,Credentials=null,PreAuthenticate=false,
            ConnectTimeout=TimeSpan.FromSeconds(15),PooledConnectionLifetime=TimeSpan.FromMinutes(2),
            ConnectCallback=async(ctx,ct)=>{
                var addresses=IPAddress.TryParse(ctx.DnsEndPoint.Host,out var literal)?new[]{literal}:
                    await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host,ct).ConfigureAwait(false);
                if(!AllPublic(addresses))throw new HttpRequestException("Remote address is private or reserved");
                foreach(var a in addresses){
                    var socket=new Socket(a.AddressFamily,SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
                    try{await socket.ConnectAsync(new IPEndPoint(a,ctx.DnsEndPoint.Port),ct).ConfigureAwait(false);return new NetworkStream(socket,ownsSocket:true);}
                    catch(SocketException){socket.Dispose();}
                    catch{socket.Dispose();throw;}
                }
                throw new HttpRequestException("Public host unavailable");
            }
        };
        return new HttpClient(new RedirectGuard(transport)){Timeout=TimeSpan.FromMinutes(10)};
    }
    sealed class RedirectGuard(HttpMessageHandler transport):DelegatingHandler(transport)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage original,CancellationToken ct)
        {
            if(original.Method!=HttpMethod.Get||!TryAddress(original.RequestUri?.AbsoluteUri,out var current))throw new HttpRequestException("Only public direct file links are allowed");
            for(int i=0;i<=5;i++){
                using var request=new HttpRequestMessage(HttpMethod.Get,current);
                if(original.Headers.Range!=null)request.Headers.Range=original.Headers.Range;
                if(original.Headers.IfRange!=null)request.Headers.IfRange=original.Headers.IfRange;
                request.Headers.AcceptEncoding.ParseAdd("identity");
                var response=await base.SendAsync(request,ct).ConfigureAwait(false);
                if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                    var location=response.Headers.Location;response.Dispose();
                    if(i==5||location==null||!Uri.TryCreate(current!,location,out var next)||
                        !TryAddress(next.AbsoluteUri,out var valid)||(current!.Scheme=="https"&&valid!.Scheme!="https"))
                        throw new HttpRequestException("Unsafe redirect");
                    current=valid;continue;
                }
                if(response.IsSuccessStatusCode){
                    var mime=response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant()??"";
                    if(mime=="text/html"||mime=="application/xhtml+xml"||mime.Contains("mpegurl")||mime=="application/dash+xml"){
                        response.Dispose();throw new HttpRequestException("A player page or streaming manifest is not a direct file");
                    }
                }
                return response;
            }
            throw new HttpRequestException("Redirect limit");
        }
    }
    // An in-memory transport exercises the exact redirect handler, never making
    // outside network requests. The socket path applies the same address predicate.
    public static async Task ExerciseSyntheticAsync()
    {
        foreach(var address in new[]{"0.0.0.0","127.1.2.3","169.254.169.254","10.1.2.3","172.16.0.1","192.168.1.1","100.64.0.1","192.0.2.1","198.18.0.1","198.51.100.1","203.0.113.1","224.0.0.1","::","::1","fc00::1","fe80::1","::ffff:127.0.0.1","2001:db8::1","2002::1","ff00::1"})
            if(PublicAddress(IPAddress.Parse(address)))throw new Exception("Reserved address accepted "+address);
        if(!AllPublic(new[]{IPAddress.Parse("8.8.8.8"),IPAddress.Parse("2606:4700::1111")})||
            AllPublic(new[]{IPAddress.Parse("8.8.8.8"),IPAddress.Parse("127.0.0.1")}))throw new Exception("Mixed DNS set");
        foreach(string url in new[]{"file:///C:/test","https://u:p@example.com/a","https://example.com/a?token=abc","http://127.1/a","http://2130706433/a","http://0x7f000001/a","http://[::1]/a","https://example.com:8080/a","https://x.local/a","https://youtube.com/watch","https://r.googlevideo.com/v","https://example.com/list.m3u8"})
            if(TryAddress(url,out _))throw new Exception("Unsafe link accepted");
        foreach(string target in new[]{"http://127.0.0.1/a","https://googlevideo.com/a","https://example.org/file?x=1","http://example.org/file"}){
            var fixture=new RedirectFixture(target);
            using var guarded=new HttpClient(new RedirectGuard(fixture));
            bool blocked=false;
            try{using var res=await guarded.GetAsync("https://example.com/file");}
            catch(HttpRequestException){blocked=true;}
            if(!blocked||fixture.Calls!=1)throw new Exception("Redirect policy bypass");
        }
        var safe=new RedirectFixture("https://example.org/file");
        using(var guarded=new HttpClient(new RedirectGuard(safe))){
            using var request=new HttpRequestMessage(HttpMethod.Get,"https://example.com/file");
            request.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(0,9);
            request.Headers.Authorization=new("Basic","fixture");
            request.Headers.Add("Cookie","fixture=1");
            using var res=await guarded.SendAsync(request);
            if(res.StatusCode!=HttpStatusCode.OK||safe.Calls!=2||!safe.HeadersSafe)throw new Exception("Safe redirect/header handling");
        }
    }
    sealed class RedirectFixture(string destination):HttpMessageHandler
    {
        public int Calls; public bool HeadersSafe=true;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            HeadersSafe&=!request.Headers.Contains("Cookie")&&request.Headers.Authorization==null&&request.Headers.Range?.Ranges.First().From==0;
            var response=new HttpResponseMessage(Calls==1?HttpStatusCode.Redirect:HttpStatusCode.OK);
            if(Calls==1)response.Headers.Location=new Uri(destination);
            else response.Content=new ByteArrayContent(new byte[]{1,2,3});
            return Task.FromResult(response);
        }
    }

}
