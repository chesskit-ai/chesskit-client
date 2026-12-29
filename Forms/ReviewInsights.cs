namespace ChessKit;

// The board at the start of the decision sets its phase. As in scalachess
// Divider, measure development, major/minor count and 2x2 piece contacts.
internal static class ReviewInsights
{
    internal static readonly string[] Stages = ["Opening", "Middlegame", "Endgame"];
    internal static readonly string[] Subjects = ["Tactics", "Strategy", "Defence", "Conversion"];

    private static int Contact(int rank, int white, int black)
    {
        if (white + black == 0) return 0;
        if (white < black) return Contact(8-rank, black, white);
        if (black == 0) return white switch { 1 => 9-rank, 2 => rank > 2 ? rank : 0, _ => rank > 1 ? rank+2 : 0 };
        if (white == black) return white == 1 ? 5 + Math.Abs(4-rank) : 7;
        return rank+white+1;
    }

    private static string[] Board(string fen) => fen.Split(' ')[0].Split('/').Reverse()
        .Select(rank => string.Concat(rank.Select(c => char.IsDigit(c) ? new string(' ', c-'0') : c.ToString()))).ToArray();

    internal static int Phase(string fen)
    {
        var ranks = Board(fen);
        int n = ranks.Sum(r => r.Count(c => "NBRQnbrq".Contains(c)));
        if (n <= 6) return 2;
        if (n <= 10 || ranks[0].Count(char.IsUpper) < 4 || ranks[7].Count(char.IsLower) < 4) return 1;
        int contacts = 0;
        for (int y=0;y<7;y++)
        for (int x=0;x<7;x++)
        {
            int w=0,b=0;
            for (int i=0;i<4;i++)
            {
                char c=ranks[y+i/2][x+i%2];
                if (char.IsUpper(c)) w++;
                else if (char.IsLower(c)) b++;
            }
            contacts+=Contact(y+1,w,b);
        }
        return contacts>150 ? 1 : 0;
    }

    internal static (int middle,int end) Divide(List<GameAnalysisMoveInput> moves)
    {
        int middle=moves.Count,end=moves.Count;
        for (int i=0;i<moves.Count;i++)
        {
            var phase=Phase(moves[i].FenBefore);
            if (phase>0) middle=Math.Min(middle,i);
            if (phase==2) {end=i;break;}
        }
        return (middle,end);
    }

    internal static int Topics(GameAnalysisMoveResult m, bool check, string reply)
    {
        static bool Forcing(string s) => s.IndexOfAny(['x','+','#','='])>=0;
        int flags = (check ? 4 : 0) | (!m.IsMateScore && m.EvalBefore>=2 ? 8 : 0);
        if (m.MateIn>0 || Forcing(m.BestMove)) return flags|1;
        if (check || m.IsMateScore || Forcing(reply) || m.ReviewLine.FirstOrDefault() is not { Length: >=4 } uci) return flags;
        int x=uci[0]-'a', y=uci[1]-'1', file=uci[2]-'a';
        if ((uint)x>7 || (uint)y>7 || (uint)file>7) return flags;
        var board=Board(m.FenBefore);
        char piece=char.ToLowerInvariant(board[y][x]);
        if (m.BestMove.StartsWith("O-O") ||
            (piece is 'b' or 'n' && y==(m.IsWhiteMove?0:7) && uci[1]!=uci[3]) ||
            (piece=='p' && file is >=2 and <=5 && uci[3] is '4' or '5') ||
            (piece=='r' && board.All(rank => char.ToLowerInvariant(rank[file])!='p'))) flags|=2;
        return flags;
    }

    internal static (string[] White,string[] Black) PhaseScores(List<GameAnalysisMoveResult> moves,int mid,int end)
    {
        var white=new string[3];
        var black=new string[3];
        int[] cut=[0,Math.Clamp(mid,0,moves.Count),Math.Clamp(end,0,moves.Count),moves.Count];
        for (int i=0;i<3;i++)
        {
            var group=moves.GetRange(cut[i],Math.Max(0,cut[i+1]-cut[i]));
            var (w,b)=ReviewScoring.GameAccuracy(group);
            white[i]=group.Any(m=>m.IsWhiteMove)?$"{w:0.#}%":"--";
            black[i]=group.Any(m=>!m.IsWhiteMove)?$"{b:0.#}%":"--";
        }
        return (white,black);
    }
}
