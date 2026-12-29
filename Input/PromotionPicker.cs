namespace ChessKit
{
    // Match all four symbols before allowing a choice. The menu order differs
    // between boards; an unrecognized theme is left for manual selection.
    internal static class PromotionPicker
    {
        private const int Size = 32;
        private const string Pieces = "qrbn";
        private static readonly Lazy<Template[]> White = new(() => Templates('w'));
        private static readonly Lazy<Template[]> Black = new(() => Templates('b'));
        private sealed record Template(char Piece, int[] Ink);

        internal static Rectangle Bounds(Rectangle board, Point destination, bool horizontal = false)
        {
            if (horizontal)
            {
                int height = (int)Math.Round(board.Height / 8.0);
                return new Rectangle(board.Left + board.Width / 4, board.Top - height, board.Width / 2, height);
            }
            int width = (int)Math.Round(board.Width / 8.0);
            int x = Math.Clamp(destination.X - width / 2, board.Left, board.Right - width);
            int y = destination.Y < board.Top + board.Height / 2 ? board.Top : board.Bottom - board.Height / 2;
            return new Rectangle(x, y, width, board.Height / 2);
        }

        internal static Point? Find(Bitmap image, AutoMoveObservation observation, Point destination, bool horizontal = false)
        {
            var strip = Bounds(observation.BoardBounds, destination, horizontal);
            if (image.Size != strip.Size || Math.Min(image.Width, image.Height) < 30 || observation.Move.Length != 5) return null;
            bool white = observation.Move[3] == '8';
            var templates = white ? White.Value : Black.Value;
            char desired = char.ToLowerInvariant(observation.Move[4]);
            using var small = new Bitmap(Size, Size * 4);
            using var g = Graphics.FromImage(small);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;

            // Normalize from the original capture: 2px of error can erase the
            // fine strokes of a white piece after downsampling. All four icons
            // must agree at the same offset and at the usual confidence.
            int step = Math.Clamp((int)Math.Round(Math.Min(image.Width, image.Height) / 64.0), 1, 3);
            int[] shifts = [0, -step, step, -2 * step, 2 * step];
            int? aligned = null;
            foreach (int dy in shifts)
            foreach (int dx in shifts)
            {
                g.Clear(Color.White);
                if (horizontal)
                {
                    for (int i = 0; i < 4; i++)
                        g.DrawImage(image, new Rectangle(0, i * Size, Size, Size),
                            new Rectangle(i * image.Width / 4 + dx, dy, image.Width / 4, image.Height), GraphicsUnit.Pixel);
                }
                else g.DrawImage(image, new Rectangle(0, 0, small.Width, small.Height),
                    new Rectangle(dx, dy, image.Width, image.Height), GraphicsUnit.Pixel);

                if (MatchStrip(small, white, templates, desired) is not int row) continue;
                if (dx == 0 && dy == 0) return Center(row);
                if (aligned.HasValue && aligned != row) return null;
                aligned = row;
            }
            return aligned.HasValue ? Center(aligned.Value) : null;

            Point Center(int row) => horizontal
                ? new Point(strip.Left + (int)((row + 0.5) * strip.Width / 4), strip.Top + strip.Height / 2)
                : new Point(destination.X, strip.Top + (int)((row + 0.5) * strip.Height / 4));
        }

        private static int? MatchStrip(Bitmap small, bool white, Template[] templates, char desired)
        {
            int seen = 0;
            double totalConfidence = 0;
            int? choice = null;
            for (int i = 0; i < 4; i++)
            {
                var mask = Mask(small, i, white);
                int count = mask.Count(v => v);
                if (count < 25 || count > 620) return null;
                var scores = new double[Pieces.Length];
                foreach (var template in templates)
                {
                    int overlap = 0;
                    foreach (int pixel in template.Ink)
                        if (mask[pixel]) overlap++;
                    int index = Pieces.IndexOf(template.Piece);
                    scores[index] = Math.Max(scores[index], 2.0 * overlap / (count + template.Ink.Length));
                }
                int best = 0;
                for (int k = 1; k < scores.Length; k++)
                    if (scores[k] > scores[best]) best = k;
                if (scores[best] < (white ? 0.55 : 0.77) || (seen & (1 << best)) != 0) return null;
                totalConfidence += scores[best];
                for (int k = 0; k < scores.Length; k++)
                    if (k != best && scores[best] - scores[k] < 0.035) return null;
                seen |= 1 << best;
                if (Pieces[best] == desired)
                    choice = i;
            }
            return totalConfidence / 4 >= (white ? 0.70 : 0.82) ? choice : null;
        }

        private static bool[] Mask(Bitmap bitmap, int row, bool white)
        {
            var mask = new bool[Size * Size];
            // Use the nearest empty area above the icon to normalize the
            // outline cutoff on a darker, hovered button.
            int background = 0;
            for (int x = 10; x < 22; x++)
            {
                var c = bitmap.GetPixel(x, row * Size + 2);
                background = Math.Max(background, Math.Max(c.R, Math.Max(c.G, c.B)));
            }
            int cutoff = Math.Clamp(background * (white ? 76 : 45) / 100, 54, 110);
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                // Exclude the dimmed board showing through round menu corners.
                int dx = 2 * x + 1 - Size, dy = 2 * y + 1 - Size;
                if (dx * dx + dy * dy > (Size - 2) * (Size - 2)) continue;
                var c = bitmap.GetPixel(x, row * Size + y);
                mask[y * Size + x] = Math.Max(c.R, Math.Max(c.G, c.B)) < cutoff;
            }
            return mask;
        }

        private static Template[] Templates(char side)
        {
            var templates = new List<Template>();
            foreach (char piece in Pieces)
            {
                string name = $"ChessKit.Assets.AnalysisBoardPieces.{side}{char.ToUpperInvariant(piece)}.png";
                using var stream = typeof(PromotionPicker).Assembly.GetManifestResourceStream(name);
                if (stream == null) return [];
                using var icon = new Bitmap(stream);
                using var cell = new Bitmap(Size, Size);
                using var g = Graphics.FromImage(cell);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                for (int inset = -1; inset <= 6; inset++)
                {
                    g.Clear(Color.White);
                    g.DrawImage(icon, inset, inset, Size - 2 * inset, Size - 2 * inset);
                    var mask = Mask(cell, 0, side == 'w');
                    templates.Add(new Template(piece, Enumerable.Range(0, mask.Length).Where(i => mask[i]).ToArray()));
                }
            }
            return templates.ToArray();
        }
    }
}
