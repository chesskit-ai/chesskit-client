using System.Text;
using System.Text.RegularExpressions;

namespace ChessKit;

// The strength belongs to the player, never to the engine reviewing the PGN.
internal sealed record EngineSeat(string Mode, int Target=0, int Reported=0)
{
    internal static readonly EngineSeat Unknown = new("Unknown");
    internal static EngineSeat? Read(Dictionary<string,string> tags,bool white)
    {
        string side=white?"White":"Black";
        string name=tags.GetValueOrDefault(side,"");
        string type=tags.GetValueOrDefault(side+"Type","");
        if(type.Equals("human",StringComparison.OrdinalIgnoreCase))return null;
        bool engine=type.Equals("program",StringComparison.OrdinalIgnoreCase)||
            type.Equals("engine",StringComparison.OrdinalIgnoreCase)||
            Regex.IsMatch(name,@"^(?:stockfish|lc0|leela chess zero|komodo|houdini|ethereal|rybka|fritz|berserk|humanuci(?:engine)?|maia)(?:\b|\d)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)||
            tags.GetValueOrDefault("Event")=="ChessKit Local Match" && name!="You";
        if(!engine)return null;
        var mode=tags.GetValueOrDefault("ChessKit"+side+"Strength");
        if(mode is "Full" or "Mixed" or "Unused")return new(mode);
        if(int.TryParse(mode,out var target)&&target is >0 and <10000)return new("Target",target);
        return int.TryParse(tags.GetValueOrDefault(side+"Elo"),out int rating)&&rating is >0 and <10000
            ? new("Reported",0,rating) : Unknown;
    }

    internal void Write(StringBuilder output,bool white)
    {
        string side=white?"White":"Black";
        output.AppendLine($"[{side}Type \"program\"]");
        if(Reported>0) output.AppendLine($"[{side}Elo \"{Reported}\"]");
        if(Mode is "Target" or "Full" or "Mixed" or "Unused")
            output.AppendLine($"[ChessKit{side}Strength \"{(Target>0?Target.ToString():Mode)}\"]");
    }

    // CCRL Blitz, 25 Dec 2026, standard 64-bit single CPU entries.
    // Avoid matching derivatives, development snapshots or e.g. 17.1 as 17.
    internal static int? Reference(string name)=>name.Trim().ToLowerInvariant() switch
    {
        "stockfish 19"=>3793, "stockfish 18"=>3774, "stockfish 17.1"=>3772,
        "stockfish 17"=>3777, "stockfish 16"=>3762, _=>null
    };

    internal bool NeedsProxy(string name)=>Mode=="Unknown"&&Reference(name)==null||
        Mode=="Full"&&Reference(name)==null;
    internal string Label(string name,PlayerStrength.Estimate? proxy=null)
    {
        if(Mode=="Target")return $"UCI target  {Target} Elo";
        if(Mode=="Mixed")return "Engine   /   Strength changed";
        if(Mode=="Unused")return "Engine   /   No moves played";
        if(Reported>0)return $"PGN engine rating   /   {Reported} Elo";
        if(Reference(name) is int elo)
            return (Mode=="Full"?"Full":"Limit unknown")+$"   /   {elo} CCRL Blitz ref.";
        return proxy==null?"Engine   /   Elo inconclusive":$"Human proxy   /   {proxy.Low}-{proxy.High} only";
    }
}
