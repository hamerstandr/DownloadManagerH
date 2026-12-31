using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Buffers.Binary;
namespace H.Core;

public sealed class SuiteServer : IAsyncDisposable
{
    sealed record Request(byte Code,TaskCompletionSource<bool> Ack,long Deadline);
    readonly CancellationTokenSource stop=new();
    readonly ConcurrentDictionary<byte,(int value,long time)> live=new();
    readonly ConcurrentDictionary<byte,TaskCompletionSource<Request>> waiting=new();
    readonly ConcurrentDictionary<int,Task> handlers=new();
    readonly string pipeName=Bus.Name;
    Task? accept;
    int serial;
    public bool Running=>accept is {IsCompleted:false} && !stop.IsCancellationRequested;
    public string Summary(){
        long now=Environment.TickCount64;
        return string.Join(Environment.NewLine,live.OrderBy(x=>x.Key).Where(x=>now-x.Value.time<16000)
            .Select(x=>Bus.Ids[x.Key]+(x.Key switch{
                2=>"  ·  "+x.Value.value+"%",3=>"  ·  "+x.Value.value+" downloads",
                4=>"  ·  "+x.Value.value+" notebooks",_=>"  ·  online"})));
    }
    NamedPipeServerStream Open(bool first)=>new(pipeName,PipeDirection.InOut,32,PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly|(first?PipeOptions.FirstPipeInstance:0));
    ManagedDownloadPipe? musicRelay, downloadRelay; DownloadCenterPipe? downloadCenterRelay;
    public void Start(){
        if(accept!=null)throw new InvalidOperationException("Create a new server instance.");
        var pipe=Open(true);
        musicRelay=ManagedDownloadPipe.Relay(true);
        downloadRelay=ManagedDownloadPipe.Relay(false);
        downloadCenterRelay=DownloadCenterPipe.Relay();
        accept=Task.Run(()=>Accept(pipe));
    }
    async Task Accept(NamedPipeServerStream next){
        try{
            while(!stop.IsCancellationRequested){
                await next.WaitForConnectionAsync(stop.Token);
                var connected=next;
                while(true){
                    try{next=Open(false);break;}
                    catch(IOException){await Task.Delay(100,stop.Token);}
                }
                int id=Interlocked.Increment(ref serial);
                var task=Handle(connected);
                handlers[id]=task;
                _=task.ContinueWith(t=>{handlers.TryRemove(id,out _);},TaskScheduler.Default);
            }
        }catch(OperationCanceledException){}finally{next.Dispose();}
    }
    async Task Handle(NamedPipeServerStream pipe){
        using(pipe)
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)){
            limit.CancelAfter(3500);
            var token=limit.Token;
            byte[] frame=new byte[6];
            try{
                await pipe.ReadExactlyAsync(frame.AsMemory(),token);
                byte kind=frame[0],id=frame[1];
                int value=BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(2));
                bool ok=false;
                if(!Bus.Enabled)return;
                if(kind==1 && id<Bus.Ids.Length && value>=0 && value<=(id==2?100:1000000)){
                    live[id]=(value,Environment.TickCount64);
                    ok=true;
                }else if(kind==2 && id is >=1 and <=6){
                    byte target=(byte)(id<=4?2:3);
                    limit.CancelAfter(2400);
                    var req=new Request(id,new(TaskCreationOptions.RunContinuationsAsynchronously),Environment.TickCount64+1800);
                    while(Environment.TickCount64<req.Deadline){
                        if(waiting.TryRemove(target,out var worker) && worker.TrySetResult(req)){
                            ok=await req.Ack.Task.WaitAsync(token);break;
                        }
                        await Task.Delay(30,token);
                    }
                }else if(kind==3 && id is 2 or 3){
                    var slot=new TaskCompletionSource<Request>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if(!waiting.TryAdd(id,slot)){await Task.Delay(500,token);return;}
                    try{
                        limit.CancelAfter(12000);
                        var req=await slot.Task.WaitAsync(token);
                        if(Environment.TickCount64>req.Deadline||!Bus.Enabled)return;
                        limit.CancelAfter(2000);
                        frame[0]=req.Code;
                        await pipe.WriteAsync(frame.AsMemory(0,1),token);
                        await pipe.ReadExactlyAsync(frame.AsMemory(0,1),token);
                        ok=frame[0]==1;
                        req.Ack.TrySetResult(ok);
                    }finally{
                        slot.TrySetCanceled();
                        waiting.TryRemove(new KeyValuePair<byte,TaskCompletionSource<Request>>(id,slot));
                    }
                }
                frame[0]=(byte)(ok?1:0);
                await pipe.WriteAsync(frame.AsMemory(0,1),token);
            }catch(Exception e) when(e is OperationCanceledException or IOException or UnauthorizedAccessException){}
        }
    }
    public async ValueTask DisposeAsync(){
        musicRelay?.Dispose();downloadRelay?.Dispose();downloadCenterRelay?.Dispose();
        stop.Cancel();
        if(accept!=null)await accept;
        await Task.WhenAll(handlers.Values);
        live.Clear();stop.Dispose();
    }
}