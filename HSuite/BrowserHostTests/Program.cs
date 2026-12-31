using HSuite.BrowserHost;
using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json;

void Check(bool ok,string description){if(!ok)throw new Exception(description);}
byte[] Json(string s)=>Encoding.UTF8.GetBytes(s);
string Serialize(object value)=>JsonSerializer.Serialize(value);
string id="abcdefghijklmnopabcdefghijklmnop";
var entries=new[]{new Protocol.Registration("chrome",id,@"C:\fixture\chrome.json"),new Protocol.Registration("firefox","hsuite-download@hamerstandr.github.io",@"C:\fixture\firefox.json")};
Check(Protocol.IsAllowedCaller(new[]{$"chrome-extension://{id}/"},entries),"valid Chrome origin");
Check(!Protocol.IsAllowedCaller(new[]{"chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"},entries),"wrong Chrome origin");
Check(!Protocol.IsAllowedCaller(new[]{$"chrome-extension://{id}/extra"},entries),"origin must match exactly");
Check(Protocol.IsAllowedCaller(new[]{$"chrome-extension://{id}"},entries),"Chrome origin without slash");
if(OperatingSystem.IsWindows()){Check(Protocol.IsAllowedCaller(new[]{@"C:\fixture\firefox.json","hsuite-download@hamerstandr.github.io"},entries),"Firefox manifest and ID");Check(!Protocol.IsAllowedCaller(new[]{@"C:\fixture\other.json","hsuite-download@hamerstandr.github.io"},entries),"Firefox wrong manifest");}

using var buffer=new MemoryStream();
await Protocol.WriteAsync(buffer,new{status="ok"},CancellationToken.None);
buffer.Position=0;
var data=await Protocol.ReadAsync(buffer,CancellationToken.None);
Check(data!=null && Encoding.UTF8.GetString(data).Contains("ok"),"framing round-trip");
Check(await Protocol.ReadAsync(buffer,CancellationToken.None)==null,"clean EOF");
byte[] oversized=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(oversized,Protocol.MaxFrame+1);
try{await Protocol.ReadAsync(new MemoryStream(oversized),CancellationToken.None);throw new Exception("size accepted");}catch(InvalidDataException){}
try{await Protocol.ReadAsync(new MemoryStream(new byte[]{1,0}),CancellationToken.None);throw new Exception("short header accepted");}catch(EndOfStreamException){}
int calls=0;
Func<string,IReadOnlyList<string>,CancellationToken,Task<object>> forward=(a,urls,ct)=>{calls++;return Task.FromResult<object>(new{action=a,count=urls.Count});};
var invalid=new[]{"{}","{\"version\":2,\"action\":\"status\"}","{\"version\":1,\"action\":\"delete\"}","{\"version\":1,\"action\":\"review\",\"urls\":[\"http://127.0.0.1/a\"]}","{\"version\":1,\"action\":\"review\",\"urls\":[\"https://user:pass@example.com/a\"]}","{\"version\":1,\"action\":\"review\",\"urls\":[\"https://example.com/a\"],\"cookies\":[]}","{\"version\":1,\"action\":\"status\",\"action\":\"review\"}"};
foreach(var payload in invalid)Check(Serialize(await Protocol.HandleAsync(Json(payload),forward,CancellationToken.None)).Contains("error"),"invalid request accepted");
Check(calls==0,"invalid request forwarded");
Check(Serialize(await Protocol.HandleAsync(Json("{\"version\":1,\"action\":\"review\",\"urls\":[\"https://example.com/a\",\"https://example.com/a\"]}"),forward,CancellationToken.None)).Contains("\"count\":1"),"deduplication");
Console.WriteLine("PASS native framing, caller exactness, bounded allowlisted protocol, no credentials or private IPs");

var transport=new TestHandler();
string token=new string('A',64);int launches=0;
using var bridge=new DesktopBridge(()=>(true,token),()=>launches++,transport);
var status=Serialize(await bridge.ForwardAsync("status",Array.Empty<string>(),CancellationToken.None));
Check(status.Contains("\"transport\":\"native\"")&&!status.Contains("activeDownloads")&&!status.Contains(token)&&launches==0,"status leaked or woke app");
transport.Cancel=false;
var review=Serialize(await bridge.ForwardAsync("review",new[]{"https://example.com/a.zip"},CancellationToken.None));
Check(review.Contains("\"addedCount\":1")&&!review.Contains("savePath")&&review.Contains("\"handoffApproved\":true")&&transport.Posts==1&&launches==0,"review response invalid");
transport.Approved=false;
var revised=Serialize(await bridge.ForwardAsync("review",new[]{"https://example.com/a.zip"},CancellationToken.None));
Check(revised.Contains("\"handoffApproved\":false")&&transport.Posts==2,"changed URL or missing approval must not authorize cancellation");
transport.Cancel=true;
var cancelled=Serialize(await bridge.ForwardAsync("review",new[]{"https://example.com/a.zip"},CancellationToken.None));
Check(cancelled.Contains("\"cancelled\":true")&&transport.Posts==3,"cancel incorrect");
transport.Fail=true;
var failed=Serialize(await bridge.ForwardAsync("review",new[]{"https://example.com/a.zip"},CancellationToken.None));
Check(failed.Contains("error")&&transport.Posts==4,"failed review retried");
using var off=new DesktopBridge(()=>(false,token),()=>launches++,new TestHandler());
Check(Serialize(await off.ForwardAsync("review",new[]{"https://example.com/a.zip"},CancellationToken.None)).Contains("error")&&launches==0,"disabled native host launched");
using var stopped=new DesktopBridge(()=>(true,token),()=>launches++,new TestHandler{Offline=true},()=>false);
Check(Serialize(await stopped.ForwardAsync("status",Array.Empty<string>(),CancellationToken.None)).Contains("\"status\":\"ready\"")&&launches==0,"stopped host should be ready without launch");
Console.WriteLine("PASS native bridge status/review/cancel/failure, no duplicate retry, no secret or local paths returned; stopped desktop ready without auto launch");

sealed class TestHandler:HttpMessageHandler
{
    public int Posts; public bool Cancel,Fail,Offline; public bool Approved=true;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        if(req.RequestUri!.Host!="127.0.0.1"||req.RequestUri.Port!=24680||!req.Headers.Contains("X-DMH-Api-Token"))throw new Exception("bad destination");
        if(req.Method==HttpMethod.Post){
            Posts++;var content=await req.Content!.ReadAsStringAsync(ct);
            if(!content.Contains("\"type\":\"review\"")||content.Contains("cookies")||content.Contains("token"))throw new Exception("bad payload");
            if(Fail)return new(HttpStatusCode.Conflict){Content=new StringContent("{}")};
            return new(HttpStatusCode.OK){Content=new StringContent(Cancel?"{\"success\":false,\"addedCount\":0,\"errorCount\":0}":(Approved?"{\"success\":true,\"addedCount\":1,\"errorCount\":0,\"handoffApproved\":true,\"savePath\":\"secret\"}":"{\"success\":true,\"addedCount\":1,\"errorCount\":0}"))};
        }
        if(Offline)return new(HttpStatusCode.ServiceUnavailable){Content=new StringContent("{}")};
        return new(HttpStatusCode.OK){Content=new StringContent("{\"status\":\"running\",\"reviewDialog\":true,\"reviewBatch\":true,\"activeDownloads\":5}")};
    }
}