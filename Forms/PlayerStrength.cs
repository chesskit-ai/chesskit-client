using System.Text.Json;

namespace ChessKit;

// Fitted offline from Lichess broadcasts, Jan 2025 - Nov 2026 (CC BY-SA 4.0).
// The player's own rating is never a feature. Radius is the calibration-set
// 90th percentile of absolute error, not a posterior for a particular player.
internal static class PlayerStrength
{
    internal record Sample(double[] Values, int Count, int Opponent=0, double Result=-1, double[]? Other=null);
    internal record Estimate(int Elo,int Radius,int Games,int Decisions,bool Rated,int Coverage)
    {
        internal int Low {get;init;}=Math.Max(1400,Elo-Radius);
        internal int High {get;init;}=Math.Min(2850,Elo+Radius);
        internal string Summary=>Games==1&&!Rated ? $"Broad range   /   {Low}-{High}" : $"~{Elo} Elo   /   {Low}-{High}";
        public override string ToString()=>Summary+$"   /   {Coverage}% ref.";
    }
    private sealed record Model(bool Rated,int Games,int Radius,int Coverage,double[] Weights);
    private static readonly Model[] Models=[
        new(false,3,360,91,[2889.2441368,-1749.6487533,-84.3059918,14.4053123,-279.7774553,142.9421239,1315.7569334,-218.1813127,-478.7477176,-390.9702596,80.4064037,667.2909746,126.0962910,-102.5248145,-94.3623761,-80.1715274]),
        new(false,5,340,91,[3251.0574045,-2348.1241309,-74.7917351,120.2075716,-410.6609155,151.9479455,1870.1155185,-279.6247458,-596.0639204,-522.3555550,-33.5228662,853.3848693,172.5269949,135.2563946,-114.7024507,-74.3947999]),
        new(false,10,300,90,[3730.0546069,-2825.9795451,-302.2289619,102.1256725,-710.7960459,81.7746279,1993.4418434,-233.5955739,-799.1739517,-724.2956968,-623.7620843,1067.2955149,-44.3862082,1229.9116938,-23.6694157,500.7122698]),
        new(false,20,270,91,[4120.2673878,-2997.6419051,-360.1783683,523.6200385,-892.0690996,-92.8778556,4733.8146445,-335.2278611,-657.4471399,-365.3181108,-1634.7140226,500.3470978,-104.9682252,3155.9565010,133.8041819,-2259.7360858]),
        new(true,3,230,91,[337.1870141,-348.0866997,-135.1597098,26.7458572,-150.1496998,60.9431127,369.2423663,-16.0646814,-90.8021874,-53.9762118,293.4310510,329.5362707,-9.8838040,-431.1731162,-21.3576057,-59.1490151,0.8189731,261.1495280,25.0159875]),
        new(true,5,200,90,[203.3404661,-363.9392173,-140.8222913,75.2277529,-136.1015773,62.8691313,251.7311950,-59.9245827,-144.0238286,-86.8443059,355.8312456,334.4021489,9.6801514,-532.0605991,-33.2488559,113.3410630,0.8913030,327.1481876,17.6739988]),
        new(true,10,160,91,[87.5883958,-328.5228206,-235.8509061,180.4356938,-94.4634761,48.1975604,-318.7441008,-79.3034755,-131.8352999,-188.5163346,258.7717841,393.3246454,-171.8749443,-364.0042629,21.2773529,660.0878088,0.9496556,409.2243530,15.0860116]),
        new(true,20,120,89,[-162.7329201,-49.6481078,-437.4785917,38.3055798,-118.9427594,56.5564466,157.2993385,22.3400421,-14.1172148,-137.4613462,3.0929603,171.1540258,-79.8485197,21.9350299,12.8563452,-245.5174416,0.9895527,501.2304106,113.5610841])
    ];

    internal sealed class Features
    {
        private readonly double[] sums=new double[19];
        private int n;
        public void Add(int ply,string san,double before,double after)
        {
            if(ply<=12 || !double.IsFinite(before) || !double.IsFinite(after) || Math.Abs(before)>=4)return;
            int cp=(int)Math.Round(Math.Clamp(before-after,-4,4)*100,MidpointRounding.AwayFromZero);
            double loss=cp/100d;
            sums[0]+=Math.Log(1+5*Math.Max(0,loss));
            if(loss>.5)sums[1]++;
            if(loss>1.5)sums[2]++;
            if(loss>.15)sums[3]++;
            sums[4]+=Math.Abs(before);
            if(loss<-.15)sums[5]++;
            if(loss<.04)sums[6]++;
            if(san.Contains('x'))sums[7]++;
            if(san.Contains('+'))sums[8]++;
            if(ply<=30)sums[9]++;
            sums[10]+=Math.Abs(cp);
            if(cp< -3)sums[11]++;
            if(cp==0)sums[12]++;
            if(cp>0&&cp<=15)sums[13]++;
            if(Math.Abs(before)<=.50)sums[14]++;
            if(cp>30)sums[15]++;
            if(Math.Abs(cp)>15)sums[16]++;
            if(Math.Abs(cp)>50)sums[17]++;
            if(cp>100)sums[18]++;
            n++;
        }
        internal double[]? Vector()=>n<15?null:[n,..sums.Select(v=>Math.Round(v/n,7))];
        internal Sample? Finish(int plies,int opponent=0,double result=-1) =>
            n<15||plies<41?null:new(sums.Select(x=>x/n).ToArray(),n,opponent,result);
    }

    internal static Estimate? Predict(IEnumerable<Sample> samples)
    {
        var all=samples.Take(20).ToArray();
        if(all.Length==0)return null;
        var valid=all.Where(x=>x.Opponent is >=1400 and <=2850 && x.Result is 0 or .5 or 1).ToArray();
        bool rated=valid.Length>0 && valid.Length>=all.Length*.75;
        var games=rated?valid:all;
        if(games.Length<3)return games.Select(Single).FirstOrDefault(e=>e!=null);
        var model=Models.Last(m=>m.Rated==rated&&m.Games<=games.Length);
        // Keep the sample count identical to the validated model.
        games=games.Take(model.Games).ToArray();
        double[] x=new double[19]; x[0]=1;
        foreach(var game in games)
            for(int j=0;j<10;j++)x[j+1]+=game.Values[j]/games.Length;
        x[11]=x[1]*x[1];x[12]=x[1]*x[5];x[13]=x[1]*x[10];x[14]=x[5]*x[5];x[15]=x[6]*x[5];
        if(rated){x[16]=games.Average(g=>g.Opponent);x[17]=games.Average(g=>g.Result);x[18]=Math.Pow(x[17]-.5,3);}
        var estimate=model.Weights.Select((weight,i)=>weight*x[i]).Sum();
        int rounded=(int)Math.Round(Math.Clamp(estimate,1400,2850)/10)*10;
        return new(rounded,model.Radius,games.Length,games.Sum(g=>g.Count),rated,model.Coverage);
    }

    internal static int Header(Dictionary<string,string> tags,bool white)
    {
        string? value=tags.GetValueOrDefault(white?"WhiteElo":"BlackElo");
        return int.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int elo)
            && elo is >0 and <10000?elo:0;
    }

    private static readonly JsonElement Trees=JsonSerializer.Deserialize<JsonElement>(StrengthTrees.Data);
    private static double Tree(JsonElement node,double[] x)
    {
        while(node.ValueKind==JsonValueKind.Array)
            node=node[x[node[0].GetInt32()]<=node[1].GetDouble()?2:3];
        return node.GetDouble();
    }
    // Both feature vectors are built from the same game. No names or own rating are inputs.
    internal static Estimate? Single(Sample s)
    {
        if(s.Other==null||s.Other[0]<15||s.Count<15)return null;
        bool rated=s.Opponent is >=1400 and <=2850 && s.Result is 0 or .5 or 1;
        double[] x=[s.Count,..s.Values.Select(v=>Math.Round(v,7)),..s.Other,0,0,s.Result,s.Opponent];
        x[40]=x[1]-x[21];
        x[41]=x[6]-x[26];
        var model=Trees[rated?1:0];
        double sum=0;
        foreach(var tree in model.GetProperty("trees").EnumerateArray())sum+=Tree(tree,x);
        int elo=(int)Math.Floor((sum+5)/10)*10;
        int group=0;
        foreach(var cut in model.GetProperty("cuts").EnumerateArray())
            if((rated?s.Opponent:elo)>=cut.GetInt32())group++;
        var bounds=model.GetProperty("bounds")[group];
        return new Estimate(elo,Math.Max(-bounds[0].GetInt32(),bounds[1].GetInt32()),1,s.Count,rated,rated?91:93){
            Low=Math.Max(1400,elo+bounds[0].GetInt32()),High=Math.Min(2850,elo+bounds[1].GetInt32())};
    }

    internal static Estimate? FromReview(IEnumerable<GameAnalysisMoveResult> moves,int total,bool white,int opponent,string result)
    {
        var f=new Features();
        var other=new Features();
        foreach(var m in moves)
            if(!m.IsMateScore&&m.MateAfterForMover==null&&m.Depth>0)
                (m.IsWhiteMove==white?f:other).Add(m.PlyIndex,m.MoveText,m.EvalBefore,m.EvalAfterForMover);
        double outcome=result switch {"1-0"=>white?1:0,"0-1"=>white?0:1,"1/2-1/2"=>.5,_=>-1};
        return f.Finish(total,opponent,outcome) is {} item?Single(item with {Other=other.Vector()}):null;
    }
}
