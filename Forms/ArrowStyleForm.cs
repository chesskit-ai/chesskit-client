using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ChessKit;

internal sealed class ArrowStyleForm : Form
{
    private static readonly Color Canvas = Color.FromArgb(21,24,29);
    private static readonly Color Field = Color.FromArgb(43,48,57);
    private static readonly Color Mint = Color.FromArgb(113,226,190);
    private static readonly Color Ink = Color.FromArgb(236,240,244);
    private static readonly Color Muted = Color.FromArgb(174,184,199);
    private static readonly int[] Palette = [0x265484,0x1385ff,0x00a579,0xefd13d,0xff842f,0xea4556,0x985de0,0x242737];
    private static readonly (string Name,int Light,int Dark)[] Boards =
    [
        ("Sage",0xe2e8dd,0x709389), ("Maple",0xf0d9b5,0xb58863), ("Slate",0xbfcbd5,0x455b70)
    ];
    private static readonly MoveArrow[] Sample =
    [
        new() {FromFile=5,ToFile=2,ToRank=3,Strength=1},
        new() {FromFile=3,FromRank=1,ToFile=3,ToRank=3,Strength=2},
        new() {FromFile=1,ToFile=2,ToRank=2,Strength=3},
        new() {FromFile=5,FromRank=2,ToFile=4,ToRank=4,Strength=4},
        new() {FromFile=6,FromRank=1,ToFile=6,ToRank=2,Strength=5},
        new() {FromFile=0,FromRank=1,ToFile=0,ToRank=3,Strength=6}
    ];
    private const string Position = "r.bqkbnrpppp.ppp..n.........p.......P........N..PPPP.PPPRNBQKB.R";
    private readonly Dictionary<char,Bitmap> _pieces = new();
    private readonly Surface _body = new();
    private readonly Surface _preview = new();
    private readonly ToolTip _tip = new() { ShowAlways = true };
    private readonly List<Tile> _shapes = [], _swatches = [], _themes = [], _ranks = [], _corners = [];
    private readonly Tile? _spectrum, _score;
    private readonly bool _pixel, _eval;
    private int _rank;
    private int _sampleScore=125;
    private RankColors Colors => _pixel ? Pixels.Colors : Result.Colors;
    private bool Mixed => _rank==0 && Colors!=RankColors.Solid(Colors.First);
    private int SelectedRgb => Colors[_rank];
    private readonly List<Slider> _sliders = [];
    private readonly Tile _reset, _cancel, _apply, _close;
    private readonly int _lines;
    private int _theme;
    private float _scale;
    private bool _ready;
    internal ArrowAppearance Result { get; private set; }
    internal PixelAppearance Pixels { get; private set; }
    internal EvaluationAppearance Evaluation { get; private set; }

    internal ArrowStyleForm(ArrowAppearance appearance,int lines) : this(lines,arrows:appearance) { }
    internal ArrowStyleForm(PixelAppearance pixels,int lines) : this(lines,pixels:pixels) { }
    internal ArrowStyleForm(EvaluationAppearance eval) : this(1,eval:eval) { }

    private ArrowStyleForm(int lines, ArrowAppearance? arrows=null, PixelAppearance? pixels=null, EvaluationAppearance? eval=null)
    {
        _pixel=pixels.HasValue;
        _eval=eval.HasValue;
        Text = _pixel ? "Pixel style" : _eval ? "Evaluation bar" : "Arrow style";
        Result = (arrows ?? ArrowAppearance.Default).Normalize();
        Pixels = (pixels ?? PixelAppearance.Default).Normalize();
        Evaluation = (eval ?? EvaluationAppearance.Default).Normalize();
        _rank=Colors==RankColors.Solid(Colors.First) ? 0 : 1;
        _lines = Math.Clamp(lines,1,Sample.Length);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = ShowIcon = false;
        TopMost = DoubleBuffered = true;
        BackColor = Canvas;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        Controls.Add(_body);
        _body.Paint += PaintSettings;
        _preview.Paint += (_,e) => DrawBoard(e.Graphics);
        LoadPieces();

        Tile Add(Control parent, string name, Action click, Action<Graphics,Rectangle,bool> draw)
        {
            var tile = new Tile { AccessibleName = name, Draw = draw, Name = name };
            tile.Click += (_,_) => click();
            parent.Controls.Add(tile);
            return tile;
        }
        string[] names=_pixel ? Enum.GetNames<PixelShape>() : _eval ? Enum.GetNames<EvalTheme>() : Enum.GetNames<ArrowShape>();
        foreach (var (name,index) in names.Select((n,i)=>(n,i)))
        {
            _shapes.Add(Add(_body,name,() =>
            {
                if (_eval) Evaluation=Evaluation with { Theme=(EvalTheme)index };
                else if (_pixel) Pixels=Pixels with { Shape=(PixelShape)index };
                else Result=Result with { Shape=(ArrowShape)index };
                Repaint();
            }, (g,r,hot) =>
            {
                bool active = index==(_eval ? (int)Evaluation.Theme : _pixel ? (int)Pixels.Shape : (int)Result.Shape);
                Fill(g,r,active ? Color.FromArgb(33,69,62) : hot ? Field : Color.FromArgb(33,38,46),7);
                if (active) Outline(g,r,Mint,7);
                DrawShape(g,r,index,active ? Mint : Ink);
                Label(g,name,new(0,29,r.Width,22),active ? Mint : Ink,13,true);
            }));
        }
        foreach (var (theme,index) in Boards.Select((v,i)=>(v,i)))
        {
            var tile = Add(_body,theme.Name,() => { _theme = index; Repaint(); }, (g,r,hot) =>
            {
                var square = new Rectangle((r.Width-18)/2,(r.Height-18)/2,18,18);
                Fill(g,square,Rgb(theme.Light),4);
                using var dark = new SolidBrush(Rgb(theme.Dark));
                g.FillRectangle(dark,square.Left,square.Top,9,9);
                g.FillRectangle(dark,square.Left+9,square.Top+9,9,9);
                if (_theme == index || hot) Outline(g,Rectangle.Inflate(square,3,3),_theme == index ? Mint : Muted,6);
            });
            _tip.SetToolTip(tile,theme.Name + " board");
            _themes.Add(tile);
        }
        if (!_eval)
        {
            for(int i=0;i<=6;i++)
            {
                int rank=i;
                var button=Add(_body,i==0 ? "All" : $"Rank {i}",() => { _rank=rank; Repaint(); },(g,r,hot) =>
                {
                    bool active=_rank==rank;
                    Fill(g,r,active ? Color.FromArgb(33,69,62) : hot ? Field : Color.FromArgb(33,38,46),5);
                    if(active) Outline(g,r,Mint,5);
                    if(rank!=0)
                    {
                        using var dot=new SolidBrush(Rgb(Colors[rank]));
                        using var border=new Pen(Color.FromArgb(110,Color.White));
                        int x=r.Width/2-13;
                        g.FillEllipse(dot,x,12,10,10);
                        g.DrawEllipse(border,x,12,10,10);
                    }
                    Label(g,rank==0 ? "All" : rank.ToString(),new(rank==0 ? 0 : 7,0,r.Width,r.Height+2),active ? Mint : Ink,13,true);
                });
                _ranks.Add(button);
                _tip.SetToolTip(button,i==0 ? "Set one color for all lines" : i==1 ? "Best move" : $"Move ranked {i}");
            }
            _spectrum=Add(_body,"Spectrum",() => { _rank=1; SetColors(RankColors.Spectrum); },(g,r,hot) =>
            {
                Fill(g,r,hot ? Field : Color.FromArgb(33,38,46),5);
                for(int i=0;i<3;i++)
                {
                    using var b=new SolidBrush(Rgb(RankColors.Spectrum[i+1]));
                    g.FillRectangle(b,r.Width/2-9+i*7,10,5,14);
                }
            });
            _tip.SetToolTip(_spectrum,"Rank palette: green, yellow, red, blue, violet, orange");
            CreatePalette();
        }
        if (_pixel)
        {
            foreach(var corner in Enum.GetValues<PixelCorner>())
            {
                var tile=Add(_body,corner.ToString(),()=>{ Pixels=Pixels with { Corner=corner }; Repaint(); },(g,r,hot)=>
                {
                    bool active=Pixels.Corner==corner;
                    Fill(g,r,active ? Color.FromArgb(33,69,62) : hot ? Field : Color.FromArgb(33,38,46),5);
                    if (active) Outline(g,r,Mint,5);
                    int x=r.Width/2-9;
                    using var pen=new Pen(active ? Mint : Muted);
                    g.DrawRectangle(pen,x,9,17,17);
                    using var dot=new SolidBrush(active ? Mint : Ink);
                    g.FillRectangle(dot,x+((int)corner%2)*8+2,11+((int)corner/2)*8,6,6);
                });
                _tip.SetToolTip(tile,corner.ToString().Replace("Left"," left").Replace("Right"," right"));
                _corners.Add(tile);
            }
        }
        if (_eval)
        {
            _score=Add(_body,"Show score",()=>{ Evaluation=Evaluation with { ShowScore=!Evaluation.ShowScore }; Repaint(); },(g,r,hot)=>
            {
                if(hot) Fill(g,r,Field,6);
                Label(g,"Score inside bar",new(0,0,r.Width-48,r.Height),Ink,14);
                Fill(g,new(r.Width-41,9,38,22),Evaluation.ShowScore ? Mint : Color.FromArgb(79,89,104),11);
                g.FillEllipse(Evaluation.ShowScore ? Brushes.Black : Brushes.White,r.Width-38+(Evaluation.ShowScore?16:0),12,16,16);
            });
        }

        void Range(string caption,int min,int max,Action<int> change,int step=5,string suffix="%")
        {
            var slider = new Slider(caption,min,max,change,step,suffix) { Name=caption, AccessibleName=caption };
            _sliders.Add(slider);
            _body.Controls.Add(slider);
        }
        if (_eval)
        {
            Range("Size",60,180,n=>{ Evaluation=Evaluation with { Size=n }; Repaint(); });
            Range("Opacity",10,100,n=>{ Evaluation=Evaluation with { Opacity=n }; Repaint(); });
            Range("Preview score",-400,400,n=>{ _sampleScore=n; Repaint(); },5,"");
        }
        else if (_pixel)
        {
            Range("Size",3,16,n=>{ Pixels=Pixels with { Size=n }; Repaint(); },1," px");
            Range("Inset",0,18,n=>{ Pixels=Pixels with { Inset=n }; Repaint(); },1," px");
            Range("Opacity",10,100,n=>{ Pixels=Pixels with { Opacity=n }; Repaint(); });
        }
        else
        {
            Range("Size",40,160,n => Change(Result with { Size=n }));
            Range("Arrowhead",50,150,n => Change(Result with { Head=n }));
            Range("Opacity",10,100,n => Change(Result with { Opacity=n }));
        }
        void CreatePalette()
        {
            foreach (int rgb in Palette)
            {
                var tile = Add(_body,$"#{rgb:X6}",() => SetColors(Colors.Set(_rank,rgb)), (g,r,hot) =>
                {
                    int d = Math.Min(24,r.Width-7);
                    var swatch = new Rectangle((r.Width-d)/2,(r.Height-d)/2,d,d);
                    using var fill = new SolidBrush(Rgb(rgb));
                    using var rim = new Pen(Color.FromArgb(80,Color.White));
                    g.FillEllipse(fill,swatch);
                    g.DrawEllipse(rim,swatch);
                    if (hot || !Mixed && SelectedRgb == rgb)
                    {
                        using var ring = new Pen(!Mixed && SelectedRgb == rgb ? Mint : Muted,1.8f);
                        g.DrawEllipse(ring,Rectangle.Inflate(swatch,3,3));
                    }
                });
                _tip.SetToolTip(tile,tile.Name);
                _swatches.Add(tile);
            }
            var picker = Add(_body,"Custom color",PickColor,(g,r,hot) =>
            {
                var box = Rectangle.Inflate(r,-2,-4);
                Fill(g,box,hot ? Field : Color.FromArgb(34,39,47),6);
                if (!Mixed && !Palette.Contains(SelectedRgb)) Outline(g,box,Mint,6);
                IconRenderer.Draw(g,["M12 5v14","M5 12h14"],new(r.Width/2-9,r.Height/2-9,18,18),Ink);
            });
            _tip.SetToolTip(picker,"Custom color");
            _swatches.Add(picker);
        }
        _close = Add(this,"Close",() => DialogResult = DialogResult.Cancel,(g,r,hot) =>
        {
            if (hot) Fill(g,r,Field,6);
            IconRenderer.Draw(g,IconRenderer.Paths.Close,new(7,7,18,18),Ink);
        });
        _tip.SetToolTip(_close,"Close");
        _reset = Add(this,"Reset",() =>
        {
            _rank=_pixel ? 1 : 0;
            _sampleScore=125;
            Pixels=PixelAppearance.Default;
            Evaluation=EvaluationAppearance.Default;
            Change(ArrowAppearance.Default with { ShowDepth = Result.ShowDepth });
        },(g,r,hot) =>
        {
            if (hot) Fill(g,r,Field,6);
            IconRenderer.Draw(g,["M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8","M3 3v5h5"],
                new(8,9,16,16),Muted);
            Label(g,"Reset",new(28,0,r.Width-28,r.Height),Ink,13);
        });
        _cancel = Add(this,"Cancel",() => DialogResult = DialogResult.Cancel,(g,r,hot) =>
        {
            Fill(g,r,hot ? Color.FromArgb(56,65,75) : Field,6);
            Label(g,"Cancel",r,Ink,13,true);
        });
        _apply = Add(this,"Apply",() => DialogResult = DialogResult.OK,(g,r,hot) =>
        {
            Fill(g,r,hot ? Color.FromArgb(145,243,210) : Mint,6);
            Label(g,"Apply",r,Canvas,13,true);
        });
        CancelButton = _cancel;
        AcceptButton = _apply;
        _body.Controls.Add(_preview);
        _preview.SendToBack();
        _ready = true;
        Fit(Screen.PrimaryScreen!.WorkingArea,DeviceDpi);
        Change(Result);
    }

    private void PickColor()
    {
        using var picker = new ColorDialog { FullOpen=true, AnyColor=true, Color=Rgb(SelectedRgb) };
        if (picker.ShowDialog(this)==DialogResult.OK)
            SetColors(Colors.Set(_rank,picker.Color.ToArgb() & 0xFFFFFF));
    }

    private void SetColors(RankColors colors)
    {
        if (_pixel) Pixels=Pixels with { Colors=colors };
        else Result=Result with { Rgb=colors.First,Overrides=colors==RankColors.Solid(colors.First) ? null : colors };
        Repaint();
    }

    private void Change(ArrowAppearance value)
    {
        Result = value.Normalize();
        Repaint();
    }

    private void Repaint()
    {
        _sliders[0].Value = _pixel ? Pixels.Size : _eval ? Evaluation.Size : Result.Size;
        _sliders[1].Value = _pixel ? Pixels.Inset : _eval ? Evaluation.Opacity : Result.Head;
        _sliders[2].Value = _pixel ? Pixels.Opacity : _eval ? _sampleScore : Result.Opacity;
        _score?.Invalidate();
        foreach (var tile in _ranks) tile.Invalidate();
        foreach (var tile in _corners) tile.Invalidate();
        _body.Invalidate();
        _preview.Invalidate();
        foreach (var tile in _shapes) tile.Invalidate();
        foreach (var tile in _themes) tile.Invalidate();
        foreach (var tile in _swatches) tile.Invalidate();
        foreach (var slider in _sliders) slider.Invalidate();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Fit(Screen.FromControl(Owner ?? this).WorkingArea,Owner?.DeviceDpi ?? DeviceDpi);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_ready) Fit(Screen.FromRectangle(e.SuggestedRectangle).WorkingArea,e.DeviceDpiNew);
    }

    internal void Fit(Rectangle area, int dpi)
    {
        // Keep the sample visible next to the controls, even on a short
        // laptop display. Portrait displays get a compact stacked layout.
        int controls=_pixel ? 436 : 400;
        int panel=controls+118;
        bool tall = area.Width * (panel+16) < area.Height * 680 && area.Width < 680*dpi/96f;
        _scale = tall ? Math.Min(dpi/96f,Math.Min(area.Width / 360f,area.Height / (panel+242f)))
                      : Math.Min(dpi/96f,Math.Min(area.Width / 680f,area.Height / (panel+16f)));
        int Px(int n) => (int)Math.Round(n*_scale);
        int width = Math.Min(772,(int)(area.Width/_scale)-16);
        if (tall) width = Math.Min(width,424);
        int board = tall ? Math.Min(Math.Min(width-60,306),(int)(area.Height/_scale)-panel-70) : Math.Min(332,(width-72)/2);
        int top = tall ? board+54 : 0;
        int height = top+panel;
        int available = height-118;
        int edge = width;
        int left = tall ? 18 : board+46;
        int col = edge-left-(tall ? 18 : 22);
        SuspendLayout();
        _body.SuspendLayout();
        Bounds = new Rectangle(area.X+(area.Width-Px(width))/2,area.Y+(area.Height-Px(height))/2,Px(width),Px(height));
        void Place(Control c,int x,int y,int w,int h)
        {
            if (c is Tile t) t.ScaleFactor = _scale;
            if (c is Slider s) s.ScaleFactor = _scale;
            c.Bounds = Rectangle.FromLTRB(Px(x),Px(y),Px(x+w),Px(y+h));
        }
        Place(_body,0,56,width,available);
        int bx = tall ? (edge-board)/2 : 22;
        Place(_preview,bx,40,board,board);
        for (int i=0;i<3;i++) Place(_themes[i],(tall ? width-18 : bx+board)-90+i*30,3,30,30);
        for (int i=0;i<3;i++) Place(_shapes[i],left+i*(col+8)/3,top+34,(col+8)/3-8,54);
        for (int i=0;i<_ranks.Count;i++) Place(_ranks[i],left+i*(col+4)/8,top+121,(col+4)/8-4,36);
        if (_spectrum!=null) Place(_spectrum,left+7*(col+4)/8,top+121,(col+4)/8-4,36);
        for (int i=0;i<_swatches.Count;i++) Place(_swatches[i],left+i*col/9,top+161,col/9,36);
        for (int i=0;i<_corners.Count;i++) Place(_corners[i],left+98+i*(col-94)/4,top+200,(col-94)/4-4,36);
        if (_score!=null) Place(_score,left,top+100,col,42);
        for (int i=0;i<3;i++) Place(_sliders[i],left,top+(_eval ? 150+i*82 : (_pixel ? 242 : 203)+i*63),col,62);
        Place(_close,width-48,12,32,32);
        Place(_reset,12,height-48,82,34);
        Place(_cancel,width-204,height-48,84,34);
        Place(_apply,width-110,height-48,92,34);
        _body.ResumeLayout();
        ResumeLayout();
        Invalidate(true);
    }

    private void PaintSettings(object? sender,PaintEventArgs e)
    {
        if (!_ready) return;
        var g = e.Graphics;
        g.ScaleTransform(_scale,_scale);
        int x = (int)Math.Round(_shapes[0].Left/_scale), y=(int)Math.Round(_shapes[0].Top/_scale)-34;
        int w = (int)(_sliders[0].Width/_scale);
        Label(g,"Live preview",new(y == 0 ? 22 : 18,0,146,35),Ink,14);
        Label(g,_eval ? "Colors" : "Shape",new(x,y,w,34),Ink,14);
        if (_eval) return;
        Label(g,"Color by rank",new(x,y+89,w-94,32),Ink,14);
        Label(g,Mixed ? "Mixed" : $"#{SelectedRgb:X6}",new(x+w-92,y+89,90,32),Muted,13,far:true);
        if (_pixel) Label(g,"Placement",new(x,y+200,97,36),Ink,14);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_ready) return;
        var g = e.Graphics;
        g.ScaleTransform(_scale,_scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w=(int)Math.Round(ClientSize.Width/_scale), h=(int)Math.Round(ClientSize.Height/_scale);
        IconRenderer.Draw(g,_pixel ? IconRenderer.Paths.SquareDot : _eval ? IconRenderer.Paths.Activity :
            IconRenderer.Paths.ArrowUpRight,new(16,12,32,32),Mint);
        Label(g,Text,new(52,0,w-108,56),Ink,19);
        using var rule = new Pen(Color.FromArgb(56,63,74));
        g.DrawRectangle(rule,0,0,w-1,h-1);
        g.DrawLine(rule,1,55,w-1,55);
        g.DrawLine(rule,1,h-62,w-1,h-62);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result == (IntPtr)1 && _ready && PointToClient(Cursor.Position).Y < _body.Top)
            m.Result = (IntPtr)2;
    }

    private void LoadPieces()
    {
        var assembly = typeof(ArrowStyleForm).Assembly;
        foreach (char c in Position.Distinct().Where(c=>c!='.'))
        {
            string key = (char.IsUpper(c) ? "w" : "b")+char.ToUpperInvariant(c);
            var name = assembly.GetManifestResourceNames().Single(n=>n.EndsWith($".AnalysisBoardPieces.{key}.png"));
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var source = Image.FromStream(stream);
            _pieces.Add(c,new Bitmap(source));
        }
    }

    private void DrawShape(Graphics g,Rectangle r,int index,Color ink)
    {
        if (_eval)
        {
            var (light,dark)=(Evaluation with { Theme=(EvalTheme)index }).Colors;
            var box=new Rectangle(r.Width/2-24,11,48,14);
            Fill(g,box,dark,3);
            using var brush=new SolidBrush(light);
            g.FillRectangle(brush,box.X+21,box.Y,27,14);
            Outline(g,box,Muted,3);
        }
        else if (_pixel)
        {
            using var brush=new SolidBrush(ink);
            using var pen=new Pen(ink,2f);
            for (int i=0;i<2;i++)
            {
                var rect=new Rectangle(r.Width/2-18+23*i,11,12,12);
                switch ((PixelShape)index)
                {
                    case PixelShape.Circle:
                        if(i==0) g.FillEllipse(brush,rect); else g.DrawEllipse(pen,rect);
                        break;
                    case PixelShape.Diamond:
                        Point[] points=[new(rect.X+6,10),new(rect.X+13,17),new(rect.X+6,24),new(rect.X-1,17)];
                        if(i==0) g.FillPolygon(brush,points); else g.DrawPolygon(pen,points);
                        break;
                    default:
                        if(i==0) g.FillRectangle(brush,rect); else g.DrawRectangle(pen,rect);
                        break;
                }
            }
        }
        else
        {
            var sample=ArrowAppearance.Default with { Shape=(ArrowShape)index,Rgb=ink.ToArgb() & 0xFFFFFF,Opacity=100 };
            sample.Draw(g,new(r.Width*.3f,26),new(r.Width*.7f,9),21,1);
        }
    }

    private void DrawBoard(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(_scale,_scale);
        int side=(int)Math.Round(_preview.Width/_scale);
        if (_eval)
        {
            // Reserve the widest rail so the board stays still during a drag.
            int rail=Evaluation.Width();
            int offset=(Evaluation with { ShowScore=true,Size=180 }).Width()+8;
            int height=side-offset;
            var slot=new Rectangle(offset-8-rail,offset/2,rail,height);
            Evaluation.Draw(g,slot,1,.5+_sampleScore/800d,false,_sampleScore/100d,false,0);
            g.TranslateTransform(offset,offset/2);
            side=height;
        }
        var board = new Rectangle(0,0,side,side);
        using var clip = Rounded(board,7);
        g.SetClip(clip);
        var theme = Boards[_theme];
        using var light = new SolidBrush(Rgb(theme.Light));
        using var dark = new SolidBrush(Rgb(theme.Dark));
        g.SmoothingMode = SmoothingMode.None;
        for(int i=0;i<64;i++)
        {
            int x = i%8, y=i/8;
            var cell = Rectangle.FromLTRB(x*side/8,y*side/8,(x+1)*side/8,(y+1)*side/8);
            g.FillRectangle((x+y)%2==0 ? light : dark,cell);
            if (_pieces.TryGetValue(Position[i],out var piece))
                g.DrawImage(piece,Rectangle.Inflate(cell,-1,-1));
        }
        if (_eval) return;
        int lines=Math.Max(_rank,_lines);
        if (_pixel)
        {
            // Pixel sizes are physical, not DPI-scaled like the rest of the editor.
            g.ResetTransform();
            Pixels.Draw(g,_preview.ClientRectangle,Sample[..lines],overlay:false);
        }
        else for(int i=lines-1;i>=0;i--) Result.DrawMove(g,board,Sample[i],lines,side/8f,false);
    }

    private static Color Rgb(int rgb) => Color.FromArgb(unchecked((int)0xff000000)|rgb);

    private static void Label(Graphics g,string text,Rectangle box,Color ink,int size,bool center=false,bool far=false)
    {
        using var font = new Font("Segoe UI Semibold",size,GraphicsUnit.Pixel);
        using var brush = new SolidBrush(ink);
        using var format = new StringFormat { LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,
            Alignment=center ? StringAlignment.Center : far ? StringAlignment.Far : StringAlignment.Near };
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.DrawString(text,font,brush,box,format);
    }

    private static GraphicsPath Rounded(Rectangle box,int radius)
    {
        var path = new GraphicsPath();
        path.AddRoundedRectangle(box,new Size(radius,radius));
        return path;
    }

    private static void Fill(Graphics g,Rectangle box,Color color,int radius)
    {
        using var shape = Rounded(box,radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush,shape);
    }

    private static void Outline(Graphics g,Rectangle box,Color color,int radius)
    {
        using var shape = Rounded(box,radius);
        using var stroke = new Pen(color,1.3f);
        g.DrawPath(stroke,shape);
    }

    private sealed class Surface : Panel
    {
        public Surface() { DoubleBuffered = true; }
    }

    private sealed class Tile : Button
    {
        public float ScaleFactor = 1;
        public Action<Graphics,Rectangle,bool> Draw = null!;
        private bool _hot;
        public Tile() { Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot=true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot=false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(Canvas);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(ScaleFactor,ScaleFactor);
            var bounds = new Rectangle(1,1,(int)Math.Round(Width/ScaleFactor)-2,(int)Math.Round(Height/ScaleFactor)-2);
            Draw(g,bounds,_hot);
            if (Focused && ShowFocusCues) Outline(g,bounds,Ink,6);
        }
    }

    private sealed class Slider : Control
    {
        public float ScaleFactor = 1;
        public int Value;
        private readonly int _min,_max,_step;
        private readonly string _suffix;
        private readonly Action<int> _change;
        internal Slider(string caption,int min,int max,Action<int> change,int step,string suffix)
        {
            Text=caption;
            _min=min;
            _max=max;
            _change=change;
            _step=step;
            _suffix=suffix;
            DoubleBuffered = TabStop = true;
            AccessibleRole = AccessibleRole.Slider;
        }
        private void Drag(int x)
        {
            double ratio = Math.Clamp((x/ScaleFactor-9)/(Width/ScaleFactor-18),0,1);
            _change(_min + _step*(int)Math.Round(ratio*(_max-_min)/_step));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || e.Y < 31*ScaleFactor) return;
            Focus();
            _dragging=true;
            Capture=true;
            Drag(e.X);
        }
        private bool _dragging;
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) _dragging=false;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = _dragging || e.Y >= 31*ScaleFactor ? Cursors.Hand : Cursors.Default;
            if (_dragging && Capture && e.Button == MouseButtons.Left) Drag(e.X);
        }
        protected override void OnMouseUp(MouseEventArgs e) { _dragging=false; base.OnMouseUp(e); Capture=false; }
        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int next = e.KeyCode switch
            {
                Keys.Left or Keys.Down => Value-_step, Keys.Right or Keys.Up => Value+_step,
                Keys.Home => _min, Keys.End => _max, _ => Value
            };
            if (next != Value) { _change(Math.Clamp(next,_min,_max)); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(ScaleFactor,ScaleFactor);
            int w=(int)Math.Round(Width/ScaleFactor);
            Label(g,Text,new(0,0,w-82,32),Ink,14);
            var box=new Rectangle(w-66,4,64,25);
            Fill(g,box,Color.FromArgb(34,52,52),5);
            Label(g,_suffix=="" ? EvaluationAppearance.ScoreText(Value/100d,false,0) : $"{Value}{_suffix}",box,Mint,13,true);
            int x=9+(w-18)*(Value-_min)/(_max-_min);
            using var rail = new Pen(Color.FromArgb(71,81,94),4) { StartCap=LineCap.Round, EndCap=LineCap.Round };
            g.DrawLine(rail,9,47,w-9,47);
            rail.Color=Mint;
            g.DrawLine(rail,9,47,x,47);
            using var thumb=new SolidBrush(Focused ? Mint : Ink);
            g.FillEllipse(thumb,x-7,40,14,14);
            if (Focused && ShowFocusCues) Outline(g,new(1,1,w-2,59),Mint,5);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tip.Dispose();
            foreach (var piece in _pieces.Values) piece.Dispose();
            _pieces.Clear();
        }
        base.Dispose(disposing);
    }
}
