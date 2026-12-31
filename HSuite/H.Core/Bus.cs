using Microsoft.Win32;
using System.IO.Pipes;
using System.Security.Principal;
using System.Buffers.Binary;

namespace H.Core;

public enum ActionCode : byte { Toggle=1, Next, Previous, Stop, PauseQueue, ResumeQueue }

public static class Bus
{
    const string Key = @"HKEY_CURRENT_USER\Software\HSuite";
    internal static string Name => "HSuite.Hub.v2."+WindowsIdentity.GetCurrent().User!.Value;
    public static bool Enabled => Registry.GetValue(Key, "Connect", 0) is 1;
    public static void SetEnabled(bool value)=>Registry.SetValue(Key,"Connect",value ? 1:0);
    public static bool Violet => Registry.GetValue(Key, "Violet", 0) is 1;
    public static void SetViolet(bool value) => Registry.SetValue(Key, "Violet", value ? 1 : 0);
    public static bool Valid(bool music, byte code) => music ? code is >=1 and <=4 : code is 5 or 6;
    internal static readonly string[] Ids={"center","traffic","music-player","download-manager","todo","focus","notes","storage","drop","clipboard","gallery","remote","calendar"};
    static NamedPipeClientStream Open()=>new(".",Name,PipeDirection.InOut,
        PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Identification);

    public static Task<bool> Send(ActionCode code)=>Exchange(2,(byte)code,0,CancellationToken.None);
    public static Task<bool> Report(string id,int value,CancellationToken stop=default)
    {
        int index=Array.IndexOf(Ids,id);
        return index<0?Task.FromResult(false):Exchange(1,(byte)index,value,stop);
    }

    // Fixed six-byte frames. No arbitrary paths, command strings or program names.
    static async Task<bool> Exchange(byte kind,byte id,int value,CancellationToken stop)
    {
        if(!Enabled)return false;
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(3500);
            using var pipe=Open();
            await pipe.ConnectAsync(850,timeout.Token).ConfigureAwait(false);
            byte[] frame={kind,id,0,0,0,0};
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(2),value);
            await pipe.WriteAsync(frame.AsMemory(),timeout.Token).ConfigureAwait(false);
            await pipe.ReadExactlyAsync(frame.AsMemory(0,1),timeout.Token).ConfigureAwait(false);
            return frame[0]==1;
        }catch(Exception e) when(e is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException){return false;}
    }

    // Clients initiate all connections. Await continuations return to the WPF caller.
    public static async Task Listen(bool music,Func<ActionCode,bool> execute,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try{
                if(!Enabled){await Task.Delay(1500,stop);continue;}
                using var pipe=Open();
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(16000);
                await pipe.ConnectAsync(900,deadline.Token);
                byte[] frame={3,(byte)(music?2:3),0,0,0,0};
                await pipe.WriteAsync(frame.AsMemory(),deadline.Token);
                await pipe.ReadExactlyAsync(frame.AsMemory(0,1),deadline.Token);
                if(frame[0]==0)continue;
                bool ok=Enabled && !stop.IsCancellationRequested && Valid(music,frame[0]) && execute((ActionCode)frame[0]);
                frame[0]=(byte)(ok?1:0);
                await pipe.WriteAsync(frame.AsMemory(0,1),deadline.Token);
                // Keep the connection alive until the central service reads the acknowledgement.
                await pipe.ReadExactlyAsync(frame.AsMemory(0,1),deadline.Token);
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){return;}
            catch(Exception e){
                System.Diagnostics.Debug.WriteLine(e.GetType().Name);
                try{await Task.Delay(1300,stop);}catch(OperationCanceledException){return;}
            }
        }
    }
}
