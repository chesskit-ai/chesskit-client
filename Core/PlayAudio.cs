using System.Runtime.InteropServices;
using System.Text;

namespace ChessKit;

internal enum PlayCue { Move, Capture, Check, Finish, Queued, Cancel, Overlay, Study, Ready, Alert }

internal static class PlayAudio
{
    internal static AppSettings Options { get; private set; } = new();
    internal static event Action? Changed;
    internal static void Apply(AppSettings options)
    {
        options.PremoveMode=Math.Clamp(options.PremoveMode,0,2);
        options.PremoveCost=Math.Clamp(options.PremoveCost,0,2);
        options.PremoveCount=Math.Clamp(options.PremoveCount,options.PremoveMode==2?2:1,8);
        options.MatchSound=Math.Clamp(options.MatchSound,0,3);
        options.StudySound=Math.Clamp(options.StudySound,0,3);
        options.OverlaySound=Math.Clamp(options.OverlaySound,0,3);
        options.QueueSound=Math.Clamp(options.QueueSound,0,3);
        options.FlagSound=Math.Clamp(options.FlagSound,0,3);
        options.PremovePromotion=Math.Clamp(options.PremovePromotion,0,3);
        options.FlagSeconds=Math.Clamp(options.FlagSeconds,1,120);
        options.SoundLevel=Math.Clamp(options.SoundLevel,0,100);
        lock(Gate)
        {
            Options=options;
            pending=null;
            if(!options.SoundsEnabled || options.OverlaySound==0 || options.SoundLevel==0)
                overlay=null;
        }
        Changed?.Invoke();
    }

    private static readonly object Gate = new();
    private sealed record Note(PlayCue Cue,int Voice,int Level,nint Window,long At);
    private sealed record OverlayEvent(string Placement,nint Window,long At);
    private static OverlayEvent? overlay;
    private static Note? pending;
    private static bool playing;
    private static int Voice(PlayCue cue)
    {
        var o = Options;
        if (!o.SoundsEnabled || o.SoundLevel <= 0) return 0;
        return cue switch {
            PlayCue.Queued or PlayCue.Cancel => o.QueueSound,
            PlayCue.Alert => o.FlagSound, PlayCue.Overlay => o.OverlaySound,
            PlayCue.Study or PlayCue.Ready => o.StudySound, _ => o.MatchSound
        };
    }

    // Only a confirmed forward move can arm a sound. Depth updates, surface
    // restores and the first result on attaching to a board are silent.
    internal static void ArmOverlay(string? placement,nint window)
    {
        lock(Gate)
        {
            overlay=Voice(PlayCue.Overlay)!=0 && !string.IsNullOrEmpty(placement) &&
                window!=0 && window==WindowTracker.GetForegroundWindow()
                ? new(placement,window,Environment.TickCount64) : null;
        }
    }
    internal static void OverlayShown(string fen,nint window)
    {
        lock(Gate)
        {
            if(overlay is not { } expected)return;
            overlay=null;
            int end=fen.IndexOf(' ');
            if(expected.Window!=window || Environment.TickCount64-expected.At>1500 ||
                !fen.AsSpan(0,end<0?fen.Length:end).SequenceEqual(expected.Placement.AsSpan()))
                return;
        }
        Schedule(PlayCue.Overlay,window);
    }
    internal static void InWindow(Control owner,PlayCue cue)
    {
        if(Voice(cue)==0 || !owner.Visible || owner.TopLevelControl is not Form { IsHandleCreated:true } form ||
           form.WindowState==FormWindowState.Minimized || form.Disposing || form.IsDisposed)return;
        Schedule(cue,form.Handle);
    }
    internal static void Preview(PlayCue cue)=>Schedule(cue,0);

    private static void Schedule(PlayCue cue,nint window)
    {
        lock (Gate)
        {
            int voice=Voice(cue);
            if(voice==0 || (window!=0 && window!=WindowTracker.GetForegroundWindow()))return;
            // Never play a backlog of move sounds after a burst of activity.
            if(playing && cue is not (PlayCue.Alert or PlayCue.Finish))return;
            pending=new(cue,voice,Options.SoundLevel,window,Environment.TickCount64);
            if (playing) return;
            playing = true;
        }
        _ = Task.Run(Drain);
    }

    // Synchronous playback on the audio worker keeps the buffer pinned.
    // SND_NODEFAULT prevents a Windows notification sound on failure.
    [DllImport("winmm.dll",EntryPoint="PlaySoundW",ExactSpelling=true)]
    private static extern bool PlaySound(byte[] data,nint module,uint flags);
    private static void Drain()
    {
        while (true)
        {
            Note note;
            lock (Gate)
            {
                if (pending == null)
                {
                    playing = false;
                    return;
                }
                note = pending;
                pending = null;
            }
            try
            {
                var data=Render(note.Cue,note.Voice,note.Level);
                if(Voice(note.Cue)!=note.Voice || Options.SoundLevel!=note.Level ||
                    (note.Window!=0 && note.Window!=WindowTracker.GetForegroundWindow()) ||
                    Environment.TickCount64-note.At>300)continue;
                const uint memory=4,noDefault=2;
                bool ok=PlaySound(data,0,memory|noDefault);
                ArrowTimeline.Log("AUDIO_CUE",reason:note.Cue.ToString(),stage:note.Window==0?"preview":"event",
                    extra:$"voice={note.Voice} level={note.Level} played={ok}");
            }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
        }
    }

    // Original, non-musical contact sounds. A short noise burst excites two
    // decaying resonances; the alert has a second attack for audibility.
    internal static byte[] Render(PlayCue cue,int voice,int volume)
    {
        const int rate=44100;
        var (hz,ms) = cue switch {
            PlayCue.Move => (216,88), PlayCue.Capture => (175,123),
            PlayCue.Check => (286,138), PlayCue.Finish => (205,235),
            PlayCue.Queued => (244,56), PlayCue.Cancel => (190,66),
            PlayCue.Overlay => (224,55), PlayCue.Study => (215,83),
            PlayCue.Ready => (252,165), _ => (352,275)
        };
        int n = ms*rate/1000;
        using var buffer = new MemoryStream(44+2*n);
        using var file = new BinaryWriter(buffer,Encoding.ASCII,true);
        file.Write("RIFF"u8); file.Write(36+n*2); file.Write("WAVEfmt "u8);
        file.Write(16); file.Write((short)1); file.Write((short)1); file.Write(rate);
        file.Write(rate*2); file.Write((short)2); file.Write((short)16);
        file.Write("data"u8); file.Write(2*n);
        var random = new Random(307+(int)cue);
        double gain = Math.Pow(Math.Clamp(volume,0,100)/100d,1.35) * (cue switch {
            PlayCue.Overlay or PlayCue.Queued or PlayCue.Cancel => .43,
            PlayCue.Alert => .78, _ => .64
        });
        double noise=0;
        for(int i=0;i<n;i++)
        {
            double t = (double)i/rate;
            if (cue==PlayCue.Alert && t>=.14)t-=.14;
            double f = hz*(voice==2?1.12:voice==3?.86:1);
            double p = Math.Tau*f*t;
            double env = Math.Min(1,t*410)*Math.Min(1,(n-i)/260d);
            if(cue==PlayCue.Alert)env*=Math.Clamp((.13-t)*160,0,1);
            noise=.86*noise+.14*(random.NextDouble()*2-1);
            double sample = voice switch {
                1 => .47*Math.Sin(p)*Math.Exp(-68*t)+.23*Math.Sin(p*2.14)*Math.Exp(-116*t)
                    +noise*.57*Math.Exp(-152*t),
                2 => (.48*Math.Sin(p)+.12*Math.Sin(2.23*p)*Math.Exp(-37*t))*Math.Exp(-42*t),
                _ => (.52*Math.Sin(p+1.9*(1-Math.Exp(-95*t)))+.09*Math.Sin(p*1.52))*Math.Exp(-55*t)
            };
            file.Write((short)(31000*gain*env*Math.Tanh(sample)));
        }
        return buffer.ToArray();
    }
}
