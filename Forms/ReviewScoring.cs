namespace ChessKit;

// Follows the Lichess accuracy metric (AccuracyPercent.scala, scalalib Maths)
// and the separate error thresholds in lila/tree/Advice.scala.
// https://lichess.org/page/accuracy
internal static class ReviewScoring
{
    // Inputs are pawn evaluations from the mover's point of view.
    private static double Chance(double pawns) => 100 / (1 + Math.Exp(-0.368208 * pawns));
    internal static double WinPercent(double pawns) => Chance(Math.Clamp(pawns, -10, 10));

    internal static double MoveAccuracy(double drop) =>
        Math.Clamp(103.1668100711649 * Math.Exp(-0.04354415386753951 * Math.Max(0, drop))
            - 3.166924740191411 + 1, 0, 100);

    internal static string Classify(double before, double after, bool hadMate, bool hasMate,
        bool best, bool book, bool finishes)
    {
        if (!best && !finishes)
        {
            if (hadMate || hasMate)
            {
                bool lost = hadMate && before > 0 && (!hasMate || after < 0);
                bool allowed = !hadMate && hasMate && after < 0;
                if (lost || allowed)
                {
                    double remaining = allowed ? -before : after;
                    return remaining > 9.99 ? "Inaccuracy" : remaining > 7 ? "Mistake" : "Blunder";
                }
            }
            else
            {
                // Error thresholds use uncapped chances. Only accuracy saturates at +/-10.
                double drop = Chance(before) - Chance(after);
                if (drop >= 15) return "Blunder";
                if (drop >= 10) return "Mistake";
                if (drop >= 5) return "Inaccuracy";
            }
        }
        if (finishes) return "Best";
        if (book) return "Book";
        if (best) return "Best";
        return MoveAccuracy(WinPercent(before) - WinPercent(after)) >= 90 ? "Good" : "Ok";
    }

    // One window per ply, including both players. Early plies share the
    // first complete window. The two means are accumulated separately by side.
    internal static (double White, double Black) GameAccuracy(IReadOnlyList<GameAnalysisMoveResult> moves)
    {
        if (moves.Count == 0) return (0, 0);
        int size = Math.Clamp(moves.Count / 10, 2, 8);
        var chances = new double[moves.Count + 1];
        chances[0] = WinPercent(moves[0].IsWhiteMove ? moves[0].EvalBefore : -moves[0].EvalBefore);
        for (int i = 0; i < moves.Count; i++)
            chances[i + 1] = WinPercent(moves[i].IsWhiteMove ? moves[i].EvalAfterForMover : -moves[i].EvalAfterForMover);

        var white = new Totals();
        var black = new Totals();
        for (int i = 0; i < moves.Count; i++)
        {
            int start = Math.Max(0, i + 2 - size);
            double sum = 0, variance = 0;
            for (int j = start; j < start + size; j++) sum += chances[j];
            for (int j = start; j < start + size; j++)
            {
                double d = chances[j] - sum / size;
                variance += d * d;
            }
            double weight = Math.Clamp(Math.Sqrt(variance / size), 0.5, 12);
            double drop = chances[i] - chances[i + 1];
            if (moves[i].IsWhiteMove) white.Add(MoveAccuracy(drop), weight);
            else black.Add(MoveAccuracy(-drop), weight);
        }
        return (white.Value, black.Value);
    }

    private sealed class Totals
    {
        private int count;
        private double weighted, weights, inverse;
        public void Add(double accuracy, double weight)
        {
            count++;
            weighted += accuracy * weight;
            weights += weight;
            inverse += 1 / Math.Max(1, accuracy);
        }
        public double Value => count == 0 ? 0 : (weighted / weights + count / inverse) / 2;
    }
}
