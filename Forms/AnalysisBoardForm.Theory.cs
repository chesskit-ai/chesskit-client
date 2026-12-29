using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private sealed record BookChoice(string San, int Games, Position From, Position To,
        string Effect, string Continuation, int Elite);
    private sealed record OpeningPage(string Name, string Source, int Games, string Plan,
        string Contrast, List<BookChoice> Options, int Elite);

    private static partial class PositionTutor
    {
        private static readonly Lazy<Dictionary<string, string>> Index = new(LoadPositionIndex);

        private static Dictionary<string, string> LoadPositionIndex()
        {
            var index = new Dictionary<string, string>(StringComparer.Ordinal);
            var assembly = typeof(AnalysisBoardForm).Assembly;
            var path = assembly.GetManifestResourceNames().Single(s => s.EndsWith(".lichess_openings.coach.tsv"));
            using var input = new StreamReader(assembly.GetManifestResourceStream(path)!);
            while (input.ReadLine() is { } line)
            {
                if (line.StartsWith('#')) continue;
                int sep = line.IndexOf('\t');
                index.Add(line[..sep], line[(sep + 1)..]);
            }
            return index;
        }

        // Match legal en passant rights, not the last double push or a move-number counter.
        private static string Key(string fen, Move[] moves)
        {
            var fields = fen.Split(' ');
            if (!moves.Any(m => m.IsEnPassant)) fields[3] = "-";
            return string.Join(" ", fields, 0, 4);
        }

        private static OpeningPage? OpenBook(string fen, ChessBoard board, Move[] legal, int limit)
        {
            if (!Index.Value.TryGetValue(Key(fen, legal), out var row)) return null;
            var data = row.Split('\t');
            int games = int.Parse(data[2]);
            bool named = data[1] == "1";
            bool theory = named;
            var choices = new List<BookChoice>();
            foreach (var item in data[3].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = item.Split(':');
                int lines = int.Parse(parts[2]);
                theory |= lines > 0;
                if (choices.Count >= Math.Min(limit, 3)) continue;
                var move = legal.FirstOrDefault(m => ToUciMove(m) == parts[0]);
                if (move == null) continue;
                var sample = ChessBoard.LoadFromFen(fen);
                sample.Move(move);
                string effect = BookEffect(board, sample, move);
                var variation = new List<string> { FormatMoveText(move) };
                // Continue a single recorded mainline, never splice different games.
                foreach (string candidate in parts[4].Split(',', StringSplitOptions.RemoveEmptyEntries).Skip(1))
                {
                    var reply = sample.Moves(false, true).FirstOrDefault(m => ToUciMove(m) == candidate);
                    if (reply == null) break;
                    variation.Add(FormatMoveText(reply));
                    sample.Move(reply);
                }
                choices.Add(new(FormatMoveText(move), int.Parse(parts[1]), move.OriginalPosition,
                    move.NewPosition, effect, string.Join("  ", variation), int.Parse(parts[3])));
            }

            string title = data[0];
            if (title == "") title = fen.Split(' ')[0] == CreateNewBoard().ToFen().Split(' ')[0]
                ? "First moves" : "Opening play";
            else if (!named) title = title.Split(':')[0];
            var (plan, contrast) = OpeningIdeas(board, title);
            int elite = int.Parse(data[4]);
            return new(title, elite > 0 ? "ELITE OPENINGS" : theory ? "OPENING BOOK" : "GM PRACTICE",
                games, plan, contrast, choices, elite);
        }

        public static string LastMove(string previous, string current, string token)
        {
            var before = ChessBoard.LoadFromFen(previous);
            var move = ResolveMoveTokenForBoard(before, token);
            if (move == null) return "";
            var after = ChessBoard.LoadFromFen(previous);
            after.Move(move);
            if (NormalizeFenForRepetition(after.ToFen()) != NormalizeFenForRepetition(current)) return "";
            return $"{FormatMoveText(move)}   {BookEffect(before, after, move)}";
        }

        private static string BookEffect(ChessBoard before, ChessBoard after, Move move)
        {
            var from = move.OriginalPosition;
            var to = move.NewPosition;
            string dest = PositionToSquare(to);
            char man = At(before, from);
            bool white = char.IsUpper(man);
            if (move.IsCastling) return "Castling takes the king away from the centre and brings a rook closer to it.";
            if (before.ToFen().Split(' ')[0] == CreateNewBoard().ToFen().Split(' ')[0] && white)
            {
                if (dest == "e4") return "White opens the f1 bishop and fights for d5. Unlike d4, the pawn has no support from the queen: after a direct challenge White must decide whether to defend it, trade or advance.";
                if (dest == "d4") return "The queen supports d4 down the file. That gives White time to challenge a black pawn on d5 with c4, trying to pull it away from e4.";
                if (dest == "f3") return "The knight restrains e5 without fixing the centre. White can still choose c4 or d4, but an early f3 pawn setup is no longer available.";
                if (dest == "c4") return "White attacks d5 from the flank. Exchanging a wing pawn for a central pawn can leave both central pawns available for a later expansion.";
            }
            var targets = Squares.Where(p => At(after, p) != ' ' && char.IsUpper(At(after, p)) != white &&
                Sees(after, to, p) && !Sees(before, from, p)).OrderByDescending(p => Value(At(after, p))).ToArray();
            var centre = Centre.Where(p => Sees(after, to, p)).Select(PositionToSquare).ToArray();
            string effect = "";
            if (move.IsEnPassant || At(before, to) != ' ') effect = $"The capture brings the {Name(man)} to {dest}. ";
            if (move.IsMate) return effect + "The checked king has no legal escape.";
            if (move.IsCheck) return effect + "The check forces a response before development can continue.";
            if (dest == "b5" && man == 'B' && At(after, Sq(2, 5)) == 'n' && At(after, Sq(4,4)) == 'p')
                return "The bishop attacks the knight on c6, putting indirect pressure on the e5 pawn.";
            if (dest == "e5" && man == 'P' && At(after, Sq(3,4)) == 'p' && At(after, Sq(4,5)) == 'p' && At(after, Sq(6,7)) == 'n')
                return "The advance closes the centre and takes f6 away from the g8 knight.";
            if (dest == "c5" && man == 'p' && At(after, Sq(3,3)) == 'P' && At(after, Sq(4,4)) == 'P')
                return "The c-pawn attacks d4. Exchanging there can expose the base of the chain and open the c-file for a rook.";
            if (dest == "f3" && man == 'N' && from == Sq(6,0) && At(after, Sq(4,4)) == 'p')
                return "The knight attacks e5 and clears g1 for castling. Black can defend the pawn or counterattack.";
            if (dest == "c6" && man == 'n' && At(after, Sq(4,4)) == 'p' && At(after, Sq(2,6)) == 'p')
                return "The knight defends e5 and controls d4, but now stands in the way of the c-pawn.";
            if (targets.Length > 0)
                return effect + $"From {dest} the {Name(At(after, to))} attacks the {Name(At(after, targets[0]))} on {PositionToSquare(targets[0])}.";
            if (centre.Length != 0)
                return effect + $"The {Name(At(after, to))} on {dest} controls {string.Join(" and ", centre)}.";
            var allies = Squares.Where(p => At(after, p) != ' ' && char.IsUpper(At(after, p)) == white &&
                Sees(after, to, p) && !Sees(before, from, p) && At(after, p) is 'p' or 'P').ToArray();
            if (allies.Length != 0)
                return effect + $"From {dest} the {Name(man)} supports the pawn on {PositionToSquare(allies[0])}.";
            var freed = Squares.Where(p => At(after, p) == (white ? 'B' : 'b') && Sees(after, p, from)).ToArray();
            if (freed.Length > 0 && !move.IsPromotion)
                return effect + $"The bishop on {PositionToSquare(freed[0])} gains access to {PositionToSquare(from)}.";
            var change = Squares.Where(p => Sees(after, to, p) && !Sees(before, from, p))
                .OrderBy(p => Math.Abs(2 * p.X - 7) + Math.Abs(2 * p.Y - 7)).Select(PositionToSquare).FirstOrDefault();
            return change != null ? effect + $"From {dest} the {Name(man)} now covers {change}."
                : effect + $"The {Name(man)} vacates {PositionToSquare(from)}.";
        }

        private static (string Plan, string Contrast) OpeningIdeas(ChessBoard b, string title)
        {
            bool Is(string family) => title.Contains(family, StringComparison.OrdinalIgnoreCase);
            bool Has(string square, char pc) => At(b, Sq(square[0] - 'a', square[1] - '1')) == pc;
            if (title == "First moves")
                return ("A centre pawn opens a path for a bishop. A knight move develops a piece while keeping the pawn structure flexible.",
                    "After e4 the f1 bishop has a diagonal. After d4 the c1 bishop has one. Nf3 controls e5 without committing either pawn.");
            if (Is("King's Pawn Game") && Has("e7",'p') && Has("e4",'P') && Has("d7",'p'))
                return ("White takes space and opens the f1 bishop's diagonal. Black can meet the centre directly or attack it from the side.",
                    "The e5 reply controls d4 and f4. With c5, Black also contests d4 but keeps both central pawns in reserve.");
            if (Is("Queen's Pawn Game") && Has("d7",'p') && Has("d4",'P') && Has("e7",'p'))
                return ("The queen supports d4 from behind, so the pawn is harder to attack than an undefended pawn on e4.",
                    "Black can stop e4 with a pawn on d5 or a knight on f6. The knight keeps the choice of pawn structure open.");
            if (Has("e5",'P') && Has("d4",'P') && Has("d5",'p') && Has("e6",'p')
                && (Has("c7",'p') || Has("c5",'p') || Has("c6",'p')) && (Has("f7",'p') || Has("f6",'p')))
                return ("White's d4 pawn supports e5. Black can attack the base with the c-pawn or challenge the tip with the f-pawn.",
                    "Pressure on d4 ties down White's pieces. A trade on e5 can open the f-file but expose Black's king.");
            if (Has("d4",'P') && Has("d5",'p') && Has("e6",' ') && Has("e7",' ') &&
                !Squares.Any(p => (p.X == 2 && At(b,p) == 'P') || (p.X == 4 && At(b,p) == 'p')) && Has("c6",'p'))
                return ("White's b-pawn can challenge the queenside majority and leave c6 weak. Black often seeks activity near the white king.",
                    "The alternative to a minority attack is a central expansion with f3 and e4. The knight's route matters: on f3 it blocks the f-pawn.");
            if (Is("Najdorf"))
                return ("Black's a-pawn controls b5 and can support queenside expansion. White can develop the c1 bishop before deciding where to castle.",
                    "A black pawn on e5 gains time against a knight on d4 but weakens d5. A pawn on e6 instead keeps control of d5.");
            if (Is("Sicilian"))
                return (Has("c5",'p') ? "Black challenges d4 from the flank. White can prepare d4 to open the position or leave the centre closed."
                    : "In the Open Sicilian, the c-pawn trade gives Black play on the c-file. White often uses faster development to attack.",
                    "The freeing break for Black is often d5. White can restrain it with pieces or c4, trading some speed of development for a tighter grip.");
            if (Is("Caro-Kann"))
                return ("Black uses the c-pawn to support d5. Unlike in the French, the light-squared bishop can often develop before the e-pawn moves.",
                    "Developing the bishop early invites a gain of tempo with a pawn advance. A later c5 challenges the base of White's centre.");
            if (Is("French"))
                return ("Black prepares to contest e4 with the d-pawn. White can advance to gain space or exchange to open the centre.",
                    "Closing the centre gives Black time to attack d4, but the c8 bishop needs a route around the light-square pawn chain.");
            if (Is("Ruy Lopez") || Is("Spanish"))
                return ("White's bishop puts pressure on the knight that normally guards e5. Taking the knight does not automatically win the pawn.",
                    "In closed lines White often prepares d4 with c3 and reroutes the b1 knight via d2 and f1. Black can challenge that timetable with a central break.");
            if (Is("Italian") || Is("Giuoco") || Is("Two Knights"))
                return ("The bishop points at f7. White can build up with d3 or prepare a quicker d4 to open lines while the pieces are active.",
                    "A c3 advance supports d4 but takes c3 away from the b1 knight. In slower lines that knight often finds a route through d2.");
            if (Is("Grünfeld") || Is("Gruenfeld"))
                return ("Black invites White to occupy d4 and e4, then attacks the centre rather than trying to match it pawn for pawn.",
                    "The g7 bishop and the c-pawn can combine against d4. White can advance in the centre before that pressure builds.");
            if (Is("Queen's Indian"))
                return ("The bishop from c8 often develops via b7 to fight for e4 from a distance. White can support e4 or challenge the long diagonal.",
                    "A bishop on a6 targets c4 instead. Defending that pawn may disturb White's preferred piece placement.");
            if (Is("Catalan"))
                return ("White combines a queen's pawn centre with pressure along the long diagonal from g2. The bishop's influence grows when the centre opens.",
                    "If Black takes on c4, recovering the pawn is only one priority. Keeping the c8 bishop from developing freely can be worth a tempo.");
            if (Is("King's Indian Defense"))
                return ("Black invites a broad centre and attacks it with a pawn break. White's space is valuable only while the centre holds.",
                    "With the centre locked, White often seeks c5 on the queenside while Black prepares f5 against the king. Opening the centre can change that race.");
            if (Is("Nimzo"))
                return ("The bishop on b4 can trade for the c3 knight. White may gain two bishops at the price of doubled c-pawns.",
                    "After a b-pawn recapture, the open b-file and an extra pawn controlling d4 compensate for a potential target on c4.");
            if (Is("Queen's Gambit Accepted"))
                return ("Black releases the central tension to develop freely. White can recover the pawn with the bishop or take more central space first.",
                    "Trying to hold c4 costs time and weakens the queenside. White must balance recovering material against allowing a timely central counterstrike.");
            if (Is("Queen's Gambit") || Is("Slav"))
                return ("White's c-pawn challenges the support of Black's centre. Black can hold d5, exchange on c4 or strike back in the centre.",
                    "The e6 setup shuts in the c8 bishop. The c6 setup leaves it a way out but delays pressure on d4 from the c-pawn.");
            if (Is("London"))
                return ("White brings the c1 bishop outside the pawn chain before closing it with e3. Black can challenge d4 with c5.",
                    "The bishop's departure can leave b2 loose. Pressure from b6 can tie White to the queenside before the kingside attack begins.");
            if (Is("English") || Is("Reti") || Is("Zukertort"))
                return ("White can influence the centre with pieces before fixing the d- and e-pawns. Black has time to claim central space.",
                    "A later d4 can transpose into a queen's pawn opening. Keeping the pawn back preserves the option of a different central break.");
            if (Is("Scandinavian"))
                return ("Black challenges e4 immediately. Recapturing with the queen restores material but can give White time to develop with an attack.",
                    "Recapturing with a knight instead delays recovery of the pawn but keeps the queen out of the path of developing moves.");
            if (Has("e4",'P') && Has("e5",'p'))
                return ("The e-pawns block each other. Development with pressure on e4 or e5 can force the other side to spend a tempo defending.",
                    "The d-pawns can change the centre. Exchanging too early may give the opponent a free developing move on the recapture.");
            if (Has("d4",'P') && Has("d5",'p'))
                return ("The d-pawns hold the centre. White can challenge d5 with c4, while Black can challenge d4 with c5.",
                    "Supporting d5 with e6 limits the c8 bishop. Using c6 keeps its diagonal open but takes a natural square from the knight.");
            return ("The move order leaves several possible pawn structures. The first central pawn exchange will determine which files the rooks can use.",
                "An opening name describes a family of positions. Move counts reflect this sample, not the strength of the move.");
        }
    }
}
