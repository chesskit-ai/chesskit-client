using Chess;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed record ImportedGame(Dictionary<string,string> Tags,string Fen,string[] San,string[] Uci,double?[] Eval)
    {
        internal double?[]? TrainingScores {get;set;}
        public string Name(bool white)=>Tags.GetValueOrDefault(white?"White":"Black",white?"White":"Black");
        public string Result=>Tags.GetValueOrDefault("Result","*");
        public string Export()=>BuildPgn(Name(true),Name(false),Tags.GetValueOrDefault("TimeControl","-"),Result,DateTime.UtcNow,San,Fen,EngineSeat.Read(Tags,true),EngineSeat.Read(Tags,false),PlayerStrength.Header(Tags,true),PlayerStrength.Header(Tags,false));
        public string Identity=>string.Join('\t',Name(true),Name(false),string.Join(' ',Fen.Split(' ').Take(4)),string.Join(" ",Uci));
        public PlayerStrength.Sample? Sample(bool white)
        {
            var f=new PlayerStrength.Features();
            var other=new PlayerStrength.Features();
            for(int i=1;i<San.Length;i++)
            {
                if(Eval[i-1] is not double a || Eval[i] is not double b )continue;
                bool mover=ChessNotation.Turn(Fen,i+1).White;
                (mover==white?f:other).Add(i+1,San[i],mover?a:-a,mover?b:-b);
            }
            int rating=EngineSeat.Read(Tags,!white)==null&&EngineSeat.Read(Tags,white)==null?PlayerStrength.Header(Tags,!white):0;
            double result=Result switch{"1-0"=>white?1:0,"0-1"=>white?0:1,"1/2-1/2"=>.5,_=>-1};
            return f.Finish(San.Length,rating,result) is {} item?item with {Other=other.Vector()}:null;
        }
    }

    private static readonly Regex PgnTokens=new(
        """(?<tag>\[\s*(?<key>\w+)\s+"(?<value>(?:\\.|[^"\\])*)"\s*\])|(?<comment>\{[^}]*\}|;[^\n]*|^%[^\n]*)|(?<left>\()|(?<right>\))|(?<result>1/2-1/2|½-½|1-0|0-1|\*)|(?<number>\d+\.+|\.+|\$\d+)|(?<move>[^\s\[\]\{\}();$*]+)|(?<bad>\S)""",
        RegexOptions.Multiline|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));

    internal static IEnumerable<ImportedGame> ReadGames(string input,Action<string> reject,CancellationToken cancel)
    {
        string text=input.TrimStart('\uFEFF').ReplaceLineEndings("\n").Replace('\u00a0',' ');
        var tags=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var moves=new List<string>();var scores=new List<double?>();
        int depth=0,number=0;
        string? error=null;
        ImportedGame? Flush(string? result=null)
        {
            if(moves.Count==0&&tags.Count==0&&error==null)return null;
            number++;
            try
            {
                if(depth!=0 || error!=null)throw new FormatException(error??"Unclosed variation");
                if(moves.Count==0)throw new FormatException("No moves");
                if(tags.TryGetValue("Variant",out var variant)&&!new[]{"standard","chess","normal","from position"}.Contains(variant,StringComparer.OrdinalIgnoreCase))
                    throw new FormatException("Unsupported variant: "+variant);
                if(result!=null)
                {
                    if(tags.TryGetValue("Result",out var declared)&&declared!="*"&&declared!=result&&result!="*")throw new FormatException("Conflicting result");
                    if(result!="*"||!tags.ContainsKey("Result"))tags["Result"]=result;
                }
                string fen=tags.GetValueOrDefault("FEN",ChessNotation.InitialFen);
                var b=ChessBoard.LoadFromFen(fen,AutoEndgameRules.None);
                fen=b.ToFen();
                if(tags.ContainsKey("FEN"))tags["FEN"]=fen;
                var san=new List<string>();var uci=new List<string>();
                foreach(string token in moves)
                {
                    cancel.ThrowIfCancellationRequested();
                    var m=ResolveMoveTokenForBoard(b,token)??throw new FormatException($"Illegal move {token} at ply {san.Count+1}");
                    san.Add(FormatMoveText(m));uci.Add(ToUciMove(m));b.Move(m);
                }
                return new(tags,fen,san.ToArray(),uci.ToArray(),scores.ToArray());
            }
            catch(Exception e) when(e is not OperationCanceledException)
            {
                reject($"Game {number}: {e.Message}");return null;
            }
            finally
            {
                tags=new(StringComparer.OrdinalIgnoreCase);moves.Clear();scores.Clear();error=null;depth=0;
            }
        }
        foreach(Match token in PgnTokens.Matches(text))
        {
            cancel.ThrowIfCancellationRequested();
            bool Is(string key)=>token.Groups[key].Success;
            string v=token.Value;
            if(Is("tag"))
            {
                var key=token.Groups["key"].Value;
                if((moves.Count!=0||error!=null||tags.ContainsKey(key)&&key.Equals("Event",StringComparison.OrdinalIgnoreCase))&&Flush() is {} game)
                    yield return game;
                tags[key]=token.Groups["value"].Value.Replace("\\\"","\"").Replace("\\\\","\\").Trim();
            }
            else if(Is("left"))depth++;
            else if(Is("right")){if(depth>0)depth--;else error="Unmatched variation";}
            else if(depth!=0)continue;
            // Many clipboard exports omit the result and all tags between
            // games. Only split on an explicit first white move after a blank line.
            else if(Is("number") && v=="1." && moves.Count>0 && token.Index>1 &&
                text.AsSpan(0,token.Index).TrimEnd(" \t".AsSpan()).EndsWith("\n\n"))
            {
                if(Flush() is {} game)yield return game;
            }
            else if(Is("comment"))
            {
                if(scores.Count>0 && v.Contains("[%eval"))
                {
                    var m=Regex.Match(v,@"\[%eval\s+([+-]?(?:\d+(?:\.\d*)?|\.\d+))(?:,\d+)?\s*\]");
                    if(m.Success&&double.TryParse(m.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out double score)&&double.IsFinite(score))
                        scores[^1]=score;
                }
            }
            else if(Is("result")){if(Flush(v.Replace("½","1/2")) is {} game)yield return game;}
            else if(Is("move"))
            {
                if(v is "e.p." or "ep" || v.All(c=>c is '!' or '?'))continue;
                if(v.Length>=3&&v.All(c=>c is '-' or '=' or '_'))
                {
                    if(Flush() is {} game)yield return game;
                    continue;
                }
                moves.Add(v);scores.Add(null);
            }
            else if(Is("bad"))error="Unexpected "+v;
        }
        if(Flush() is {} last)yield return last;
    }
}
