namespace ChessKit;

public sealed partial class SettingsToolbarForm
{
    private static string[] Speaker => ["M11 5 6 9H3v6h3l5 4Z","M15 9a4 4 0 0 1 0 6","M18 5a9 9 0 0 1 0 14"];
    private static readonly string[] Voices = ["Off","Oak","Glass","Pulse"];
    private static void CopyPlaySettings(AppSettings p,AppSettings dest)
    {
        dest.SoundsEnabled=p.SoundsEnabled;
        dest.SoundLevel=p.SoundLevel;
        dest.MatchSound=p.MatchSound;
        dest.FlagSound=p.FlagSound;
        dest.QueueSound=p.QueueSound;
        dest.OverlaySound=p.OverlaySound;
        dest.StudySound=p.StudySound;
        dest.FlagSeconds=p.FlagSeconds;
        dest.PremoveCount=p.PremoveCount;
        dest.PremoveMode=p.PremoveMode;
        dest.PremoveCost=p.PremoveCost;
        dest.PremovePromotion=p.PremovePromotion;
        dest.PremoveRightClick=p.PremoveRightClick;
        dest.PremoveMarks=p.PremoveMarks;
        dest.PremoveCapturesOnly=p.PremoveCapturesOnly;
    }

    private bool PlaySlider(SettingRow row,float pos)
    {
        int value = row.Min+(int)Math.Round(pos*(row.Max-row.Min));
        if(row.Key is "AppCpu" or "DxgiRate")
        {
            if(row.Key=="AppCpu") PerformanceBudget.SetCpu(value);
            else PerformanceBudget.Capture=value;
            _engineSettingsDirty=true;
            Invalidate();
            return true;
        }
        var p=PlayAudio.Options;
        switch (row.Key)
        {
            case "Volume": p.SoundLevel=value;break;
            case "FlagAt": p.FlagSeconds=value;break;
            case "QueueLimit": p.PremoveCount=value;break;
            default:return false;
        }
        PlayAudio.Apply(p);
        _engineSettingsDirty=true;
        Invalidate();
        return true;
    }

    private bool HandlePlayChoice(string key,int value)
    {
        var p=PlayAudio.Options;
        PlayCue? preview=null;
        switch (key)
        {
            case "Play:mode":
                if(value==2 && p.PremoveCount<2)p.PremoveCount=3;
                p.PremoveMode=value;break;
            case "Play:clock": p.PremoveCost=value;break;
            case "Play:piece": p.PremovePromotion=value;break;
            case "Play:mark": p.PremoveMarks=!p.PremoveMarks;break;
            case "Play:right": p.PremoveRightClick=!p.PremoveRightClick;break;
            case "Play:capture": p.PremoveCapturesOnly=!p.PremoveCapturesOnly;break;
            case "Sound:mute": p.SoundsEnabled=!p.SoundsEnabled;break;
            case "Sound:match": p.MatchSound=value;preview=PlayCue.Move;break;
            case "Sound:study": p.StudySound=value;preview=PlayCue.Study;break;
            case "Sound:overlay": p.OverlaySound=value;preview=PlayCue.Overlay;break;
            case "Sound:queue": p.QueueSound=value;preview=PlayCue.Queued;break;
            case "Sound:alert": p.FlagSound=value;preview=PlayCue.Alert;break;
            case "Sound:listen": case "Sound:sample":
                if(!p.SoundsEnabled||p.SoundLevel==0)ShowTransientStatus("Sound is muted",2000);
                else if((key=="Sound:sample"?p.FlagSound:p.MatchSound)==0)ShowTransientStatus("This sound is off",2000);
                else PlayAudio.Preview(key=="Sound:sample"?PlayCue.Alert:PlayCue.Move);
                return true;
            default: return false;
        }
        PlayAudio.Apply(p);
        if (!SaveAppSettings()) ShowTransientStatus("Settings could not be saved",3000);
        if(preview.HasValue)PlayAudio.Preview(preview.Value);
        Invalidate();
        return true;
    }
}
