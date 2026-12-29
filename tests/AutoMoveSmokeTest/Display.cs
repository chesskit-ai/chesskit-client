using ChessKit;
using System.Collections;
using System.Drawing.Imaging;
using System.Reflection;

internal static partial class Program
{
    private static void TestDisplay(string folder)
    {
        Directory.CreateDirectory(folder);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using var form = new SettingsToolbarForm();
        _ = form.Handle;
        object? Call(string key, params object[] args) => form.GetType().GetMethod(key,flags)!.Invoke(form,args);
        void Set(string key,object? v) => form.GetType().GetField(key, flags)!.SetValue(form, v);
        T Get<T>(string key) => (T)form.GetType().GetField(key,flags)!.GetValue(form)!;
        Set("_appSettingsManager",null);
        Set("_signalBars",5);
        Set("_lastLatencyMs",39L);
        Set("_isFreeLimited",false);
        typeof(EngineManager).GetField("_currentEngine",flags)!.SetValue(Get<EngineManager>("_engineManager"),
            new EngineInfo { Name="Stockfish Universal",Source=EngineSource.Local });
        form.SyncAnalysisState("BOTH");
        form.SyncVisionConnectionState(BoardVisionConnectionState.Connected);
        var buttons = Get<IEnumerable>("_buttons").Cast<object>().ToList();
        string Key(object b) => (string)b.GetType().GetProperty("SettingKey")!.GetValue(b)!;
        Rectangle Box(object b) => (Rectangle)b.GetType().GetProperty("Bounds")!.GetValue(b)!;
        Check(Key(buttons[0])=="Settings" && buttons.FindIndex(b=>Key(b)=="AnalysisBoard") ==
            buttons.FindIndex(b=>Key(b)=="CoachMode")+1,"Tool order");
        void Paint(string name, int width = 0)
        {
            var strip = Get<StripAppearance>("_strip");
            int Scale(int n) => (int)Math.Round(n * strip.Scale / 100d,MidpointRounding.AwayFromZero);
            if(width==0) width = Scale((int)Call("GetCollapsedToolbarWidth")!);
            form.ClientSize = new Size(width,Scale(40));
            using var b = new Bitmap(width,form.Height);
            using var g = Graphics.FromImage(b);
            g.Clear(form.BackColor);
            Call("OnPaint",new PaintEventArgs(g,form.ClientRectangle));
            int right = 0;
            foreach(var tool in buttons)
            {
                var rect = Box(tool);
                if (rect.IsEmpty) continue;
                Check(rect.Left>=right && Scale(rect.Right)<=width+1 && rect.Width>0, $"{name}: {Key(tool)} {rect}");
                var p = new Point(Scale(rect.X+rect.Width/2),Scale(rect.Y+rect.Height/2));
                Check(rect.Contains((Point)Call("GetToolbarHitTestPoint",p)!), "Hit "+Key(tool));
                right=rect.Right;
            }
            if(name.Length>0) b.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
        }
        foreach(int preset in new[]{0,1,2})
        {
            Call("HandleDisplayChoice","StripPreset",preset);
            var style=Get<StripAppearance>("_strip");
            Paint($"preset{preset}");
            if(preset==0) Check(buttons.Count(b=>!Box(b).IsEmpty)==7,"Minimal tools");
            foreach(int scale in new[]{75,100,140})
            foreach(int design in new[]{0,1,2})
            {
                Set("_strip", style with {Scale=scale,Style=design});
                Paint($"bar{preset}-{scale}-{design}");
                foreach(int w in new[]{340,480,800,1024}) Paint("",w);
            }
            Set("_strip",style);
            form.SetAnalysisStatusHint("Waiting for board");
            Paint($"waiting{preset}");
            form.SetAnalysisStatusHint("");
        }
        foreach(int i in Enumerable.Range(0,8))
            Call("HandleDisplayChoice","Tool:"+i,0);
        Paint("hidden");
        Check(buttons.Count(b=>Box(b).IsEmpty)==8,"Stale tool hit areas");
        Call("HandleDisplayChoice","StripReset",0);
        Paint("reset");
        using var hud=new DebugHudForm();
        _ = hud.Handle;
        hud.UpdateMetrics(59.5, 12.3, "DXGI", "Stockfish Universal", "Local", true, true, true,
            "Both", 3, false, 89.2, "Position confirmed after 10... Nc6", Start, "tcp", false);
        foreach (var style in new HudAppearance[]{new(), new(Rows:7, Width:210, Scale:145,Theme:2),
            new(Rows:16383, Width:350, Scale:115, Theme:1), new(Rows:16383,Width:210,Scale:145),new(Rows:0)})
        {
            hud.Place(style,Point.Empty);
            using var shot=new Bitmap(hud.Width,hud.Height);
            hud.DrawToBitmap(shot,new Rectangle(Point.Empty,shot.Size));
            shot.Save(Path.Combine(folder,$"hud{style.Width}-{style.Rows}.png"),ImageFormat.Png);
            Check(Math.Abs(hud.Opacity - style.Alpha / 100d)<.01,"HUD opacity");
            foreach(int corner in Enumerable.Range(0,4))
            foreach(int left in new[]{-1920,0,2560})
            {
                var area=new Rectangle(left,-150,1920,1032);
                var rect=DebugHudForm.CornerBounds(area,hud.Size,corner,20,26);
                Check(area.Contains(rect) && ((corner&1)==0 ? rect.Left==left+20 : rect.Right==area.Right-20)
                    && (corner<2 ? rect.Top==area.Top+26 : rect.Bottom==area.Bottom-26),"Wrong corner");
            }
        }
        var original = new AppSettings();
        var a = new HudAppearance(3,68,310,132,22,17,100,25,2,1);
        var bStyle = new StripAppearance(0,80,65,2,77);
        a.Save(original);
        bStyle.Save(original);
        var manager = new AppSettingsManager(Path.Combine(folder,"roundtrip.ini"));
        manager.Save(original);
        var saved=manager.Load();
        Check(a==HudAppearance.Read(saved) && bStyle==StripAppearance.Read(saved),"Settings did not persist");
    }
}
