using System.Drawing.Drawing2D;

namespace ChessKit;

public enum ArrowShape { Classic, Dart, Open }

internal readonly record struct RankColors(int First, int Second, int Third, int Fourth, int Fifth, int Sixth)
{
    internal static readonly RankColors Spectrum = new(0x00A579,0xEFD13D,0xEA4556,0x1385FF,0x985DE0,0xFF842F);
    internal static RankColors Solid(int rgb) => new(rgb,rgb,rgb,rgb,rgb,rgb);
    internal int this[int rank] => rank switch
    {
        2 => Second, 3 => Third, 4 => Fourth, 5 => Fifth, >= 6 => Sixth, _ => First
    };
    internal RankColors Set(int rank, int rgb) => rank switch
    {
        1 => this with { First=rgb }, 2 => this with { Second=rgb }, 3 => this with { Third=rgb },
        4 => this with { Fourth=rgb }, 5 => this with { Fifth=rgb }, 6 => this with { Sixth=rgb },
        _ => Solid(rgb)
    };
    internal string Encode() => $"{First:X6},{Second:X6},{Third:X6},{Fourth:X6},{Fifth:X6},{Sixth:X6}";
    internal static RankColors? Decode(string? text)
    {
        if (text?.Split(',') is not { Length:6 } parts) return null;
        var result = default(RankColors);
        for (int i=0;i<6;i++)
        {
            if (parts[i].Length!=6 || !int.TryParse(parts[i],System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture,out int rgb)) return null;
            result=result.Set(i+1,rgb);
        }
        return result;
    }

    internal static Color Ink(int rgb,bool overlay=false) =>
        Color.FromArgb(unchecked((int)0xFF000000) | (overlay && rgb==0xFF00FF ? 0xFF00FE : rgb));
}

internal readonly record struct ArrowAppearance(ArrowShape Shape, int Rgb, int Size, int Head, int Opacity,
    RankColors? Overrides = null, bool ShowDepth = true)
{
    internal static readonly ArrowAppearance Default = new(ArrowShape.Classic, 0x265484, 100, 100, 30);

    internal ArrowAppearance Normalize() => new(
        Enum.IsDefined(Shape) ? Shape : Default.Shape,
        Rgb is >= 0 and <= 0xFFFFFF ? Rgb : Default.Rgb,
        Math.Clamp(Size, 40, 160), Math.Clamp(Head, 50, 150), Math.Clamp(Opacity, 10, 100), Overrides, ShowDepth);

    internal RankColors Colors => Overrides ?? RankColors.Solid(Rgb);
    internal Color Ink => RankColors.Ink(Colors.First);

    // GDI window transparency uses exact magenta as a cutout, not as ink.
    internal Color OverlayInk => RankColors.Ink(Colors.First,true);

    internal static ArrowAppearance Read(AppSettings settings) =>
        new ArrowAppearance(settings.ArrowShape, settings.ArrowRgb, settings.ArrowSize,
            settings.ArrowHead, settings.ArrowOpacity, RankColors.Decode(settings.ArrowRankColors), settings.ShowArrowDepth).Normalize();

    internal void Write(AppSettings settings)
    {
        settings.ArrowShape = Shape;
        settings.ArrowRgb = Rgb;
        settings.ArrowSize = Size;
        settings.ArrowHead = Head;
        settings.ArrowOpacity = Opacity;
        settings.ArrowRankColors = Overrides?.Encode() ?? "";
        settings.ShowArrowDepth = ShowDepth;
    }

    // Same geometry on the preview and both boards. Only the overlay uses
    // window opacity; painting alpha onto a color key would leave purple edges.
    internal void Draw(Graphics g, PointF start, PointF end, float square, float prominence,
        bool overlay = false, int rank = 1, bool shorten = false)
    {
        float dx = end.X - start.X, dy = end.Y - start.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1 || square <= 0) return;
        // Chessground's standard 10/64-square stroke, round cap and 4:3 marker.
        // Scale the entire marker together, even on adjacent squares.
        float thickness = square / 64f * ArrowRankScale.Lerp(4, 10, prominence) * Size / 100f;
        float unit = Math.Min(length / 4f, thickness * Head / 100f);
        float half = unit * 2f, tip = unit * 3f;
        length += unit * .95f - square * (shorten ? 20 : 10) / 64f;
        float shaft = Shape == ArrowShape.Open ? thickness * .66f : thickness;
        Color ink = RankColors.Ink(Colors[rank],overlay);
        if (!overlay) ink = Color.FromArgb((int)Math.Round(Opacity * 2.55), ink);
        var saved = g.Save();
        try
        {
            g.TranslateTransform(start.X, start.Y);
            g.RotateTransform(MathF.Atan2(dy, dx) * 180f / MathF.PI);
            using var brush = new SolidBrush(ink);
            using var path = new GraphicsPath();
            float join = length - tip;
            if (Shape == ArrowShape.Open)
            {
                using var pen = new Pen(ink,shaft) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                path.AddLine(0,0,length,0);
                path.StartFigure();
                path.AddLines(new PointF[] { new(join,-half), new(length,0), new(join,half) });
                g.DrawPath(pen,path);
                return;
            }

            // Fill the head and shaft in one pass so they don't double the alpha.
            float neck = join + (Shape == ArrowShape.Dart ? tip * .38f : 0f);
            float r = shaft / 2;
            path.AddArc(-r,-r,shaft,shaft,90,180);
            path.AddLines(new PointF[] { new(neck,-r), new(join,-half), new(length,0),
                new(join,half), new(neck,r), new(0,r) });
            path.CloseFigure();
            g.FillPath(brush,path);
        }
        finally { g.Restore(saved); }
    }

    private static bool Crowded(MoveArrow arrow, IReadOnlyList<MoveArrow>? peers)
    {
        if (peers == null) return false;
        for (int i=0; i<peers.Count; i++)
        for (int j=0; j<i; j++)
        {
            var a=peers[i]; var b=peers[j];
            if (a.ToFile!=arrow.ToFile || a.ToRank!=arrow.ToRank || b.ToRank!=a.ToRank || b.ToFile!=a.ToFile) continue;
            if ((a.FromFile-b.ToFile)*(b.FromFile-b.ToFile)+(a.FromRank-b.ToRank)*(b.FromRank-b.ToRank)>0) return true;
        }
        return false;
    }

    internal (PointF Start, PointF End) DrawMove(Graphics g, Rectangle board, MoveArrow move, int total,
        float square, bool flipped, bool overlay = false, IReadOnlyList<MoveArrow>? peers = null)
    {
        PointF Center(int file, int rank) => new(board.X + ((flipped ? 7-file : file) + .5f) * board.Width / 8f,
            board.Y + ((flipped ? rank : 7-rank) + .5f) * board.Height / 8f);
        var a = Center(move.FromFile,move.FromRank);
        var b = Center(move.ToFile,move.ToRank);
        if (a == b) return (a,b);
        square = Math.Min(board.Width, board.Height) / 8f;
        var state = g.Save();
        try
        {
            g.SetClip(board, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Draw(g, a, b, square, ArrowRankScale.GetProminence(move.Strength,total),overlay,move.Strength, Crowded(move, peers));
        }
        finally { g.Restore(state); }
        return (a,b);
    }
}
