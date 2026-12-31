using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace H.Core;

// Local-only, same-Windows-account manifest bridge. No arbitrary path requests,
// no network listener, no URL/cookie/header data. The Center requests the snapshot
// only after the desktop user explicitly enables download sharing for a session.
public sealed record ManagedDownloadEntry(string Name,long Size,string LocalPath,long LastWriteUtcTicks=0);

public sealed class ManagedDownloadPipe : IDisposable
{
    public const int MaxEntries=48;
    public const int MaxName=180;
    public const long MaxFile=256L*1024*1024;
    const int MaxManifest=512*1024;
    static readonly byte[] Request=Encoding.ASCII.GetBytes("HSUITE_COMPLETED_FILES_1");
    static string DefaultName=>"HSuite.Completed.v1."+WindowsIdentity.GetCurrent().User!.Value;
    static string PlaylistName=> "HSuite.Playlist.v1."+WindowsIdentity.GetCurrent().User!.Value;
    readonly string name;
    readonly CancellationTokenSource stop=new();
    readonly Task loop;
    readonly Func<bool> enabled;

    public ManagedDownloadPipe(Func<CancellationToken,Task<ManagedDownloadEntry[]>> snapshot)
        :this(snapshot,DefaultName,()=>Bus.Enabled){}

    public static ManagedDownloadPipe PublishPlaylist(Func<CancellationToken,Task<ManagedDownloadEntry[]>> snapshot)
        =>new(snapshot,PlaylistName,()=>Bus.Enabled);

    public static Task<ManagedDownloadEntry[]?> ReadPlaylistAsync(CancellationToken cancellation)
        =>ReadCore(cancellation,"Studio."+PlaylistName,()=>Bus.Enabled);

    ManagedDownloadPipe(Func<CancellationToken,Task<ManagedDownloadEntry[]>> snapshot,string name,Func<bool> enabled)
    {
        this.name=name;this.enabled=enabled;
        loop=Task.Run(()=>Serve(snapshot));
    }

    public static bool ValidName(string? name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=MaxName&&
        name is not ("." or "..")&&!name.Any(char.IsControl)&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0&&
        name.IndexOfAny(new[]{'/', '\\', ':'})<0&&name==name.TrimEnd(' ','.');

    public static bool ValidEntry(ManagedDownloadEntry? e)=>e!=null&&ValidName(e.Name)&&e.Size>0&&e.Size<=MaxFile&&
        !string.IsNullOrWhiteSpace(e.LocalPath)&&e.LocalPath.Length<=1024&&Path.IsPathFullyQualified(e.LocalPath)&&
        !e.LocalPath.StartsWith(@"\\",StringComparison.Ordinal)&&Path.GetFileName(e.LocalPath).Equals(e.Name,StringComparison.Ordinal);

    public static ManagedDownloadEntry[] Clean(IEnumerable<ManagedDownloadEntry> source)=>
        source.Where(ValidEntry).DistinctBy(e=>e.LocalPath,StringComparer.OrdinalIgnoreCase).Take(MaxEntries).ToArray();

    async Task Serve(Func<CancellationToken,Task<ManagedDownloadEntry[]>> snapshot)
    {
        while(!stop.IsCancellationRequested)
        {
            try{
                if(!enabled()){await Task.Delay(500,stop.Token);continue;}
                using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly|PipeOptions.FirstPipeInstance);
                await server.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(3000);
                byte[] request=new byte[Request.Length];
                await server.ReadExactlyAsync(request,deadline.Token).ConfigureAwait(false);
                if(!request.AsSpan().SequenceEqual(Request)||!enabled())continue;
                byte[] json=JsonSerializer.SerializeToUtf8Bytes(Clean(await snapshot(deadline.Token).ConfigureAwait(false)));
                if(json.Length>MaxManifest)continue;
                byte[] length=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(length,json.Length);
                await server.WriteAsync(length,deadline.Token).ConfigureAwait(false);
                await server.WriteAsync(json,deadline.Token).ConfigureAwait(false);
                await server.FlushAsync(deadline.Token).ConfigureAwait(false);
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
            catch(Exception e) when(e is IOException or OperationCanceledException or UnauthorizedAccessException or InvalidOperationException or JsonException or ArgumentException or NotSupportedException)
            {
                try{await Task.Delay(200,stop.Token).ConfigureAwait(false);}catch(OperationCanceledException){break;}
            }
        }
    }

    public static Task<ManagedDownloadEntry[]?> ReadAsync(CancellationToken cancellation=default)=>
        ReadCore(cancellation,"Studio."+DefaultName,()=>Bus.Enabled);

    internal static ManagedDownloadPipe Relay(bool music)
    {
        string source=music?PlaylistName:DefaultName;
        return new(async token=>await ReadCore(token,source,()=>Bus.Enabled).ConfigureAwait(false)
            ?? throw new IOException("Publisher unavailable"),"Studio."+source,()=>Bus.Enabled);
    }

    static async Task<ManagedDownloadEntry[]?> ReadCore(CancellationToken cancellation,string name,Func<bool> enabled)
    {
        if(!enabled())return null;
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(name.StartsWith("Studio.")?5000:2500);
            using var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(1600,timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(Request,timeout.Token).ConfigureAwait(false);
            byte[] header=new byte[4];
            await pipe.ReadExactlyAsync(header,timeout.Token).ConfigureAwait(false);
            int size=BinaryPrimitives.ReadInt32LittleEndian(header);
            if(size<2||size>MaxManifest)return null;
            byte[] json=new byte[size];
            await pipe.ReadExactlyAsync(json,timeout.Token).ConfigureAwait(false);
            var rows=JsonSerializer.Deserialize<ManagedDownloadEntry[]>(json);
            if(rows==null||rows.Length>MaxEntries)return null;
            return Clean(rows);
        }catch(Exception e) when(e is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException){return null;}
    }

    // Synthetic isolated-pipe smoke; never uses registry settings or live downloads.
    public static async Task ExerciseSyntheticAsync()
    {
        var name="HSuite.Completed.QA."+Guid.NewGuid().ToString("N");
        var fixture=new ManagedDownloadEntry("fixture.bin",123,Path.Combine(Path.GetTempPath(),"fixture.bin"));
        var invalid=new ManagedDownloadEntry("../invalid.bin",5,@"C:\unrelated");
        using var server=new ManagedDownloadPipe(_=>Task.FromResult(new[]{fixture,invalid,fixture}),name,()=>true);
        using var relay=new ManagedDownloadPipe(async token=>await ReadCore(token,name,()=>true)??[], "Studio."+name,()=>true);
        var rows=await ReadCore(CancellationToken.None,"Studio."+name,()=>true);
        if(rows==null||rows.Length!=1||rows[0]!=fixture)
            throw new IOException("Synthetic completed-download manifest mismatch.");
        if(await ReadCore(CancellationToken.None,name,()=>false)!=null)
            throw new IOException("Inactive completed-download manifest was readable.");
    }

    public void Dispose()
    {
        stop.Cancel();
        _=loop.ContinueWith(_=>stop.Dispose(),TaskScheduler.Default);
    }
}