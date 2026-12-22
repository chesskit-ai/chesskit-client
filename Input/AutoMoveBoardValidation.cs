namespace ChessKit
{
    // Input needs a recently checked local board, not a recent server request.
    // The square-diff loop deliberately skips the network on unchanged frames.
    internal sealed class AutoMoveBoardValidation
    {
        private sealed record Sample(IntPtr Window, Rectangle Bounds, string Placement,
            long CaptureGeneration, int RenderToken, long CheckedAt);
        private Sample? _sample;

        internal void Observe(IntPtr window, Rectangle bounds, string fen, int changedSquares,
            long captureGeneration, int renderToken, long now)
        {
            Volatile.Write(ref _sample, changedSquares == 0
                ? new Sample(window, bounds, Placement(fen), captureGeneration, renderToken, now) : null);
        }

        internal bool IsCurrent(IntPtr window, Rectangle bounds, string fen,
            long captureGeneration, int renderToken, long now)
        {
            var sample = Volatile.Read(ref _sample);
            return sample != null && now >= sample.CheckedAt && now - sample.CheckedAt <= 1500 &&
                sample.Window == window && sample.Bounds == bounds && sample.Placement.Length > 0 &&
                sample.Placement == Placement(fen) && sample.CaptureGeneration == captureGeneration &&
                sample.RenderToken == renderToken;
        }

        internal void Reset() => Volatile.Write(ref _sample, null);
        private static string Placement(string fen) => fen.Split(' ', 2)[0];
    }
}
