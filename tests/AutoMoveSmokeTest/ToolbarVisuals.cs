using ChessKit;
using System.Collections;
using System.Drawing.Imaging;
using System.Reflection;

internal static partial class Program
{
    private static void TestToolbarVisuals(string directory)
    {
        Directory.CreateDirectory(directory);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        static void Set(object o, string key, object? value) => o.GetType().GetField(key, flags)!.SetValue(o, value);
        static T Get<T>(object o, string key) => (T)o.GetType().GetField(key, flags)!.GetValue(o)!;
        static object? Call(object o, string key, params object[] args) => o.GetType().GetMethod(key, flags)!.Invoke(o, args);
        static T Prop<T>(object o, string key) => (T)o.GetType().GetProperty(key)!.GetValue(o)!;
        void Save(Bitmap b, string name) => b.Save(Path.Combine(directory, name + ".png"), ImageFormat.Png);
        using var toolbar = new SettingsToolbarForm();
        _ = toolbar.Handle;
        Set(toolbar, "_appSettingsManager", null);
        var manager = Get<EngineManager>(toolbar, "_engineManager");
        var local = new EngineInfo { Name = "Stockfish Universal", Source = EngineSource.Local };
        Set(manager, "_currentEngine", local);
        toolbar.SyncAnalysisState("BOTH");
        toolbar.SyncVisionConnectionState(BoardVisionConnectionState.Connected);
        Set(toolbar, "_networkMetrics", new BoardVisionDetector.NetworkMetricsSnapshot("TCP", 28.39, 3.42, 30, 137));
        Set(toolbar, "_lastLatencyMs", 137L);
        Set(toolbar, "_signalBars", 5);
        Set(toolbar, "_isFreeLimited", false);
        Set(toolbar, "_toolbarNetworkStatsEnabled", false);
        var buttons = Get<IEnumerable>(toolbar,"_buttons").Cast<object>().ToArray();
        Check(buttons.Count(b=>Prop<string>(b,"SettingKey")=="Markers")==1 &&
            buttons.All(b=>Prop<string>(b,"SettingKey") is not ("MoveDisplayArrows" or "MoveDisplayPixels")),"Marker buttons");
        object Button(string key) => buttons.Single(b => Prop<string>(b, "SettingKey") == key);
        int Height() => (int)(typeof(SettingsToolbarForm).GetField("StripHeight", flags | BindingFlags.Static)?.GetValue(null) ?? 32);
        void Paint(string? file, int width = 0, bool dock = false, int dpi = 96)
        {
            int offset = dock ? 8 : 0;
            Set(toolbar, "_isDockedToWindow", dock);
            Set(toolbar, "_dockedContentOffsetX", offset);
            int w = width > 0 ? width : (int)Call(toolbar, "GetCollapsedToolbarWidth")!;
            toolbar.ClientSize = new Size(w + 2 * offset, Height());
            using var b = new Bitmap(toolbar.Width, toolbar.Height);
            b.SetResolution(dpi, dpi);
            using var g = Graphics.FromImage(b);
            g.Clear(toolbar.BackColor);
            Call(toolbar, "OnPaint", new PaintEventArgs(g,toolbar.ClientRectangle));
            if (file != null) Save(b, file);
            int right = 0;
            foreach (var button in buttons)
            {
                var r = Prop<Rectangle>(button, "Bounds");
                Check(r.Left >= right && r.Right <= w && r.Width > 0 && r.Top >= 0 && r.Bottom <= b.Height,
                    $"Bad {Prop<string>(button, "Tooltip")} at {r} in {w}");
                right = r.Right;
            }
            var boxes = new List<Rectangle>();
            foreach (string key in new[] {"_dotHitRect","_signalBarsHitRect","_freeChipHitRect","_freeReadMoreHitRect"})
            {
                var r = Get<Rectangle>(toolbar,key);
                if (r.IsEmpty) continue;
                Check(r.Left >= right && r.Right <= w && !boxes.Any(bx => bx.IntersectsWith(r)), $"Overlap {key}: {r} in {w}");
                boxes.Add(r);
            }
        }
        Paint("main");
        var oldExit = Prop<Rectangle>(Button("Exit"), "Bounds");
        toolbar.ShowTransientStatus("Connecting to engine", 20000);
        Paint("status");
        Check(Prop<Rectangle>(Button("Exit"), "Bounds") == oldExit, "Status moved the exit target");
        Call(toolbar, "RefreshTimedStatus", DateTime.UtcNow.AddMinutes(1), 0);
        Check(Get<string>(toolbar,"_transientStatusText") == "", "Message did not expire");
        Call(toolbar, "RefreshTimedStatus", DateTime.UtcNow, 17);
        Check(Get<int>(toolbar,"_displayedCooldown") == 17, "Countdown did not advance");
        Paint("normal");
        Set(toolbar, "_hoveredButton", Button("ShowEvalBar"));
        Call(toolbar, "OnMouseLeave", EventArgs.Empty);
        Check(Get<object?>(toolbar,"_hoveredButton") == null, "Hover did not reset");
        void Click(string key)
        {
            var r = Prop<Rectangle>(Button(key), "Bounds");
            var point = new Point(r.X + r.Width/2 + Get<int>(toolbar,"_dockedContentOffsetX"), r.Y + r.Height/2);
            foreach (int id in new[]{0x201,0x202})
                Call(toolbar,"WndProc",Message.Create(toolbar.Handle,id,IntPtr.Zero,(IntPtr)((point.Y<<16) | point.X)));
        }
        foreach (bool dock in new[]{ false, true })
        foreach (int width in new[]{420,740,848,1200})
        {
            Paint(null,width,dock);
            foreach (var key in new[]{"White","Black","Both"})
            {
                Click(key);
                Check(Prop<bool>(Button(key),"IsActive"), $"Click missed {key} at {width}");
                Check(new[]{"White","Black","Both"}.Count(k => Prop<bool>(Button(k),"IsActive")) == 1, "Multiple active sides");
            }
            Click("ShowEvalBar");
            Check(Prop<bool>(Button("ShowEvalBar"),"IsActive"),"Evaluation hit test");
            Click("ShowEvalBar");
        }
        var visibleEngines = Get<List<EngineInfo>>(manager, "_availableEngines");
        if (manager.LocalEngines.Count() == 0) visibleEngines.Insert(0, local);
        Set(manager, "_currentEngine", manager.LocalEngines.First());
        using (var menu = (ContextMenuStrip)Call(toolbar,"CreateEngineMenu",manager)!)
        {
            menu.Size = menu.GetPreferredSize(Size.Empty);
            menu.PerformLayout();
            menu.Items.OfType<ToolStripMenuItem>().First(b => b.Enabled).Select();
            using var picture = new Bitmap(menu.Width,menu.Height);
            menu.DrawToBitmap(picture,menu.ClientRectangle);
            Save(picture,"menu");
        }
        Set(manager,"_currentEngine",local);
        toolbar.SyncEvalBarState(true);
        toolbar.SyncEngineLinesState(true);
        toolbar.SyncAnalysisState("WHITE");
        Set(toolbar, "_toolbarNetworkStatsEnabled", true);
        Paint("docked", dock:true);
        Paint("small", 420);
        Paint("medium", 744);
        toolbar.SyncAnalysisState("BLACK");
        toolbar.SyncVisionConnectionState(BoardVisionConnectionState.HttpFallback);
        Set(toolbar,"_signalBars",2);
        Set(toolbar, "_isFreeLimited",true);
        Set(toolbar,"_freeMovesRemaining",8);
        Set(manager, "_currentEngine", new EngineInfo { Name = "Human (server)", Source = EngineSource.Remote });
        Paint("remote");
        Set(toolbar,"_hoveredButton",Button("ShowEvalBar"));
        Set(toolbar,"_evalDisplayMode",EvalDisplayMode.Notch);
        Paint("hover", 848);
        Set(toolbar,"_hoveredButton", null);
        toolbar.ShowTransientStatus("Connecting to engine", 20000);
        Paint("alert", 820);
        Set(toolbar, "_transientStatusText","");
        Set(manager, "_currentEngine", null);
        Paint("missing", 820);
        Set(manager, "_currentEngine", new EngineInfo {Name = new string('W',100)});
        Paint("long", 770);
        foreach (bool stats in new[]{ false,true })
        foreach (bool free in new[]{ false,true })
        {
            Set(toolbar,"_toolbarNetworkStatsEnabled",stats);
            Set(toolbar,"_isFreeLimited",free);
            for (int w=340; w<=1300; w+=11) Paint(null,w,w%2==0,w%3==0 ? 192 : 96);
        }

        using var eval = new EvalBarForm();
        _ = eval.Handle;
        var board = new Rectangle(80, 120, 640, 640);
        Call(eval,"TrackToolbar",toolbar);
        var place = typeof(EvalBarForm).GetMethod("NotchBounds",BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (int left in new[]{-1920,0,1920})
        foreach (int y in new[]{0,18,56,120})
        foreach (int width in new[]{360,648,928})
        foreach (int scale in new[]{1,2})
        {
            var screen = new Rectangle(left,0,1920,1080);
            var position = new Rectangle(left+180,y,width,width);
            var bar = new Rectangle(left,0,1920,40);
            var box = (Rectangle)place.Invoke(null,[position,screen,bar,new Size(76*scale,24*scale)])!;
            Check(screen.Contains(box) && !box.IntersectsWith(position) && !box.IntersectsWith(bar), $"Bad placement {box}");
        }
        eval.UpdatePosition(board);
        Set(toolbar,"_isExpanded",true);
        Set(toolbar,"_settingsTab",1);
        toolbar.ClientSize = new Size(848,400);
        toolbar.SettingChanged += (key,value) => { if (key == "EvalDisplayMode") eval.SetDisplayMode((EvalDisplayMode)value); };
        void Select(EvalDisplayMode mode)
        {
            var row = ((IEnumerable)Call(toolbar,"PanelRows")!).Cast<object>().Single(r => Prop<string>(r,"Key") == "EvalMode");
            var r = (Rectangle)Call(toolbar,"ControlBounds",row)!;
            var p = new Point(r.X + r.Width * (mode == EvalDisplayMode.Notch ? 3 : 1) / 4, r.Y + r.Height/2);
            Call(toolbar,"HandlePanelClick",p,p);
            Check(toolbar.GetEvalDisplayMode() == mode && Get<EvalDisplayMode>(eval,"_displayMode") == mode,"Style mismatch");
            Check(mode == EvalDisplayMode.Notch ? Math.Abs(eval.Left + eval.Width/2 - board.Left - board.Width/2) <= 1 :
                eval.Right < board.Left && eval.Height == board.Height,"Incorrect evaluation bounds");
        }
        Set(toolbar,"_evalDisplayMode",EvalDisplayMode.Bar);
        Set(toolbar,"_toolbarNetworkStatsEnabled",false);
        Set(toolbar,"_isFreeLimited",false);
        Set(manager,"_currentEngine",local);
        toolbar.SyncVisionConnectionState(BoardVisionConnectionState.Connected);
        Set(toolbar,"_signalBars",5);
        toolbar.SyncAnalysisState("BOTH");
        toolbar.SyncEngineLinesState(false);
        void PanelImage(string name)
        {
            toolbar.ClientSize = new Size(848, (int)Call(toolbar,"GetExpandedToolbarHeight")!);
            using var b = new Bitmap(toolbar.Width,toolbar.Height);
            using var g = Graphics.FromImage(b);
            g.Clear(toolbar.BackColor);
            Call(toolbar,"OnPaint", new PaintEventArgs(g,toolbar.ClientRectangle));
            Save(b,name);
        }
        PanelImage("bar-settings");
        eval.UpdateEvaluation(0,true,-4);
        for (int i=0;i<6;i++)
        {
            Select(EvalDisplayMode.Notch);
            Select(EvalDisplayMode.Notch);
            Select(EvalDisplayMode.Bar);
            Check(Get<int>(eval,"_mateIn") == -4 && Get<bool>(eval,"_isMate"), "Lost mate on switch");
        }
        Select(EvalDisplayMode.Notch);
        PanelImage("notch-settings");
        var scores = new (double Score,int Mate)[]{(1.34,0),(-0.67,0),(0,0),(0,5),(0,-13),(-103.25,0)};
        using var sheet = new Bitmap(1000,350);
        using var canvas = Graphics.FromImage(sheet);
        int top = 0;
        foreach (int dpi in new[]{96,120,144,168,192})
        {
            var size = new Size(76 * dpi / 96, 24 * dpi / 96);
            for (int i=0;i<scores.Length;i++)
            {
                var (score,mate) = scores[i];
                using var b = new Bitmap(size.Width,size.Height);
                b.SetResolution(dpi,dpi);
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(eval.TransparencyKey);
                    typeof(EvalBarForm).GetMethod("DrawNotch",BindingFlags.NonPublic|BindingFlags.Static)!
                        .Invoke(null,[g,new Rectangle(Point.Empty,size),score,mate!=0,mate]);
                }
                b.MakeTransparent(eval.TransparencyKey);
                int bright = 0, gray = 0;
                for (int y = 2; y < b.Height - 2; y++)
                for (int x = b.Width/4; x < b.Width - 4; x++)
                {
                    Color pixel = b.GetPixel(x,y);
                    if (pixel.R > 210) bright++;
                    if (pixel.R is > 55 and < 200) gray++;
                }
                Check(bright > 8 && gray > 10, $"No smooth light text: {score}/{mate} at {dpi}");
                int start = i * sheet.Width / scores.Length;
                using var bg = new SolidBrush((top/70+i)%2 == 0 ? Color.FromArgb(240,217,181) : Color.FromArgb(61,88,84));
                canvas.FillRectangle(bg,start,top,168,70);
                canvas.DrawImageUnscaled(b,start+(167-size.Width)/2,top+(70-size.Height)/2);
            }
            top += 70;
        }
        Save(sheet,"notches");
        using var sample = new AnalysisBoardForm();
        foreach (int width in new[]{360,648,928})
        {
            var play = new Rectangle(8,Height()+8+eval.Height,width,width);
            Set(sample,"_boardRect",play);
            eval.UpdatePosition(play);
            eval.UpdateEvaluation(1.34);
            Set(toolbar,"_isExpanded",false);
            Set(toolbar,"_dockedContentOffsetX",0);
            Set(toolbar,"_isDockedToWindow",false);
            Set(toolbar,"_toolbarNetworkStatsEnabled",false);
            Set(toolbar,"_isFreeLimited",false);
            toolbar.SyncAnalysisState("BOTH");
            toolbar.SyncEngineLinesState(false);
            toolbar.SyncVisionConnectionState(BoardVisionConnectionState.Connected);
            Set(toolbar,"_signalBars",5);
            Set(manager,"_currentEngine",local);
            toolbar.ClientSize = new Size(Math.Min(width,(int)Call(toolbar,"GetCollapsedToolbarWidth")!),Height());
            Check(!eval.Bounds.IntersectsWith(play) && eval.Bottom == play.Top,"Notch obscures back rank");
            using var view = new Bitmap(width + 16, play.Top + width*2/8);
            using var scene = Graphics.FromImage(view);
            scene.Clear(Color.FromArgb(37,34,32));
            Call(sample,"DrawBoard",scene);
            using var chip = new Bitmap(eval.Width,eval.Height);
            using (var g = Graphics.FromImage(chip))
            {
                g.Clear(eval.TransparencyKey);
                Call(eval,"OnPaint",new PaintEventArgs(g,eval.ClientRectangle));
            }
            chip.MakeTransparent(eval.TransparencyKey);
            scene.DrawImageUnscaled(chip,eval.Left,eval.Top);
            using var strip = new Bitmap(toolbar.Width,toolbar.Height);
            using (var g = Graphics.FromImage(strip))
            {
                g.Clear(scene.GetNearestColor(Color.FromArgb(37,34,32)));
                Call(toolbar,"OnPaint",new PaintEventArgs(g,toolbar.ClientRectangle));
            }
            scene.DrawImageUnscaled(strip,(view.Width-strip.Width)/2,2);
            Save(view, $"scores-{width}");
        }
    }
}
