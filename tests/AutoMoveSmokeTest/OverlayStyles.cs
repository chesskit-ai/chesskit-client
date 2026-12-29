using System.Drawing.Imaging;
using System.Reflection;
using ChessKit;

internal static partial class Program
{
    private static void TestOverlayStyles(string folder)
    {
        Directory.CreateDirectory(folder);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        void Save(Bitmap b,string name)=> b.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
        void Shot(Form form,string name)
        {
            using var pic=new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(pic,new Rectangle(Point.Empty,form.Size));
            Save(pic,name);
        }
        static void Click(Control c,string name) => ((Button)c.Controls.Find(name,true).Single()).PerformClick();
        static void Drag(Control p,string name,float fraction)
        {
            var c=p.Controls.Find(name,true).Single();
            c.GetType().GetMethod("Drag",flags)!.Invoke(c,[(int)Math.Round(fraction*c.Width)]);
        }
        var a=ArrowAppearance.Default;
        var p=PixelAppearance.Default;
        var e=EvaluationAppearance.Default;
        foreach(var name in new[]{"arrows","pixels","bar"})
        {
            using var editor=name switch
            {
                "pixels"=>new ArrowStyleForm(p,3),
                "bar"=>new ArrowStyleForm(e),
                _=>new ArrowStyleForm(a,3)
            };
            editor.Region=new Region(Rectangle.Empty);
            editor.Show();
            if(name=="bar")
            {
                Click(editor,"Forest");
                Click(editor,"Show score");
                Drag(editor,"Size",.5f);
                Drag(editor,"Opacity",.56f);
                Drag(editor,"Preview score",.21f);
                e=editor.Evaluation;
                Check(e.ShowScore && e.Theme==EvalTheme.Forest,"Score control");
            }
            else
            {
                Click(editor,"Spectrum");
                Click(editor,"Rank 6");
                Click(editor,"#1385FF");
                Click(editor,"Rank 2");
                Click(editor,"#EFD13D");
                Drag(editor,"Opacity",.82f);
                Click(editor,"Maple");
                if(name=="pixels")
                {
                    Click(editor,"TopRight");
                    Click(editor,"Circle");
                    Drag(editor,"Size",.55f);
                    Drag(editor,"Inset",.19f);
                    p=editor.Pixels;
                    Check(p.Colors.Second==0xEFD13D && p.Corner==PixelCorner.TopRight && p.Shape==PixelShape.Circle,"Pixel controls");
                }
                else
                {
                    Click(editor,"Dart");
                    a=editor.Result;
                    Check(a.Colors.First==0x00A579 && a.Colors.Second==0xEFD13D &&
                        a.Colors.Sixth==0x1385ff && a.Colors.Third==0xea4556,"Arrow palette");
                }
            }
            foreach (var (w,h,dpi) in new[]{(1920,1080,120),(1280,680,168),(800,540,96),(480,760,120),(320,480,96),
                (640,360,144),(1366,728,120),(1024,728,144),(3840,2120,192),(768,1024,192)})
            {
                var screen=new Rectangle(0,0,w,h);
                editor.Fit(screen,dpi);
                Application.DoEvents();
                var id=name+w;
                Check(screen.Contains(editor.Bounds),"Form clipped "+id);
                foreach(var parent in new Control[]{editor,editor.Controls.OfType<Panel>().Single()})
                {
                    var boxes=new List<Rectangle>();
                    foreach(Control control in parent.Controls)
                    {
                        Check(parent.ClientRectangle.Contains(control.Bounds) && !boxes.Any(b=>b.IntersectsWith(control.Bounds)),
                            $"Clipped or overlapping {id}/{control.Name}: {control.Bounds} in {parent.ClientRectangle}");
                        boxes.Add(control.Bounds);
                    }
                }
                Shot(editor,id);
            }
            editor.Fit(new Rectangle(0,0,1366,728),96);
            if(name=="bar")
            {
                Drag(editor,"Opacity",0);
                Drag(editor,"Preview score",1);
                Shot(editor,"bar-light");
                Drag(editor,"Preview score",0);
                Shot(editor,"bar-dark");
                Click(editor,"Show score");
                Shot(editor,"bar-off");
            }
            if(name!="bar")
            {
                Click(editor,"Spectrum");
                Click(editor,"Rank 6");
                Shot(editor,name+"-six");
                Click(editor,"All");
                Click(editor,"#FF842F");
                Check((name=="pixels" ? editor.Pixels.Colors : editor.Result.Colors)==RankColors.Solid(0xff842f),"All ranks");
            }
            Click(editor,"Reset");
            Check(editor.Result==ArrowAppearance.Default && editor.Pixels==PixelAppearance.Default && editor.Evaluation==EvaluationAppearance.Default,"Reset");
            editor.Close();
        }
        var settings=new AppSettings();
        a.Write(settings);
        p.Write(settings);
        e.Write(settings);
        var ini=new AppSettingsManager(Path.Combine(folder,Guid.NewGuid().ToString("N")+".ini"));
        Check(ini.Save(settings),"Save");
        var loaded=ini.Load();
        Check(ArrowAppearance.Read(loaded)==a && PixelAppearance.Read(loaded)==p && EvaluationAppearance.Read(loaded)==e,"Roundtrip");
        Check(ArrowAppearance.Default.ShowDepth && ArrowAppearance.Read(new AppSettings()).ShowDepth,"Depth defaults on");
        var noDepth=a with { ShowDepth=false };
        noDepth.Write(loaded);
        Check(ini.Save(loaded) && ArrowAppearance.Read(ini.Load())==noDepth,"Depth disabled across restarts");
        using(var editor=new ArrowStyleForm(noDepth,3))
        {
            editor.Region=new Region(Rectangle.Empty);
            editor.Show();
            Click(editor,"Reset");
            Check(editor.Result==ArrowAppearance.Default with { ShowDepth=false },"Reset style preserves depth toggle");
            editor.Close();
        }
        a.Write(loaded);
        Check(ini.Save(loaded) && ArrowAppearance.Read(ini.Load())==a,"Depth restored across restarts");
        Check(RankColors.Decode("123456,000000,234567,000000,ffffff,bad")==null,"Invalid hex");
        using(var toolbar=new SettingsToolbarForm())
        {
            _=toolbar.Handle;
            typeof(SettingsToolbarForm).GetField("_appSettingsManager",flags)!.SetValue(toolbar,ini);
            typeof(SettingsToolbarForm).GetField("_coachModeEnabled",flags)!.SetValue(toolbar,false);
            var events=new List<string>();
            toolbar.SettingChanged+=(key,_)=>events.Add(key);
            void Invoke(string name,params object[] args)=>toolbar.GetType().GetMethod(name,flags)!.Invoke(toolbar,args);
            Invoke("SelectMoveDisplayMode",MoveDisplayMode.Pixels);
            Invoke("ToggleMarkers");
            Check(toolbar.GetMoveDisplayMode()==MoveDisplayMode.None && ini.Load().PreferredMarkers==MoveDisplayMode.Pixels,"Hide pixels");
            Invoke("ToggleMarkers");
            Check(toolbar.GetMoveDisplayMode()==MoveDisplayMode.Pixels,"Lost pixel preference");
            foreach(string key in new[]{"PixelStyle","ArrowStyle","EvalStyle"})
            {
                toolbar.BeginInvoke(()=>
                {
                    var editor=Application.OpenForms.OfType<ArrowStyleForm>().Single();
                    editor.Region=new Region(Rectangle.Empty);
                    Drag(editor,"Opacity",0);
                    Click(editor,"Apply");
                });
                Invoke("EditOverlayStyle",key);
                Check(events.Contains(key),"Missing event "+key);
            }
            var disk=ini.Load();
            Check(disk.ArrowOpacity==10 && disk.PixelOpacity==10 && disk.EvalOpacity==10,"Persistence after edit");
        }
        using(var board=new AnalysisBoardForm { Region=new Region(Rectangle.Empty),StartPosition=FormStartPosition.Manual,Location=new(-9000,-9000) })
        {
            board.Show();
            board.SetArrowAppearance(a);
            board.SetEvaluationAppearance(e with { Size=180 });
            foreach(var width in new[]{920,1160,1740})
            {
                board.Size=new Size(width,Math.Max(width*3/4,760));
                board.SetAnalysisVariations([new MoveVariation { Score=-3.65,ScoreType="cp",Moves=["e2e4"] }],false,14);
                board.SetAnalysisArrows([new(){FromFile=4,FromRank=1,ToFile=4,ToRank=3,Strength=1},
                    new(){FromFile=3,FromRank=1,ToFile=3,ToRank=3,Strength=2},
                    new(){FromFile=6,FromRank=0,ToFile=5,ToRank=2,Strength=3}]);
                Application.DoEvents();
                Shot(board,"board"+width);
            }
            board.Close();
        }
        using(var image=new Bitmap(512,512))
        using(var g=Graphics.FromImage(image))
        {
            var moves=Enumerable.Range(1,6).Select(i=>new MoveArrow{ FromFile=i,FromRank=1,ToFile=i,ToRank=3,Strength=i }).ToArray();
            var shared=moves.Select(m=>new MoveArrow{ FromFile=0,FromRank=7,ToFile=m.ToFile,ToRank=m.ToRank,Strength=m.Strength }).ToArray();
            foreach(var width in new[]{80,89,101,255,503})
            foreach(var corner in Enum.GetValues<PixelCorner>())
            foreach(var shape in Enum.GetValues<PixelShape>())
            {
                g.Clear(Color.Transparent);
                var test=p with { Shape=shape,Corner=corner,Inset=18,Size=16,Colors=RankColors.Spectrum };
                test.Draw(g,new Rectangle(2,1,width,width+1),shared,true);
                int right=2+(int)Math.Round(width/8d),bottom=1+(int)Math.Round((width+1)/8d);
                var seen=new HashSet<int>();
                for(int y=0;y<=bottom;y++)
                for(int x=0;x<=right;x++)
                {
                    var pixel=image.GetPixel(x,y);
                    if(pixel.A==0) continue;
                    Check(y>0 && x>=2 && y<bottom && x<right,"Shared marks escaped the source square");
                    seen.Add(pixel.ToArgb());
                }
                Check(seen.Count==6,"Lost shared-square ranks");
            }
            foreach(bool flip in new[]{true,false})
            {
                foreach(var m in moves) m.IsFlipped=flip;
                g.Clear(Color.Transparent);
                foreach(var move in moves) a.DrawMove(g,new(0,0,512,512),move,6,64,flip,true);
                foreach(var move in moves)
                {
                    int x=(flip?7-move.Strength:move.Strength)*64+32;
                    Check(image.GetPixel(x,flip?142:370).ToArgb()==RankColors.Ink(a.Colors[move.Strength]).ToArgb(),"Wrong rank ink");
                }
                foreach(var corner in Enum.GetValues<PixelCorner>())
                foreach(var shape in Enum.GetValues<PixelShape>())
                foreach(int size in new[]{3,8,16})
                {
                    var style=p with { Shape=shape,Corner=corner,Size=size,Inset=4 };
                    g.Clear(Color.Transparent);
                    style.Draw(g,new Rectangle(0,0,512,512),moves,true);
                    foreach(var move in moves)
                    {
                        int x=(flip?7-move.Strength:move.Strength)*64+((int)corner%2==0?4:60-size)+size/2;
                        int y=((int)corner<2?4:60-size);
                        int from=(flip?1:6)*64+y+size/2;
                        int to=(flip?3:4)*64+y;
                        int color=RankColors.Ink(p.Colors[move.Strength]).ToArgb();
                        Check(image.GetPixel(x,from).ToArgb()==color && image.GetPixel(x,to).ToArgb()==color &&
                            image.GetPixel(x,to+size/2).A==0,$"Pixel source/destination {corner} {shape} {size} {flip}/{move.Strength}");
                    }
                }
            }
        }
        using(var bar=new EvalBarForm { StartPosition=FormStartPosition.Manual,Location=new Point(-9000,-9000) })
        {
            bar.SetAppearance(e);
            bar.UpdatePosition(new Rectangle(0,80,170,170));
            Check(bar.Left>=170,"Left edge fallback");
            bar.UpdatePosition(new Rectangle(220,120,360,360));
            Check(bar.Right<220 && bar.Width==e.Width()*bar.DeviceDpi/96,"Eval dimensions");
            bar.Location=new Point(-9000,-9000);
            bar.SetEnabled(true);
            bar.SetBoardVisible(true);
            for (int i=0;i<18;i++)
            {
                bar.UpdateEvaluation(i-9);
                bar.SetBoardFlipped(i%2==0);
                if (i%6==0) bar.SetDisplayMode(i==6 ? EvalDisplayMode.Notch : EvalDisplayMode.Bar);
                if (i%3==0) bar.SetAppearance(e with { Size=60+i*6,Opacity=10+i*5 });
                bar.Location=new(-9000,-9000);
                bool Flag(string key)=>(bool)typeof(EvalBarForm).GetField(key,flags)!.GetValue(bar)!;
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                while (Flag("_dirty") && elapsed.ElapsedMilliseconds<750)
                {
                    Thread.Sleep(3);
                    Application.DoEvents();
                }
                Check(bar.Visible && !Flag("_fallback"),$"Native alpha presentation failed at frame {i}");
                Check(!Flag("_dirty"),$"Native frame {i} not committed after {elapsed.ElapsedMilliseconds}ms");
                var surface=typeof(EvalBarForm).GetField("_surface",flags)!.GetValue(bar)!;
                var pixels=(Bitmap)surface.GetType().GetField("_pixels",flags)!.GetValue(surface)!;
                Check(pixels.Size==bar.Size && pixels.GetPixel(bar.Width/2,bar.Height/2).A>0,"Empty or stale frame");
                if (i%3==0) Save(pixels,"native"+i);
            }
            bar.ForceHide();
        }
        TestScoreContrast(Save);
    }

    private static void TestScoreContrast(Action<Bitmap,string> save)
    {
        (double score,int mate)[] values=[(-103.25,0),(-2.01,0),(0,0),(.04,0),(9.81,0),(0,-12),(0,3),(100.05,0)];
        using var chart=new Bitmap(1080,900);
        using var canvas=Graphics.FromImage(chart);
        canvas.Clear(Color.FromArgb(29,32,38));
        int frames=0;
        foreach(var theme in Enum.GetValues<EvalTheme>())
        foreach(float dpi in new[]{1f,1.25f,1.5f,1.75f,2f})
        foreach(int size in new[]{60,100,180})
        foreach(int opacity in new[]{10,60,100})
        foreach(bool flip in new[]{false,true})
        {
            var style=new EvaluationAppearance(size,opacity,true,theme);
            int w=(int)Math.Round(style.Width()*dpi);
            using var b=new Bitmap(w,160,PixelFormat.Format32bppPArgb);
            using var g=Graphics.FromImage(b);
            for(int i=0;i<values.Length;i++)
            foreach(double fill in new[]{0,.08,.5,.92,1})
            {
                (var score,var mate)=values[i];
                g.Clear(Color.Transparent);
                var rect=style.Draw(g,new Rectangle(Point.Empty,b.Size),dpi,fill,flip,score,mate!=0,mate);
                bool bottom=(mate==0?score>=0:mate>=0)!=flip;
                Check((rect.Top>80)==bottom && rect.Width>0,"Wrong score endpoint");
                var bg=b.GetPixel(rect.Left,rect.Top);
                Check(bg.A==255 && Math.Abs(b.GetPixel(w/2,80-6).A-opacity*2.55)<1,"Incorrect alpha");
                bool light=bg.R>127;
                int solid=0;
                for(int y=rect.Top;y<rect.Bottom;y++)
                for(int x=rect.Left;x<rect.Right;x++)
                {
                    Color pixel=b.GetPixel(x,y);
                    if(light ? pixel.G<55 : pixel.G>210) solid++;
                    if(x==rect.Left || y==rect.Top || x==rect.Right-1 || y==rect.Bottom-1)
                        Check(pixel.ToArgb()==bg.ToArgb(),"Text clipped: "+score+" @"+dpi+"/"+size);
                }
                Check(solid>4,"Insufficient score contrast "+score+" @"+dpi+"/"+size);
                frames++;
                if(dpi==1.5f && size==100 && fill==.5 && opacity==(flip?10:100))
                {
                    int x=(int)theme*354+(flip?178:0), y=i*110;
                    using var back=new SolidBrush(flip?Color.FromArgb(240,217,181):Color.FromArgb(39,44,55));
                    canvas.FillRectangle(back,x,y,174,108);
                    canvas.DrawImage(b,new Rectangle(x+45,y+5,w,98),new Rectangle(0,bottom?62:0,w,98),GraphicsUnit.Pixel);
                }
            }
        }
        save(chart,"contrast");
        Console.WriteLine($"{frames} score frames");
    }
}
