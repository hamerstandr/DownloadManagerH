using System.IO.Pipes;
using System.Security.Principal;
using System.Buffers.Binary;
using System.Text.Json;

namespace H.Core;

// Commands are fixed, bounded, same-user named-pipe frames. Only Studio relays
// between the two applications. A phone never supplies a Windows file path.
public sealed record DownloadCenterRequest(string Action, Guid Key=default, string? Url=null, DownloadCenterEntry? Expected=null);
public sealed record DownloadCenterEntry(Guid Key,string Name,long Size,long Received,string State,bool CanRemove,
    string? LocalPath=null,long LastWriteTicks=0,long CreationTicks=0,string? Identity=null,bool CanDelete=false);
public sealed record DownloadCenterReply(bool Ok,DownloadCenterEntry[]? Entries=null);
public sealed class DownloadCenterPipe : IDisposable
{
    public const int MaxRows=80;
    const int MaxRequest=8192,MaxReply=512*1024;
    static string DefaultName=>"HSuite.DownloadCenter.v1."+WindowsIdentity.GetCurrent().User!.Value;
    readonly CancellationTokenSource stop=new();
    readonly Task loop;
    readonly string name;
    readonly Func<bool> enabled;
    public DownloadCenterPipe(Func<DownloadCenterRequest,CancellationToken,Task<DownloadCenterReply>> execute)
        :this(DefaultName,()=>Bus.Enabled,execute){}
    DownloadCenterPipe(string name,Func<bool> enabled,Func<DownloadCenterRequest,CancellationToken,Task<DownloadCenterReply>> execute)
    {
        this.name=name;this.enabled=enabled;
        loop=Task.Run(()=>Serve(execute));
    }
    internal static DownloadCenterPipe Relay()=>new("Studio."+DefaultName,()=>Bus.Enabled,
        async(q,ct)=>await Exchange(DefaultName,q,()=>Bus.Enabled,ct).ConfigureAwait(false)??new(false));
    public static Task<DownloadCenterReply?> SendAsync(DownloadCenterRequest q,CancellationToken ct=default)
        =>Exchange("Studio."+DefaultName,q,()=>Bus.Enabled,ct);
    static bool Valid(DownloadCenterRequest? q)=>q?.Action switch{
        "list"=>q.Key==Guid.Empty&&q.Url==null&&q.Expected==null,
        "enqueue"=>q.Key==Guid.Empty&&q.Expected==null&&RemoteDownloadPolicy.TryAddress(q.Url,out _),
        "remove"=>q.Key!=Guid.Empty&&q.Url==null&&q.Expected?.Key==q.Key&&ValidEntry(q.Expected),
        "delete"=>q.Key!=Guid.Empty&&q.Url==null&&q.Expected?.Key==q.Key&&q.Expected.LocalPath?.Length<=1024&&q.Expected.Identity?.Length<=80,
        _=>false};
    static bool ValidEntry(DownloadCenterEntry? e)=>e!=null&&e.Key!=Guid.Empty&&ManagedDownloadPipe.ValidName(e.Name)&&
        e.Size>=0&&e.Received>=0&&e.State is ("pending" or "downloading" or "paused" or "completed" or "failed" or "stopped" or "missing")&&
        (e.LocalPath==null||e.LocalPath.Length<=1024)&&(e.Identity==null||e.Identity.Length<=80);
    static DownloadCenterReply Clean(DownloadCenterReply? r)
        =>r is {Ok:true}?new(true,r.Entries?.Where(ValidEntry).DistinctBy(e=>e.Key).Take(MaxRows).ToArray()):new(false);
    static async Task<T?> Read<T>(Stream pipe,int max,CancellationToken ct)
    {
        byte[] length=new byte[4];
        await pipe.ReadExactlyAsync(length,ct).ConfigureAwait(false);
        int n=BinaryPrimitives.ReadInt32LittleEndian(length);
        if(n<2||n>max)throw new IOException("Invalid frame size");
        byte[] data=new byte[n];
        await pipe.ReadExactlyAsync(data,ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(data);
    }
    static async Task Write<T>(Stream pipe,T value,int max,CancellationToken ct)
    {
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(value);
        if(data.Length>max)throw new IOException("Oversized frame");
        byte[] length=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(length,data.Length);
        await pipe.WriteAsync(length,ct).ConfigureAwait(false);
        await pipe.WriteAsync(data,ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);
    }
    async Task Serve(Func<DownloadCenterRequest,CancellationToken,Task<DownloadCenterReply>> execute)
    {
        while(!stop.IsCancellationRequested)
        {
            try{
                if(!enabled()){await Task.Delay(500,stop.Token);continue;}
                using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly|PipeOptions.FirstPipeInstance);
                await server.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(12000);
                var q=await Read<DownloadCenterRequest>(server,MaxRequest,deadline.Token).ConfigureAwait(false);
                if(!Valid(q)||!enabled())continue;
                var reply=Clean(await execute(q!,deadline.Token).ConfigureAwait(false));
                await Write(server,reply,MaxReply,deadline.Token).ConfigureAwait(false);
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException or JsonException or ArgumentException){
                try{await Task.Delay(100,stop.Token);}catch(OperationCanceledException){break;}
            }
        }
    }
    static async Task<DownloadCenterReply?> Exchange(string name,DownloadCenterRequest q,Func<bool> enabled,CancellationToken ct)
    {
        if(!enabled()||!Valid(q))return null;
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(name.StartsWith("Studio.")?15000:11000);
            using var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(1600,timeout.Token).ConfigureAwait(false);
            await Write(pipe,q,MaxRequest,timeout.Token).ConfigureAwait(false);
            return Clean(await Read<DownloadCenterReply>(pipe,MaxReply,timeout.Token).ConfigureAwait(false));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or JsonException or ArgumentException){return null;}
    }
    public static async Task ExerciseSyntheticAsync()
    {
        var id=Guid.NewGuid();string pipe="HSuite.DownloadCenter.Fixture."+id.ToString("N");
        using var source=new DownloadCenterPipe(pipe,()=>true,(q,ct)=>Task.FromResult(q.Action=="list"?
            new DownloadCenterReply(true,[new(id,"sample.bin",9,9,"completed",true)]):new(q.Key==id)));
        using var studio=new DownloadCenterPipe("Studio."+pipe,()=>true,async(q,ct)=>await Exchange(pipe,q,()=>true,ct)??new(false));
        var list=await Exchange("Studio."+pipe,new("list"),()=>true,default);
        if(list?.Entries?.Single().Key!=id)throw new Exception("Download Center relay");
        if((await Exchange("Studio."+pipe,new("remove",id,Expected:new(id,"sample.bin",9,9,"completed",true)),()=>true,default))?.Ok!=true)throw new Exception("Scoped command");
        if(await Exchange("Studio."+pipe,new("enqueue",Url:"http://127.0.0.1/"),()=>true,default)!=null)throw new Exception("Private URL accepted");
    }
    public void Dispose(){stop.Cancel();try{loop.Wait(1600);}catch(AggregateException){}stop.Dispose();}
}
