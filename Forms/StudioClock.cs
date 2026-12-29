namespace ChessKit;

// Move numbers are per player, starting at one even in a game from a FEN.
// Stages follow FIDE C.02, electronic clocks, 3.3.1.
internal sealed record StudioClock(string Group,string Label,int Seconds,int Increment,
    int After40=0,int After60=0,int IncrementStart=1)
{
    internal int Initial=>Seconds==0?Increment:Seconds;
    internal int Inc(int move)=>move>=IncrementStart?Increment:0;
    internal int Extra(int move)=>Inc(move)+(move==40?After40:move==60?After60:0);
    internal int ToGo(int move)=>After40>0&&move<=40?41-move:After60>0&&move<=60?61-move:0;
    internal string Tag
    {
        get
        {
            string Stage(int s,int n)=>s+(Inc(n)>0||After40==0?"+"+Inc(n):"");
            if(Initial==0)return "-";
            if(After40==0)return Stage(Seconds,1);
            return "40/"+Stage(Seconds,1)+":"+(After60==0?Stage(After40,41):
                "20/"+Stage(After40,41)+":"+Stage(After60,61));
        }
    }
    internal string Detail => After40==0 ? (Initial==0?"Untimed":Seconds==0?$"{Increment}s to start   /   +{Increment}s per move":$"{Seconds/60}:{Seconds%60:00} per side   /   +{Increment}s per move") :
        $"40 moves in {Seconds/60} min, then "+(After60>0?$"20 in {After40/60}, then {After60/60} min":$"{After40/60} min")+
        (Increment>0?$". +{Increment}s from move {IncrementStart}.":". No increment.");
    internal static string Name(int seconds,int add)=>
        (seconds%60==0?(seconds/60).ToString():$"{seconds/60}:{seconds%60:00}")+"+"+add;
    internal static StudioClock Custom(int seconds,int add)=>new("Custom",Name(seconds,add),seconds,add);
    internal static readonly StudioClock[] All=Build();
    // Keep previously saved sudden-death keys (e.g. "3 min") readable.
    internal string MenuKey=>After40!=0||Increment!=0?Label:
        Seconds%60==0?$"{Seconds/60} min":$"{Seconds} sec";
    internal static IEnumerable<StudioClock> MatchClocks=>All.Where(c=>c.Initial<=BuildLimits.MatchMaxSeconds &&
        (BuildLimits.MatchMaxSeconds==int.MaxValue || c.Increment==0 && c.After40==0));
    internal static StudioClock? Match(string key)=>MatchClocks.FirstOrDefault(c=>
        c.MenuKey.Equals(key,StringComparison.OrdinalIgnoreCase));

    private static StudioClock[] Build()
    {
        List<StudioClock> list=[];
        void Batch(string group,params (int min,int inc)[] pairs){
            foreach(var (min,inc) in pairs)list.Add(new(group,Name(min*60,inc),min*60,inc));
        }
        list.Add(new("Bullet","Ultra  0:15",15,0));
        list.Add(new("Bullet","Hyper  0:30",30,0));
        list.Add(new("Bullet","0:45+0",45,0));
        Batch("Bullet",(0,1),(0,2),(1,0),(1,1),(1,2),(2,0),(2,1));
        Batch("Blitz",(3,0),(3,1),(3,2),(4,0),(5,0),(5,1),(5,2),(5,3),(5,5),(7,0),(8,0),(8,3));
        Batch("Rapid",(10,0),(10,2),(10,5),(10,10),(12,0),(15,0),(15,5),(15,10),(15,15),(18,10),(20,0),(20,10),(25,0),(25,10),(30,0));
        Batch("Classical",(30,20),(30,30),(45,0),(45,15),(45,30),(45,45),(60,0),(60,30),(90,0),(90,30),(120,0));
        Batch("FIDE",(3,2),(5,0),(5,3),(15,10),(25,0),(25,10),(60,0),(90,30));
        list.AddRange([
            new("FIDE","90/30 +30",5400,30,1800),
            new("FIDE","100/50/15",6000,30,3000,900),
            new("FIDE","120/60/15",7200,30,3600,900,61),
            new("FIDE","120/60/30",7200,0,3600,1800),
            new("FIDE","120/30",7200,0,1800),
            new("FIDE","120/60",7200,0,3600),
            new("FIDE","120/30 +30",7200,30,1800,0,41)
        ]);
        return list.ToArray();
    }
}
