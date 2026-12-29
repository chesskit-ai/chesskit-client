using OpenCvSharp;
using PixelPoint = System.Drawing.Point;

namespace ChessKit;

// Find 8x8 geometry at native resolution. No piece recognition here: the
// selected crop must still pass the normal vision and position checks.
internal static class BoardGrid
{
    internal const int MinSide = 180;

    internal static Rect[] Find(Mat frame, PixelPoint origin)
    {
        if (frame.Empty() || frame.Width < MinSide || frame.Height < MinSide) return [];
        using var gray = new Mat();
        if (frame.Channels() == 1) frame.CopyTo(gray);
        else Cv2.CvtColor(frame, gray, frame.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        var sharp = FindGray(gray, origin);
        // Resampling suppresses grain, JPEG ringing and thin outlines. Use
        // this only to propose tiles; fit and validate in native pixels.
        using var smooth = new Mat();
        Cv2.Resize(gray, smooth, new OpenCvSharp.Size(gray.Width / 2, gray.Height / 2), 0, 0, InterpolationFlags.Area);
        Cv2.Blur(smooth, smooth, new OpenCvSharp.Size(3, 3));
        var extra = FindGray(smooth, PixelPoint.Empty, soft: true);
        if (extra.Length == 0) return sharp;
        var result = sharp.ToList();
        foreach (var b in extra)
        {
            var coarse = new Rect(b.X * 2, b.Y * 2, b.Width * 2, b.Width * 2);
            var screen = new Rect(coarse.X + origin.X, coarse.Y + origin.Y, coarse.Width, coarse.Height);
            if (result.Any(a => Overlaps(a, screen))) continue;
            var tile = FitInterior(gray, coarse);
            if (!StillVisible(gray, tile)) continue;
            tile.X += origin.X;
            tile.Y += origin.Y;
            if (!result.Any(a => Overlaps(a, tile))) result.Add(tile);
        }
        return result.ToArray();
    }

    private static unsafe Rect FitInterior(Mat gray, Rect tile)
    {
        int stride = (int)gray.Step();
        byte* data = gray.DataPointer;
        // Fit all seven seams. Frame borders and rounded image corners
        // are unreliable when an image search crops a thumbnail to fit.
        (double center, double side) Fit(int start, int cross, int step, int other)
        {
            int sum = 0, slope = 0;
            int radius = Math.Min(9, tile.Width / 24);
            for (int i = 1; i < 8; i++)
            {
                int expected = start + (int)Math.Round(tile.Width * i / 8d);
                int best = expected, bestScore = -1;
                for (int p = expected - radius; p <= expected + radius; p++)
                {
                    int score = 0;
                    for (int j = 0; j < 8; j++)
                    {
                        int at = (cross + (int)((j + .15) * tile.Width / 8)) * other + p * step;
                        int delta = data[at + 2 * step] - data[at - 3 * step] + data[at] - data[at - step];
                        score += (j & 1) == 0 ? delta : -delta;
                    }
                    score = Math.Abs(score) - Math.Abs(p - expected);
                    if (score > bestScore) { bestScore = score; best = p; }
                }
                sum += best;
                slope += (i - 4) * best;
            }
            return (sum / 7d, slope * 8d / 28);
        }
        var x = Fit(tile.X, tile.Y, 1, stride);
        var y = Fit(tile.Y, tile.X, stride, 1);
        int side = (int)Math.Round((x.side + y.side) / 2);
        if (side < MinSide || side > Math.Min(gray.Width, gray.Height)) return tile;
        return new Rect(Math.Clamp((int)Math.Round(x.center - side / 2d), 0, gray.Width - side),
            Math.Clamp((int)Math.Round(y.center - side / 2d), 0, gray.Height - side), side, side);
    }

    private static unsafe Rect[] FindGray(Mat image, PixelPoint origin, bool soft = false)
    {
        int width = image.Width, height = image.Height, stride = (int)image.Step();
        byte* data = image.DataPointer;
        var found = new List<Rect>();
        var checkedColumns = new HashSet<(int left, int size, int band)>();
        var checkedTiles = new HashSet<Rect>();
        Span<int> edges = stackalloc int[4];
        // Near a rank boundary even a fully occupied row has long, alternating
        // runs of background. Four consecutive edges give the pitch.
        int minimum = soft ? MinSide / 2 : MinSide;
        for (int y = 2; y < height - 2; y += 3)
        {
            byte* row = data + y * stride;
            int n = 0;
            for (int x = soft ? 3 : 1; x < width - (soft ? 2 : 0); x++)
            {
                if (soft)
                {
                    if (Math.Abs(row[x + 2] - row[x - 3]) < 17 || (n > 0 && x - edges[(n - 1) & 3] < 7)) continue;
                    int best = x, peak = 0;
                    for (int q = x; q < Math.Min(width - 2, x + 7); q++)
                    {
                        int signal = Math.Abs(row[q + 2] - row[q - 3]) + Math.Abs(row[q] - row[q - 1]);
                        if (signal > peak) { best = q; peak = signal; }
                    }
                    x = best;
                }
                else if (Math.Abs(row[x] - row[x - 1]) < 12) continue;
                if (!soft && n > 0 && x - edges[(n - 1) & 3] < 3) continue;
                edges[n++ & 3] = x;
                if (n < 4) continue;
                int a = edges[n & 3], b = edges[(n - 3) & 3], c = edges[(n - 2) & 3];
                int tolerance = soft ? 5 : 2;
                if (b - a < minimum / 8 - 1 || Math.Abs((b - a) - (c - b)) > tolerance || Math.Abs((c - b) - (x - c)) > tolerance) continue;
                double pitch = (x - a) / 3.0;
                if (pitch * 8 < minimum - 10 || pitch * 8 > Math.Min(width, height) + 6) continue;
                for (int k = 1; k <= 4; k++)
                {
                    int left = (int)Math.Round(a - k * pitch);
                    if (left < -3 || left + pitch * 8 > width + 3) continue;
                    if (!CheckLine(row, 1, width, left, pitch, out left, out double step, soft)) continue;
                    int side = (int)Math.Round(step * 8);
                    if (side < minimum - 2 || !checkedColumns.Add((left, side, y / side))) continue;
                    int probeX = left + (int)(step * (soft ? 3.10 : 0.12));
                    if ((uint)probeX >= (uint)width) continue;
                    for (int v = Math.Max(soft ? 3 : 1, y - side); v < Math.Min(height - (soft ? 2 : 0), y + side); v += soft ? 3 : 1)
                    {
                        byte* col = data + probeX;
                        if (soft ? Math.Abs(col[(v + 2) * stride] - col[(v - 3) * stride]) < 18 :
                            Math.Abs(col[v * stride] - col[(v - 1) * stride]) < 12) continue;
                        int top = (int)Math.Round(v - step);
                        if (top < -3 || top + side > height + 3) continue;
                        if (!CheckLine(col, stride, height, top, step, out top, out double vertical, soft)) continue;
                        int size = (int)Math.Round((step + vertical) * 4);
                        if (Math.Abs(step - vertical) > 1 || size < minimum - 2 || size > Math.Min(width, height) + 2) continue;
                        if (left < -2 || top < -2 || left + size > width + 6 || top + size > height + 6) continue;
                        size = Math.Min(size, Math.Min(width, height));
                        var board = soft
                            ? new Rect(Math.Clamp(left, 0, width - size), Math.Clamp(top, 0, height - size), size, size)
                            : Refine(data, stride, width, height, left, top, size);
                        if (board.Width < minimum) continue;
                        if (!checkedTiles.Add(board)) continue;
                        if (CheckSquares(data, stride, board, soft)) found.Add(board);
                    }
                }
            }
        }
        if (soft) return found.ToArray();
        // A seamless 16x16 checker pattern also contains many sliding 8x8
        // windows. Anchor to its upper left, then tile without overlap.
        var tiles = new List<Rect>();
        foreach (var board in found.OrderBy(r => r.Y).ThenBy(r => r.X))
            if (!tiles.Any(r => Overlaps(r, board))) tiles.Add(board);
        return tiles.Select(r => new Rect(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height)).ToArray();
    }

    private static unsafe Rect Refine(byte* data, int stride, int width, int height, int left, int top, int size)
    {
        int Edge(int expected, int across, int length, int step, int crossStep)
        {
            int best = Math.Clamp(expected, 0, length), bestScore = -1;
            for (int p = Math.Max(0, expected - 3); p <= Math.Min(length, expected + 3); p++)
            {
                int votes = 0;
                for (int i = 0; i < 8; i++)
                {
                    int offset = (across + (int)((i + .16) * size / 8)) * crossStep;
                    if (p == 0 || p == length ||
                        Math.Abs(data[offset + p * step] - data[offset + (p - 1) * step]) >= 12) votes++;
                }
                int score = votes * 5 - Math.Abs(p - expected);
                if (score > bestScore) { bestScore = score; best = p; }
            }
            return best;
        }
        int x = Edge(left, top, width, 1, stride);
        int y = Edge(top, left, height, stride, 1);
        int w = Edge(left + size, top, width, 1, stride) - x;
        int h = Edge(top + size, left, height, stride, 1) - y;
        int side = Math.Min(w, h);
        if (Math.Abs(w - h) > 3 || side < MinSide || x + side > width || y + side > height) return default;
        return new Rect(x, y, side, side);
    }

    private static bool Overlaps(Rect a, Rect b)
    {
        Rect overlap = a & b;
        return overlap.Width > 3 && overlap.Height > 3;
    }

    private static unsafe bool CheckLine(byte* line, int stride, int length, int start, double pitch,
        out int adjusted, out double step, bool soft)
    {
        adjusted = start;
        step = pitch;
        int previous = 0, hits = 0, sum = 0, slope = 0, weight = 0, missing = 0;
        for (int i = 1; i < 8; i++)
        {
            int p = (int)Math.Round(start + i * pitch);
            int best = 0, edge = 0;
            for (int d = -3; d <= 3; d++)
            {
                int q = p + d;
                if (q < (soft ? 3 : 1) || q >= length - (soft ? 2 : 0)) continue;
                int delta = soft ? line[(q + 2) * stride] - line[(q - 3) * stride] :
                    line[q * stride] - line[(q - 1) * stride];
                if (Math.Abs(delta) > Math.Abs(best)) { best = delta; edge = q; }
            }
            if ((i & 1) != 0) best = -best;
            if (Math.Abs(best) < 12 || previous * best < 0)
            {
                if (++missing > 1) return false;
                continue;
            }
            previous = best;
            hits++;
            sum += edge;
            slope += (i - 4) * edge;
            weight += i - 4;
        }
        // Recover the outer edges from the internal boundaries, including
        // fractional square widths at non-integral browser zoom levels.
        step = (slope - weight * (double)sum / hits) / (28 - weight * weight - weight * (double)weight / hits);
        adjusted = (int)Math.Round((sum - weight * step) / hits - 4 * step);
        return Math.Abs(step - pitch) <= 1 && adjusted >= -2 && adjusted + step * 8 <= length + 2;
    }

    internal static unsafe bool StillVisible(Mat frame, Rect tile)
    {
        if (tile.Width < MinSide || tile.Width != tile.Height || tile.Left < 0 || tile.Top < 0 ||
            tile.Right > frame.Width || tile.Bottom > frame.Height) return false;
        using var crop = new Mat(frame, tile);
        using var gray = new Mat();
        if (crop.Channels() == 1) crop.CopyTo(gray);
        else Cv2.CvtColor(crop, gray, crop.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        return CheckSquares(gray.DataPointer, (int)gray.Step(), new Rect(0, 0, tile.Width, tile.Height));
    }

    private static unsafe bool CheckSquares(byte* data, int stride, Rect board, bool approximate = false)
    {
        // A seam can have the same rhythm as the checkerboard even when
        // its colors only match on one side of the apparent outer squares.
        int outerEdges = 0;
        for (int i = 0; i < 8; i++)
        {
            int scan = (int)((i + .16) * board.Width / 8);
            int near = (int)(.18 * board.Width / 8);
            int far = (int)(.82 * board.Width / 8);
            int x = board.X + scan, y = board.Y + scan;
            if (Math.Abs(data[y * stride + board.Left + near] - data[y * stride + board.Left + far]) <= 16) outerEdges++;
            if (Math.Abs(data[y * stride + board.Right - near] - data[y * stride + board.Right - far]) <= 16) outerEdges++;
            if (Math.Abs(data[(board.Top + near) * stride + x] - data[(board.Top + far) * stride + x]) <= 16) outerEdges++;
            if (Math.Abs(data[(board.Bottom - near) * stride + x] - data[(board.Bottom - far) * stride + x]) <= 16) outerEdges++;
        }
        if (outerEdges < (approximate ? 12 : 20)) return false;
        // Every rank and file must have both board colors in the right phase.
        Span<int> samples = stackalloc int[64];
        Span<int> levels = stackalloc int[64];
        for (int r = 0; r < 8; r++)
        for (int f = 0; f < 8; f++)
        {
            int x = board.X + (int)((f + .14) * board.Width / 8);
            int x2 = board.X + (int)((f + .86) * board.Width / 8);
            int y = board.Y + (int)((r + .14) * board.Height / 8);
            int y2 = board.Y + (int)((r + .86) * board.Height / 8);
            int a = data[y * stride + x], b = data[y * stride + x2], c = data[y2 * stride + x2];
            int value = a + b + c - Math.Max(a, Math.Max(b, c)) - Math.Min(a, Math.Min(b, c));
            samples[r * 8 + f] = value;
            levels[((r + f) & 1) * 32 + r * 4 + f / 2] = value;
        }
        levels[..32].Sort();
        levels[32..].Sort();
        int contrast = Math.Abs(levels[16] - levels[48]);
        if (contrast < 12) return false;
        int tolerance = approximate ? Math.Clamp(contrast / 2, 14, 42) : Math.Clamp(contrast / 3, 8, 24);
        Span<int> files = stackalloc int[8];
        files.Clear();
        int matches = 0;
        for (int r = 0; r < 8; r++)
        {
            int rank = 0;
            for (int f = 0; f < 8; f++)
            {
                if (Math.Abs(samples[r * 8 + f] - levels[16 + ((r + f) & 1) * 32]) > tolerance) continue;
                files[f]++;
                matches++;
                rank++;
            }
            if (rank < 4) return false;
        }
        foreach (int file in files)
            if (file < 4) return false;
        return matches >= (approximate ? 44 : 50);
    }

    internal static double Distance(Rect r, PixelPoint mouse)
    {
        int dx = Math.Max(0, Math.Max(r.Left - mouse.X, mouse.X - r.Right));
        int dy = Math.Max(0, Math.Max(r.Top - mouse.Y, mouse.Y - r.Bottom));
        return Math.Sqrt((double)dx * dx + (double)dy * dy);
    }

    internal static Rect? Nearest(IEnumerable<Rect> boards, PixelPoint mouse, Rect? active = null)
    {
        Rect? nearest = null;
        double best = double.PositiveInfinity;
        foreach (var board in boards)
        {
            double distance = Distance(board, mouse);
            if (distance < best || (distance == best && board == active))
            {
                best = distance;
                nearest = board;
            }
        }
        return nearest;
    }

    // Keep an exact tie on the current board. Brief passages through other
    // tiles while crossing a grid do not initiate speculative FEN requests.
    internal sealed class Focus
    {
        private Rect? _pending;
        private long _since;
        private PixelPoint? _gap;
        private long _gapSince;
        private bool _gapChecked;

        public void Cancel()
        {
            _pending = null;
            _gap = null;
        }

        // A preview can open under the pointer without changing the window
        // bounds or the old board. Refresh once when resting on unmapped space.
        public bool NeedsPreviewScan(Rect[] boards, PixelPoint mouse, long now, long scannedAt)
        {
            if (boards.Length == 0) return false;
            foreach (var board in boards)
            {
                if (!board.Contains(mouse.X, mouse.Y)) continue;
                _gap = null;
                return false;
            }
            if (_gap is not PixelPoint start || Math.Abs(mouse.X - start.X) > 24 || Math.Abs(mouse.Y - start.Y) > 24)
            {
                _gap = mouse;
                _gapSince = now;
                _gapChecked = false;
            }
            if (_gapChecked || now - _gapSince < 85 || now - scannedAt < 280) return false;
            _gapChecked = true;
            return true;
        }

        public Rect? Poll(Rect[] boards, Rect active, PixelPoint mouse, long now)
        {
            var nearest = Nearest(boards, mouse, active);
            if (nearest is not Rect next || next == active ||
                (boards.Contains(active) && Distance(next, mouse) > 0 &&
                 Distance(active, mouse) - Distance(next, mouse) < 4))
            {
                _pending = null;
                return null;
            }
            if (next != _pending)
            {
                _pending = next;
                _since = now;
                return null;
            }
            return now - _since >= 90 ? next : null;
        }
    }

    internal static Rectangle ToolbarAnchor(Rect active, Rect[] boards, Rectangle window, int width, int height)
    {
        int x = Math.Clamp(active.X + (active.Width - width) / 2, window.Left, Math.Max(window.Left, window.Right - width));
        bool Fits(int y, int margin)
        {
            if (y < window.Top || y + height > window.Bottom) return false;
            foreach (var b in boards)
                if (b.Left < x + width && b.Right > x && b.Top - margin < y + height && b.Bottom + margin > y) return false;
            return true;
        }
        // Prefer leaving one text line for player names and clocks.
        foreach (int margin in new[] { height * 7 / 8, 4 })
        {
            int above = active.Top - height - margin;
            int below = active.Bottom + margin;
            if (Fits(above, margin)) return new Rectangle(x, above, width, height);
            // A wide toolbar can span a neighboring row in a staggered
            // gallery. Move just beyond that row before falling back.
            int rowTop = above;
            foreach (var b in boards.OrderByDescending(b => b.Top))
                if (b.Left < x + width && b.Right > x && b.Top - margin < rowTop + height && b.Bottom + margin > rowTop)
                    rowTop = b.Top - height - margin;
            if (Fits(rowTop, margin)) return new Rectangle(x, rowTop, width, height);
            if (Fits(below, margin)) return new Rectangle(x, below, width, height);
            if (Fits(window.Top, margin)) return new Rectangle(x, window.Top, width, height);
            if (Fits(window.Bottom - height, margin)) return new Rectangle(x, window.Bottom - height, width, height);
        }
        return new Rectangle(x, window.Top, width, height);
    }
}
