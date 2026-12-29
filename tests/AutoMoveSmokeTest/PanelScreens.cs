using System.Collections;
using System.Drawing.Imaging;
using System.Reflection;
using ChessKit;

internal static partial class Program
{
    private static void TestPanelScreens(string directory)
    {
        Directory.CreateDirectory(directory);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags stat = BindingFlags.Static | BindingFlags.NonPublic;
        using var form = new SettingsToolbarForm();
        _ = form.Handle;
        var type = form.GetType();
        object? Call(string name, params object[] args) => type.GetMethod(name, flags)!.Invoke(form,args);
        void Set(string name, object? value) => type.GetField(name,flags)!.SetValue(form,value);
        T Get<T>(string name) => (T)type.GetField(name,flags)!.GetValue(form)!;
        T Prop<T>(object target,string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;
        int Constant(string name) => (int)type.GetField(name,stat)!.GetRawConstantValue()!;
        Rectangle Box(string name, params object[] args) => (Rectangle)Call(name,args)!;
        var manager = Get<EngineManager>("_engineManager");
        Set("_appSettingsManager",null);
        Set("_isExpanded",true);
        Set("_autoMoveMode",AutoMoveMode.FullAuto);
        Set("_autoTiming",new AutoMoveTiming(true,350,true,2000,6000,500));
        Set("_eloLimitEnabled",true);
        Set("_lastLatencyMs",39L);
        Set("_signalBars",5);
        form.SyncVisionConnectionState(BoardVisionConnectionState.Connected);
        form.SyncAnalysisState("BOTH");
        int header = Constant("TabHeight"), footer = Constant("StripHeight");
        int cases = 0, frames = 0;
        var screens = new (int W,int H,int Dpi)[]
        {
            (1920,1080,96), (1366,768,120), (1280,720,144), (1600,900,168),
            (3840,2160,192), (1024,768,144), (800,600,96), (640,480,120),
            (480,800,120), (360,640,96), (320,520,96), (768,1024,192),
            (752,500,96), (751,500,96), (1920,1080,192), (1280,800,192),
            (384,640,96), (400,640,96), (640,360,144), (2560,1440,192)
        };
        try
        {
            foreach (bool licensed in new[]{ true,false })
            {
                BuildLimits.SetLicensedAccessor(() => licensed);
                Set("_isFreeLimited",!licensed);
                Set("_freeMovesRemaining",8);
                Set("_toolbarNetworkStatsEnabled",!licensed);
                Set("_coachModeEnabled",!licensed);
                foreach (var (w,h,dpi) in screens)
                foreach (bool dock in new[]{false,true})
                {
                    bool local = licensed && !dock && w > 500;
                    string name = local ? "Stockfish Universal" : "Human (server)";
                    Set("_selectedEngineName",name);
                    typeof(EngineManager).GetField("_currentEngine",flags)!.SetValue(manager,
                        new EngineInfo { Name = name, Source = local ? EngineSource.Local : EngineSource.Remote });
                    var screen = new Rectangle(dock ? -w : 0,0,w,h-40);
                    float scale = (float)type.GetMethod("PanelScale",stat)!.Invoke(null,[dpi,screen.Size])!;
                    Set("_panelScale",scale);
                    Set("_isDockedToWindow",dock);
                    int inset = dock ? 8 : 0;
                    Set("_dockedContentOffsetX",inset);
                    int Px(int units) => (int)Math.Round(units * scale,MidpointRounding.AwayFromZero);
                    var target = new Rectangle(screen.Left-20,-12,Px(Constant("PanelWidth")+2*inset),1);
                    int tabCount = ((Array)type.GetField("SettingsTabs",stat)!.GetValue(null)!).Length;
                    for (int tab=0;tab<tabCount;tab++)
                    {
                        string id = $"{w}x{h}-{dpi}-{(dock?"dock":"float")}-{(licensed?"full":"free")}-{tab}";
                        Set("_settingsTab",tab);
                        Set("_expandedScrollOffset",0);
                        var bounds = Box("FitToolbar",target,screen);
                        Check(screen.Contains(bounds),$"Panel outside work area: {id}");
                        form.ClientSize = bounds.Size;
                        var logical = Box("GetLogicalClientRectangle");
                        int width = logical.Width-2*inset, view = logical.Height-footer;
                        int max = (int)Call("GetMaxExpandedScrollOffset")!;
                        var rows = ((IEnumerable)Call("PanelRows")!).Cast<object>().ToArray();
                        var seen = new HashSet<object>();
                        var last = Rectangle.Empty;
                        for (int t=0;t<tabCount;t++)
                        {
                            var rect = Box("TabBounds",t);
                            Check(rect.Left >= last.Right && rect.Right <= width && rect.Bottom <= header,"Invalid tabs " + id);
                            last = rect;
                        }
                        var covered = new List<Rectangle>();
                        using var bitmap = new Bitmap(bounds.Width,bounds.Height);
                        bitmap.SetResolution(dpi,dpi);
                        using var g = Graphics.FromImage(bitmap);
                        void Paint(int scroll)
                        {
                            Set("_expandedScrollOffset",scroll);
                            g.Clear(form.BackColor);
                            using var args = new PaintEventArgs(g,form.ClientRectangle);
                            var state = g.Save();
                            Call("OnPaint",args);
                            g.Restore(state);
                            frames++;
                            if ((licensed && !dock || !licensed && dock) && (scroll == 0 || scroll == max))
                                bitmap.Save(Path.Combine(directory,id+(scroll == 0 ? "" : "-end")+".png"),ImageFormat.Png);
                            var scrollTrack = Box("GetExpandedScrollbarTrackRect");
                            Check(scrollTrack.IsEmpty == (max == 0),"Scrollbar " + id);
                            if (max > 0) Check(scrollTrack.Contains(Box("GetExpandedScrollbarThumbRect")),"Thumb " + id);
                            foreach (var row in rows)
                            {
                                var box = Prop<Rectangle>(row,"Bounds");
                                var key = Prop<string>(row,"Key");
                                if (scroll == 0)
                                {
                                    Check(!covered.Any(b=>b.IntersectsWith(box)) && box.X >= 0 &&
                                        box.Right <= (scrollTrack.IsEmpty ? width : scrollTrack.Left), $"Overlap: {id} {key}");
                                    covered.Add(box);
                                    bool note = Prop<object>(row,"Kind").ToString() == "Note";
                                    var label = note ? box : Box("LabelBounds",row);
                                    var text = Prop<string>(row,"Label");
                                    bool heading = key.StartsWith("Section:");
                                    using var title = new Font("Segoe UI Semibold",16,FontStyle.Regular,GraphicsUnit.Pixel);
                                    var font = heading ? title : Get<Font>("_labelFont");
                                    var size = g.MeasureString(text,font,label.Width);
                                    Check(box.Contains(label) && size.Height <= label.Height &&
                                        (box.Height >= 54 || g.MeasureString(text,font).Width <= label.Width+1),
                                        $"Label: {id} {text} in {label}, measured {size} / {g.MeasureString(text,font)}");
                                    if (heading) continue;
                                    if (!note)
                                    {
                                    var control = Box("ControlBounds",row);
                                    Check(box.Contains(control) && (control.X == box.X || !label.IntersectsWith(control)), $"Control: {id} {key}");
                                    var value = Get<Font>("_buttonFont");
                                    var kind = Prop<object>(row,"Kind").ToString();
                                    if (kind == "Slider")
                                    {
                                        var track = Box("SliderTrack",row);
                                        Check(control.Contains(track) && track.Width >= 48 && track.Right+8 < box.Right-69,"Slider " + id + key);
                                        var number = Prop<string?>(row,"Text") ?? Prop<int>(row,"Value").ToString();
                                        Check(g.MeasureString(number,value).Width <= 69,"Slider text " + id + number);
                                    }
                                    if (kind == "Choice")
                                    {
                                        var options = Prop<string[]>(row,"Options");
                                        for (int i=0;i<options.Length;i++)
                                        {
                                            var segment = Box("Segment",row,i);
                                            Check(control.Contains(segment) && g.MeasureString(options[i],value).Width <= segment.Width+1,
                                                $"Segment: {id} {options[i]}, {segment}, {g.MeasureString(options[i],value)}");
                                        }
                                    }
                                    if (kind == "Action" && Prop<string?>(row,"Text") is string field)
                                        Check(g.MeasureString(field,value).Width <= control.Width-39,$"Field: {id} {field} in {control}");
                                    }
                                }
                                if (key.StartsWith("Section:")) continue;
                                if (box.Top-scroll < header || box.Bottom-scroll > view)
                                {
                                    if (box.Bottom-scroll > header && box.Top-scroll < view)
                                    {
                                        var pointInRow = new Point(box.X + 2,Math.Max(header,box.Y-scroll));
                                        Check(Call("PanelHover",pointInRow,new Point(pointInRow.X,pointInRow.Y+scroll)) == null,
                                            $"Hidden row responds to mouse: {id} {key}");
                                    }
                                    continue;
                                }
                                seen.Add(row);
                                if (Prop<object>(row,"Kind").ToString()=="Note") continue;
                                var r = Box("ControlBounds",row);
                                var px = new Point(Px(inset+r.X+r.Width/2),Px(r.Y+r.Height/2-scroll));
                                var content = (Point)Call("GetExpandedContentHitTestPoint",px)!;
                                var point = (Point)Call("GetToolbarHitTestPoint",px)!;
                                Check(r.Contains(content) && (string?)Call("PanelHover",point,content) ==
                                    (Prop<bool>(row,"Enabled") ? key : null), $"Hit: {id} {key} {px} {content}");
                            }
                            int right = 0;
                            foreach (object button in Get<IEnumerable>("_buttons"))
                            {
                                var b = Prop<Rectangle>(button,"Bounds");
                                Check(b.Left >= right && b.Right <= width && b.Top >= view && b.Bottom <= logical.Height, $"Footer: {id} {b}");
                                right = b.Right;
                            }
                            foreach (string field in new[]{"_dotHitRect","_signalBarsHitRect","_freeChipHitRect","_freeReadMoreHitRect"})
                            {
                                var b = Get<Rectangle>(field);
                                Check(b.IsEmpty || b.Left >= right && b.Right <= width && b.Top >= view && b.Bottom <= logical.Height,
                                    $"Metrics: {id} {field} {b} right={right}");
                            }
                        }
                        Paint(0);
                        while ((bool)Call("ScrollExpandedContent",Constant("ExpandedScrollStep"))!)
                            Paint(Get<int>("_expandedScrollOffset"));
                        Check(Get<int>("_expandedScrollOffset")==max,"Failed to scroll to end " + id);
                        int actions=rows.Count(row=>!Prop<string>(row,"Key").StartsWith("Section:"));
                        Check(seen.Count == actions, $"Unreachable rows: {id} {seen.Count} of {actions}");
                        int next = (tab+1)%tabCount;
                        var button = Box("TabBounds",next);
                        int x = Px(inset+button.X+button.Width/2), yClick = Px(button.Y+button.Height/2);
                        foreach (int msg in new[]{0x201,0x202})
                            Call("WndProc",Message.Create(form.Handle,msg,IntPtr.Zero,(IntPtr)((yClick<<16) | x)));
                        Check(Get<int>("_settingsTab")==next && Get<int>("_expandedScrollOffset")==0,"Tab click " + id);
                        cases++;
                    }
                }
            }
        }
        finally { BuildLimits.SetLicensedAccessor(() => false); }
        Console.WriteLine($"{cases} layouts, {frames} frames across {screens.Length} work areas");
    }
}
