using Microsoft.Win32;
using System.IO.Pipes;
using System.Security.Principal;
namespace H.Core;

public enum ActionCode : byte { Toggle=1, Next, Previous, Stop, PauseQueue, ResumeQueue }
public static class Bus
{
    const string Key = @"HKEY_CURRENT_USER\Software\TrafficWatch";
    public static bool Enabled => Registry.GetValue(Key, "CompanionStatus", 0) is 1;
    public static bool Violet => Registry.GetValue(Key, "Violet", 0) is 1;
    public static void SetViolet(bool value) => Registry.SetValue(Key, "Violet", value ? 1 : 0);
    static string Name(bool music) => music ? "HSuite.Media.v1" : "HSuite.Queue.v1";
    public static bool Valid(bool music, byte code) => music ? code is >=1 and <=4 : code is 5 or 6;

    public static async Task<bool> Send(ActionCode code)
    {
        if (!Enabled) return false;
        using var limit = new CancellationTokenSource(2500);
        using var pipe = new NamedPipeClientStream(".", Name((byte)code<=4), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try {
            await pipe.ConnectAsync(1000,limit.Token);
            var msg = new byte[]{(byte)code};
            await pipe.WriteAsync(msg.AsMemory(),limit.Token);
            return await pipe.ReadAsync(msg.AsMemory(),limit.Token)==1 && msg[0]==1;
        } catch(Exception e) when(e is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    public static async Task Listen(bool music,Func<ActionCode,bool> execute,CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try {
                using var server = new NamedPipeServerStream(Name(music),PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stop);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(2000);
                var b = new byte[1];
                bool ok = await server.ReadAsync(b.AsMemory(),limit.Token)==1 && Enabled &&
                    Valid(music,b[0]) && execute((ActionCode)b[0]);
                b[0] = (byte)(ok?1:0);
                await server.WriteAsync(b.AsMemory(),limit.Token);
            } catch(Exception e) { System.Diagnostics.Debug.WriteLine(e.GetType().Name); }
            if (!stop.IsCancellationRequested) await Task.Delay(250);
        }
    }
}