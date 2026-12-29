using System.Drawing.Imaging;
using System.Reflection;
using ChessKit;

internal static partial class Program
{
    private static void TestAppearance(string path)
    {
        Directory.CreateDirectory(path);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Save(Bitmap b,string name) => b.Save(Path.Combine(path,name+".png"),ImageFormat.Png);
        static Bitmap Render(Control c)
        {
            using var b = new Bitmap(c.Width,c.Height);
            c.DrawToBitmap(b,new Rectangle(Point.Empty,c.Size));
            return new Bitmap(b);
        }
        static void Click(Control c,string key) => ((Button)c.Controls.Find(key,true).Single()).PerformClick();
        using var editor = new ArrowStyleForm(ArrowAppearance.Default,3);
        editor.Region = new Region(Rectangle.Empty);
        editor.Show();
        var body = editor.Controls.OfType<Panel>().Single();
        void Paint(string id, int w,int h,int dpi)
        {
            var area = new Rectangle(0,0,w,h);
            editor.Fit(area,dpi);
            Application.DoEvents();
            Check(area.Contains(editor.Bounds),"Window overflow " + id);
            var positions = new List<Rectangle>();
            foreach (Control c in body.Controls)
            {
                Check(c.Right<=body.ClientSize.Width && c.Left>=0 && c.Bottom<=body.DisplayRectangle.Height+1 &&
                    !positions.Any(r=>r.IntersectsWith(c.Bounds)),id+" overlap "+c.Name+" "+c.Bounds+" body "+body.ClientSize);
                positions.Add(c.Bounds);
            }
            using var top=Render(editor);
            Save(top,id);
            if (body.VerticalScroll.Visible)
            {
                body.AutoScrollPosition = new Point(0,10000);
                Application.DoEvents();
                using var bottom=Render(editor);
                Save(bottom,id+"-end");
                Check(body.Controls.Find("Opacity",true).Single().Bottom <= body.ClientSize.Height,"Last slider clipped");
            }
        }
        Paint("classic",1920,1080,96);
        var sizeSlider = body.Controls.Find("Size",true).Single();
        void Mouse(string method,int x,int y) => sizeSlider.GetType().GetMethod(method,flags)!
            .Invoke(sizeSlider,[new MouseEventArgs(MouseButtons.Left,1,x,y,0)]);
        Mouse("OnMouseDown",0,10);
        Mouse("OnMouseMove",1,43);
        Mouse("OnMouseUp",1,43);
        Check(editor.Result.Size==100,"Click on slider caption modified size");
        Mouse("OnMouseDown",0,48);
        Check(editor.Result.Size==40,"Slider track did not respond");
        Mouse("OnMouseMove",sizeSlider.Width,48);
        Mouse("OnMouseUp",sizeSlider.Width,48);
        Check(editor.Result.Size==160,"Slider drag did not update");
        sizeSlider.GetType().GetMethod("OnKeyDown",flags)!.Invoke(sizeSlider,[new KeyEventArgs(Keys.Left)]);
        Check(editor.Result.Size==155,"Slider left arrow failed");
        Click(editor,"Reset");
        var preview = body.Controls.OfType<Panel>().Single();
        using var before = Render(preview);
        Click(editor,"Dart");
        Click(editor,"#EA4556");
        void Slide(string key,float fraction)
        {
            var c = body.Controls.Find(key,true).Single();
            c.GetType().GetMethod("Drag",flags)!.Invoke(c,[(int)Math.Round(c.Width*fraction)]);
        }
        Slide("Size",.62f);
        Slide("Opacity",.75f);
        Slide("Arrowhead",.64f);
        Check(editor.Result.Shape==ArrowShape.Dart && editor.Result.Rgb==0xea4556 && editor.Result.Opacity>65,"Style not applied");
        using var after = Render(preview);
        int delta = 0;
        for (int y=42;y<before.Height;y++)
        for (int x=0;x<before.Width;x++)
            if (before.GetPixel(x,y)!=after.GetPixel(x,y)) delta++;
        Check(delta>500 && delta<12000,"Preview unchanged");
        Click(editor,"Maple");
        Paint("dart",1366,728,120);
        Paint("compact",800,560,96);
        Click(editor,"Open");
        Click(editor,"Slate");
        Click(editor,"#EFD13D");
        Slide("Size",1f);
        Slide("Arrowhead",0f);
        Slide("Opacity",1f);
        Paint("open",1920,1040,144);
        Paint("large",3840,2120,192);
        Paint("short",1280,680,168);
        Paint("narrow",480,760,120);
        Paint("tiny",360,540,96);
        Paint("mid",1024,728,144);
        var a = editor.Result;
        var settings = new AppSettings();
        a.Write(settings);
        const BindingFlags stat = BindingFlags.NonPublic | BindingFlags.Static;
        var ini=typeof(AppSettingsManager).GetMethod("SerializeIni",stat)!.Invoke(null,[settings]);
        var read=(AppSettings)typeof(AppSettingsManager).GetMethod("DeserializeIni",stat)!.Invoke(null,[ini])!;
        Check(ArrowAppearance.Read(read)==a,"INI round trip");
        Check(ArrowAppearance.Read(new AppSettings())==ArrowAppearance.Default,"Missing setting defaults");
        Check(new ArrowAppearance((ArrowShape)87,-1,0,500,130).Normalize()==new ArrowAppearance(ArrowShape.Classic,0x265484,40,150,100),"Invalid settings");
        Click(editor,"Reset");
        Check(editor.Result==ArrowAppearance.Default,"Reset failed");
        Click(editor,"Cancel");
        Check(editor.DialogResult==DialogResult.Cancel,"Cancel failed");
        editor.Close();

        using var selectors = new Bitmap(1040,310);
        using var g = Graphics.FromImage(selectors);
        g.Clear(Color.FromArgb(29,32,38));
        using var combo = new StudioSelector { BackColor=Color.FromArgb(43,48,57),ForeColor=Color.White,Width=234 };
        combo.Items.AddRange(["Stockfish Universal","128 MB","Master","16"]);
        combo.SelectedIndex=0;
        int yPos=10;
        foreach(int dpi in new[]{96,120,144,168,192})
        {
            float scale=dpi/96f;
            int h=(int)(32*scale);
            using var font = new Font("Segoe UI",13*scale,GraphicsUnit.Pixel);
            combo.Font=font;
            for(int i=0;i<4;i++)
            {
                var rect = new Rectangle(i==0 ? 6 : 148+i*224,yPos,i==0 ? 354 : 212,h);
                combo.Enabled=i!=3;
                combo.SelectedIndex=i;
                combo.DrawFace(g,rect,scale,i==1,i==2);
                for (int dx=0;dx<3;dx++)
                for (int dy=0;dy<3;dy++)
                foreach (int xx in new[]{rect.Left+dx,rect.Right-1-dx})
                foreach (int yy in new[]{rect.Top+dy,rect.Bottom-1-dy})
                {
                    Color pixel=selectors.GetPixel(xx,yy);
                    Check(pixel.R<155,$"White corner {dpi}/{i}/{xx}/{yy}: {pixel}");
                }
            }
            yPos+=h+12;
        }
        Save(selectors,"corners");
        using var parent = new Form { Region=new Region(Rectangle.Empty), BackColor=Color.FromArgb(29,32,38) };
        combo.Enabled=true;
        combo.Font=parent.Font;
        parent.Controls.Add(combo);
        parent.Show();
        Application.DoEvents();
        for (int i=0;i<4;i++)
        {
            combo.SelectedIndex=i;
            combo.DroppedDown=true;
            Application.DoEvents();
            Check(combo.DroppedDown,"Dropdown failed to open");
            combo.DroppedDown=false;
            Application.DoEvents();
            Check(!combo.DroppedDown && combo.SelectedIndex==i,"Selection lost");
            using var face=Render(combo);
            Save(face,"selector"+i);
            Check(face.GetPixel(0,0).R<90 && face.GetPixel(face.Width-1,face.Height-1).R<90,"Native edge leak");
        }
        parent.Close();

        using var toolbar = new SettingsToolbarForm();
        var iniPath = Path.Combine(path,Guid.NewGuid().ToString("N")+".ini");
        typeof(SettingsToolbarForm).GetField("_appSettingsManager",flags)!.SetValue(toolbar,new AppSettingsManager(iniPath));
        _ = toolbar.Handle;
        int changes = 0;
        toolbar.SettingChanged += (key,_) => { if (key=="ArrowStyle") changes++; };
        void Edit(string action)
        {
            toolbar.BeginInvoke(() =>
            {
                var dialog=Application.OpenForms.OfType<ArrowStyleForm>().Single();
                dialog.Region=new Region(Rectangle.Empty);
                Click(dialog,action=="Apply" ? "Dart" : "Classic");
                Click(dialog,"#EA4556");
                Click(dialog,action);
            });
            typeof(SettingsToolbarForm).GetMethod("EditArrowStyle",flags)!.Invoke(toolbar,null);
        }
        Edit("Apply");
        var saved=toolbar.ArrowStyle;
        Check(changes==1 && saved.Shape==ArrowShape.Dart && saved.Rgb==0xea4556,"Apply did not update toolbar");
        Edit("Cancel");
        Check(changes==1 && saved==toolbar.ArrowStyle && ArrowAppearance.Read(new AppSettingsManager(iniPath).Load())==saved,
            "Cancel changed saved style");
        var sample=new MoveArrow { FromFile=4,FromRank=1,ToFile=4,ToRank=3,Strength=1 };
        using (var overlay=new OverlayForm { Region=new Region(Rectangle.Empty) })
        {
            _ = overlay.Handle;
            ((List<MoveArrow>)typeof(OverlayForm).GetField("_arrows",flags)!.GetValue(overlay)!).Add(sample);
            overlay.SetArrowAppearance(saved with { Opacity=65 });
            Check(Math.Abs(overlay.Opacity-.65)<.01,"Overlay opacity not updated");
            overlay.SetMoveDisplayMode(MoveDisplayMode.Pixels);
            var opacity=overlay.Opacity;
            overlay.SetArrowAppearance(saved with { Opacity=10 });
            Check(overlay.Opacity==opacity,"Pixel opacity changed");
        }
        using (var board=new AnalysisBoardForm { Region=new Region(Rectangle.Empty), StartPosition=FormStartPosition.Manual, Location=new(-9000,-9000) })
        {
            board.Show();
            board.Size=new Size(1160,900);
            board.SetAnalysisArrows([sample]);
            board.SetArrowAppearance(saved with { Opacity=80 });
            Application.DoEvents();
            using var b=Render(board);
            Save(b,"board");
            board.Close();
        }
        using (var keys=new KeyBindingsForm(new HotkeyBindings()) { Region=new Region(Rectangle.Empty) })
        {
            keys.Show();
            Application.DoEvents();
            using var b=Render(keys);
            Save(b,"keys");
            keys.Close();
        }

        using var output=new Bitmap(512,512);
        using var draw=Graphics.FromImage(output);
        foreach (var shape in Enum.GetValues<ArrowShape>())
        foreach (int size in new[]{40,100,160})
        foreach (int head in new[]{50,100,150})
        foreach (bool flip in new[]{false,true})
        foreach (int count in new[]{1,3,6})
        {
            var style = new ArrowAppearance(shape,0xFF00FF,size,head,80);
            Check(style.OverlayInk.ToArgb()!=Color.Magenta.ToArgb(),"Color key");
            draw.Clear(Color.Transparent);
            for (int rank=count;rank>=1;rank--)
            {
                var move = new MoveArrow{ FromFile=rank, FromRank=1,ToFile=rank,ToRank=3,Strength=rank };
                style.DrawMove(draw,new(0,0,512,512),move,count,64,flip);
                int x = (flip?7-rank:rank)*64+32;
                Check(output.GetPixel(x,flip?142:370).A>0,"Arrow missing: "+style);
            }
        }
    }
}
