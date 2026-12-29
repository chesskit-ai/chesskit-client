namespace ChessKit;

internal sealed record StripAppearance(int Preset = 1, int Scale = 100, int Alpha = 98, int Style = 0, int Tools = 255)
{
    internal static StripAppearance Read(AppSettings s) => new(Math.Clamp(s.StripPreset, 0, 2),
        Math.Clamp(s.StripScale,75,140), Math.Clamp(s.StripOpacity,40,100), Math.Clamp(s.StripStyle,0,2), s.StripTools & 255);
    internal bool Shows(int index) => (Tools & (1 << index)) != 0;
    internal void Save(AppSettings s)
    {
        s.StripPreset = Preset;
        s.StripScale = Scale;
        s.StripOpacity = Alpha;
        s.StripStyle = Style;
        s.StripTools = Tools;
    }
}

internal sealed record HudAppearance(int Corner = 1, int Alpha = 88, int Width = 276, int Scale = 100,
    int X = 18, int Y = 18, int Rows = 0x7ff, int Spacing = 24, int Theme = 0, int Monitor = 0)
{
    internal static readonly string[] Labels = ["Frame rate", "Positions per second", "Last move latency",
        "Capture mode", "Engine", "Execution", "Transport", "Tracking", "Board", "Analysis", "Move markers",
        "Mirror", "Last event", "Engine FEN"];
    internal bool Shows(int index) => (Rows & (1 << index)) != 0;
    internal static HudAppearance Read(AppSettings s) => new(Math.Clamp(s.HudCorner,0,3),
        Math.Clamp(s.HudOpacity,30,100), Math.Clamp(s.HudWidth,210,500), Math.Clamp(s.HudScale,80,145),
        Math.Clamp(s.HudMarginX,0,480), Math.Clamp(s.HudMarginY,0,480), s.HudRows & 0x3fff,
        Math.Clamp(s.HudSpacing,20,36), Math.Clamp(s.HudTheme,0,2), Math.Clamp(s.HudMonitor,0,1));

    internal void Save(AppSettings s)
    {
        s.HudCorner = Corner;
        s.HudOpacity = Alpha;
        s.HudWidth = Width;
        s.HudScale = Scale;
        s.HudMarginX = X;
        s.HudMarginY = Y;
        s.HudRows = Rows;
        s.HudSpacing = Spacing;
        s.HudTheme = Theme;
        s.HudMonitor = Monitor;
    }
}
