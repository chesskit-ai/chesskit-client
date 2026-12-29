namespace ChessKit;

public sealed partial class SettingsToolbarForm
{
    private StripAppearance _strip = new();
    internal HudAppearance HudStyle { get; private set; } = new();
    private static readonly (string Key, string Label)[] StripOptions =
    [
        ("BoardFlipped", "Flip board"), ("Markers", "Move display"), ("AutoMove", "Auto Move"),
        ("ShowEvalBar", "Evaluation"), ("ShowEngineLines", "Engine lines"), ("CoachMode", "Coach"),
        ("AnalysisBoard", "Studio"), ("Hud", "Debug HUD")
    ];

    // Mouse with a play triangle, and two independent move vectors.
    private static readonly string[] AutoSymbol =
        ["M12 21H9a6 6 0 0 1-6-6V9a6 6 0 0 1 12 0v1", "M9 3v5", "M14 11l8 5-8 5z"];
    private static readonly string[] MoveSymbol =
        ["M3 16 15 4", "M7 4h8v8", "M10 21 21 10", "M15 10h6v6"];

    private void ApplyStripOpacity()
    {
        if (IsHandleCreated)
            SetLayeredWindowAttributes(Handle, 0, (byte)(_isExpanded ? 255 : (int)Math.Round(_strip.Alpha * 2.55)), LWA_ALPHA);
    }

    private bool HandleDisplayChoice(string key, int value)
    {
        switch (key)
        {
            case "StripPreset":
                _strip = _strip with { Preset = value, Tools = value == 0 ? 2 : 255 };
                _toolbarNetworkStatsEnabled = value == 2;
                SettingChanged?.Invoke("ToolbarNetworkStatsEnabled", _toolbarNetworkStatsEnabled);
                break;
            case "StripStyle": _strip = _strip with { Style = value }; break;
            case "StripReset":
                _strip = new();
                _toolbarNetworkStatsEnabled = false;
                SettingChanged?.Invoke("ToolbarNetworkStatsEnabled", false);
                break;
            case "ShowHud": ToggleDebugHud(); return true;
            case "HudSide": HudStyle = HudStyle with { Corner = (HudStyle.Corner & 2) + value }; break;
            case "HudEdge": HudStyle = HudStyle with { Corner = (HudStyle.Corner & 1) + 2 * value }; break;
            case "HudMonitor": HudStyle = HudStyle with { Monitor = value }; break;
            case "HudTheme": HudStyle = HudStyle with { Theme = value }; break;
            case "HudReset": HudStyle = new(); break;
            default:
                if (key.StartsWith("Tool:") && int.TryParse(key.AsSpan(5), out int tool))
                    _strip = _strip with { Tools = _strip.Tools ^ (1 << tool) };
                else if (key.StartsWith("Data:") && int.TryParse(key.AsSpan(5), out int data))
                    HudStyle = HudStyle with { Rows = HudStyle.Rows ^ (1 << data) };
                else return false;
                break;
        }
        SaveAppSettings();
        if (_settingsTab == 5) SettingChanged?.Invoke("HudAppearance", HudStyle);
        ApplyStripOpacity();
        Invalidate();
        return true;
    }

    private bool UpdateDisplaySlider(SettingRow row, float position)
    {
        int n = row.Min + (int)Math.Round(position * (row.Max - row.Min));
        switch (row.Key)
        {
            case "StripScale": _strip = _strip with { Scale = n }; break;
            case "StripAlpha": _strip = _strip with { Alpha = n }; break;
            case "HudX": HudStyle = HudStyle with { X = n }; break;
            case "HudY": HudStyle = HudStyle with { Y = n }; break;
            case "HudWidth": HudStyle = HudStyle with { Width = n }; break;
            case "HudSpacing": HudStyle = HudStyle with { Spacing = n }; break;
            case "HudSize": HudStyle = HudStyle with { Scale = n }; break;
            case "HudAlpha": HudStyle = HudStyle with { Alpha = n }; break;
            default: return false;
        }
        _engineSettingsDirty = true;
        if (_settingsTab == 5) SettingChanged?.Invoke("HudAppearance", HudStyle);
        return true;
    }

    private int PackTools()
    {
        int x = PaddingX;
        foreach (var b in _buttons)
        {
            int option = -1;
            for (int i = 0; i < StripOptions.Length; i++)
                if (StripOptions[i].Key == b.SettingKey) { option = i; break; }
            if (!_isExpanded && option >= 0 && !_strip.Shows(option))
            {
                b.Bounds = b.Packed = Rectangle.Empty;
                continue;
            }
            int width = b.NaturalBounds.Width;
            if (!_isExpanded && _strip.Preset == 0 && b.SettingKey is "White" or "Black" or "Both")
                width = 29;
            b.Packed = new Rectangle(x, b.NaturalBounds.Y, width, ToolSize);
            x += width + b.Gap;
        }
        return _buttons[^1].Packed.Right;
    }

    private static void DrawBoardSymbol(Graphics g, Rectangle r, Color ink)
    {
        int cell = Math.Min(5, (r.Width - 2) / 4);
        if (cell <= 0) return;
        var bounds = Center(r, cell * 4, cell * 4);
        using var squares = new SolidBrush(ink);
        using var edge = new Pen(ink);
        for (int i = 0; i < 16; i++)
            if ((i + i / 4) % 2 == 0)
                g.FillRectangle(squares, bounds.X + i % 4 * cell, bounds.Y + i / 4 * cell, cell, cell);
        g.DrawRectangle(edge, bounds);
    }
}
