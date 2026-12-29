using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ChessKit;

// An isolated game session: analysis, cached ponder lines and strength options
// must never cross from the analysis engine to the opponent or vice versa.
internal sealed class PracticeEngine : IDisposable
{
    private static readonly ChildProcessJob Jobs = ChildProcessJob.Create();
    private readonly Process process=null!;
    private readonly RemoteEngineClient? remote;
    private IDisposable? cpuJob;
    internal bool IsRemote=>remote!=null;
    internal (int Min,int Max)? ThreadRange,HashRange;
    private readonly SemaphoreSlim gate = new(1,1);
    private bool disposed, multi;
    internal bool IsStockfish => Name.StartsWith("Stockfish ",StringComparison.OrdinalIgnoreCase);
    internal int? LastTarget { get; private set; }
    internal int MinElo { get; private set; }
    internal int MaxElo { get; private set; }
    internal int DefaultElo { get; private set; }
    internal string Name { get; private set; } = "Local engine";
    internal record Variation(int Depth,int? Cp,int? Mate,string[] Line)
    {
        public double Chance => Mate is int m ? (m>0?100:0) : ReviewScoring.WinPercent(Cp!.Value/100d);
    }
    internal record struct Answer(string Move, int? Cp, int? Mate, Variation[] Lines);

    private PracticeEngine(string path)
    {
        process=Process.Start(new ProcessStartInfo(path){
            WorkingDirectory=Path.GetDirectoryName(path)!, CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardInput=true,RedirectStandardOutput=true
        }) ?? throw new IOException("Cannot start the local engine.");
        Jobs.TryAssign(process);
        process.StandardInput.AutoFlush=true;
    }

    private void Send(string command) => process.StandardInput.WriteLine(command);
    internal static string CloudName(string id)=>"Cloud / "+(id switch {
        "stockfish"=>"Stockfish","humanuci"=>"Human Engine","lc0"=>"Leela Chess Zero",_=>id});
    private PracticeEngine(RemoteEngineClient client)
    {
        remote=client;
        Name=CloudName(client.EngineName);
    }

    internal static Task<PracticeEngine> StartMatch(string path,CancellationToken cancel,OpponentLimits limits)
    {
        cancel.ThrowIfCancellationRequested();
        if(!path.StartsWith(RemoteEngineClient.RemoteEnginePathPrefix,StringComparison.OrdinalIgnoreCase))
            return OpenLocal(path,cancel,limits);
        var client=RemoteEngineClient.TryCreate(path)??throw new InvalidOperationException("Cloud engines disabled.");
        if(client.EngineName is not ("stockfish" or "humanuci"))
        {
            client.Dispose();
            throw new NotSupportedException("Engine not supported in cloud practice.");
        }
        return OpenCloud(client,cancel);
    }

    private static async Task<PracticeEngine> OpenCloud(RemoteEngineClient client,CancellationToken cancel)
    {
        try
        {
            bool ok=await client.PingAsync(cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if(!ok)throw new IOException("Cloud engine did not respond.");
            var range=client.PracticeRange.GetValueOrDefault();
            return new PracticeEngine(client){MinElo=range.Min,MaxElo=range.Max,DefaultElo=range.Default};
        }
        catch { client.Dispose(); throw; }
    }
    private async Task<string> Read(CancellationToken token) =>
        await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false) ?? throw new IOException("Engine exited.");

    internal static Task<PracticeEngine> Start(string path,CancellationToken cancel)=>OpenLocal(path,cancel,null);

    private static async Task<PracticeEngine> OpenLocal(string path,CancellationToken cancel,OpponentLimits? settings)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var e=new PracticeEngine(path);
        try
        {
            if(settings is {CpuShare:<100} match)
                e.cpuJob=PerformanceBudget.Attach(e.process,match.CpuShare);
            e.Send("uci");
            e.Name=Path.GetFileNameWithoutExtension(path);
            bool limitSupported=false;
            var options=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            while(true)
            {
                string line=await e.Read(limit.Token).ConfigureAwait(false);
                if (line=="uciok") break;
                if (line.StartsWith("id name ")&&line[8..].Trim().Length>0)e.Name=line[8..].Trim();
                var spin=Regex.Match(line,@"^option name (Hash|Threads|MultiPV|Move Overhead) type spin .*min (\d+) max (\d+)",RegexOptions.IgnoreCase);
                if(spin.Success&&int.TryParse(spin.Groups[2].Value,out int min)&&int.TryParse(spin.Groups[3].Value,out int max)&&max>=min)
                {
                    string key=spin.Groups[1].Value.ToLowerInvariant();
                    if(key is "threads" or "hash")
                    {
                        min=Math.Max(1,min);
                        max=Math.Min(max,key=="threads"?OpponentLimits.MaxThreads:1024);
                        if(max<min)throw new NotSupportedException($"Unsupported {key} range.");
                        if(key=="threads")e.ThreadRange=(min,max);else e.HashRange=(min,max);
                    }
                    options[key]=Math.Clamp(key switch {
                        "threads"=>settings?.Threads??1,"hash"=>settings?.Hash??32,"move overhead"=>80,_=>1
                    },min,max);
                }
                if (line.StartsWith("option name UCI_LimitStrength type check",StringComparison.OrdinalIgnoreCase)) limitSupported=true;
                var m=Regex.Match(line,@"^option name UCI_Elo type spin .*min (\d+) max (\d+)",RegexOptions.IgnoreCase);
                if (m.Success) { e.MinElo=int.Parse(m.Groups[1].Value); e.MaxElo=int.Parse(m.Groups[2].Value); }
            }
            if (!limitSupported || e.MinElo<=0 || e.MaxElo<=e.MinElo) e.MinElo=e.MaxElo=0;
            foreach(var name in new[]{"Threads","Hash"})
                if(options.TryGetValue(name,out int value))e.Send($"setoption name {name} value {value}");
            if(e.IsStockfish && options.TryGetValue("Move Overhead",out int reserve))
                e.Send($"setoption name Move Overhead value {reserve}");
            e.multi=options.ContainsKey("MultiPV");
            e.Send("isready");
            while(await e.Read(limit.Token).ConfigureAwait(false)!="readyok") {}
            return e;
        }
        catch { e.Dispose(); throw; }
    }

    internal async Task<Answer> Search(string position,string go,int elo,bool newGame,CancellationToken token,int variants=1)
    {
        if (position.IndexOfAny(['\r','\n'])>=0 || go.IndexOfAny(['\r','\n'])>=0)
            throw new ArgumentException("Expected a single UCI command.");
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (elo!=0 && (elo<MinElo || elo>MaxElo)) throw new ArgumentOutOfRangeException(nameof(elo));
            ObjectDisposedException.ThrowIf(disposed,this);
            if(remote!=null)
            {
                if(FreeTierServerState.IsInCooldown)throw new IOException("Free move cooldown");
                var answer=await remote.AnalyzeAsync(position,120,8,1,1,16,false,token,uciElo:elo>0?elo:null).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(!answer.Success||string.IsNullOrEmpty(answer.BestMove))
                {
                    if(answer.Error?.StartsWith("[remote:license]")==true)
                        throw new UnauthorizedAccessException("Engine license required");
                    throw new IOException(answer.Error??"Cloud engine unavailable");
                }
                LastTarget=elo;
                var line=answer.Variations.FirstOrDefault();
                return new(answer.BestMove,line is {ScoreType:"cp"}?(int)Math.Round(line.Score*100):null,line?.MateIn,[]);
            }
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            if (variants is <1 or >2)throw new ArgumentOutOfRangeException(nameof(variants));
            if(multi)Send($"setoption name MultiPV value {variants}");
            else if(variants!=1)throw new NotSupportedException("This engine does not provide MultiPV.");
            if (MaxElo>0)
            {
                Send("setoption name UCI_LimitStrength value "+(elo==0?"false":"true"));
                if (elo!=0) Send($"setoption name UCI_Elo value {elo}");
            }
            // A draw evaluation or an earlier, stronger setting should not seed
            // the next limited search. Keep normal same-strength game history.
            if (newGame || LastTarget!=elo) Send("ucinewgame");
            Send("isready");
            while(true)
            {
                var reply=await Read(timeout.Token).ConfigureAwait(false);
                if(reply=="readyok")break;
                if(elo!=0 && reply.Contains("UCI_",StringComparison.OrdinalIgnoreCase) &&
                    (reply.Contains("No such option",StringComparison.OrdinalIgnoreCase) ||
                     reply.Contains("invalid",StringComparison.OrdinalIgnoreCase) ||
                     reply.Contains("out of range",StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("The engine rejected the Elo limit.");
            }
            token.ThrowIfCancellationRequested();
            Send("position fen "+position);
            LastTarget=elo;
            Send("go "+go);
            // Drain through bestmove before a takeback, pause or replacement
            // search can use this stream. Cancellation must not steal a reply.
            using var stop=token.Register(()=>{try{Send("stop");}catch(Exception){}});
            int? cp=null,mate=null;
            var results=new Variation?[variants];
            while(true)
            {
                string line=await Read(timeout.Token).ConfigureAwait(false);
                if (line.StartsWith("bestmove "))
                {
                    token.ThrowIfCancellationRequested();
                    return new(line.Split(' ')[1],cp,mate,results.OfType<Variation>().ToArray());
                }
                if (!line.Contains(" score ") || line.Contains("bound")) continue;
                var m=Regex.Match(line,@" score (cp|mate) (-?\d+)");
                if (m.Success && int.TryParse(m.Groups[2].Value,out int score))
                {
                    var fields=Regex.Match(line,@"^info depth (\d+) .*?multipv (\d+) .*? pv (.+)$");
                    int rank=fields.Success?int.Parse(fields.Groups[2].Value):1;
                    int? points=m.Groups[1].Value=="cp"?score:null;
                    int? forced=points==null?score:null;
                    if(rank==1){cp=points;mate=forced;}
                    if(variants>1&&fields.Success&&rank>=1&&rank<=variants)
                        results[rank-1]=new(int.Parse(fields.Groups[1].Value),points,forced,
                            fields.Groups[3].Value.Split(' ',StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray());
                }
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch when(remote==null) { Dispose(); throw; }
        finally {gate.Release();}
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        if(remote!=null){remote.Dispose();return;}
        try { if(!process.HasExited) process.Kill(); } catch(InvalidOperationException) {}
        process.Dispose();
        cpuJob?.Dispose();
    }
}
