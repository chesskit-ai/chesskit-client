using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace ChessKit;

// Keep the private typeface alive while the grids can paint. It supplies
// only the SAN initials. The grid retains the original SAN for copy/sort.
internal static class ChessNotation
{
    private static readonly PrivateFontCollection Fonts = new();
    private static readonly byte[] FontBytes;
    static ChessNotation()
    {
        using var font=typeof(ChessNotation).Assembly.GetManifestResourceStream("ChessKit.Figurines")!;
        FontBytes=GC.AllocateArray<byte>(checked((int)font.Length),pinned:true);
        font.ReadExactly(FontBytes);
        Fonts.AddMemoryFont(Marshal.UnsafeAddrOfPinnedArrayElement(FontBytes,0),FontBytes.Length);
    }

    internal static void Attach(DataGridView grid,int played,int alternative)
    {
        grid.CellPainting+=(_,e)=>{
            if (e.RowIndex<0 || (e.ColumnIndex!=played && e.ColumnIndex!=alternative) || e.Graphics==null ||
                e.FormattedValue is not string {Length:>0} san || !("KQRBN".Contains(san[0]) || san.Contains('=')) ||
                e.CellStyle?.Font is not Font font || Fonts.Families.Length==0) return;
            e.Paint(e.ClipBounds,DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);
            var g=e.Graphics;
            var state=g.Save();
            try
            {
                var cell=e.CellBounds;
                g.SetClip(cell,System.Drawing.Drawing2D.CombineMode.Intersect);
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                var color=e.State.HasFlag(DataGridViewElementStates.Selected)?e.CellStyle.SelectionForeColor:e.CellStyle.ForeColor;
                using var brush=new SolidBrush(color);
                using var glyph=new Font(Fonts.Families[0],font.GetHeight(g)*.94f,FontStyle.Regular,GraphicsUnit.Pixel);
                using var format=new StringFormat(StringFormat.GenericTypographic){FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.MeasureTrailingSpaces};
                var parts=System.Text.RegularExpressions.Regex.Split(san,@"(^[KQRBN]|(?<==)[QRBN])").Where(v=>v.Length>0)
                    .Select(v=>(v,f:v.Length==1 && "KQRBN".Contains(v[0])?glyph:font)).ToArray();
                var widths=parts.Select(p=>g.MeasureString(p.v,p.f,PointF.Empty,format).Width).ToArray();
                bool centered=e.CellStyle.Alignment is DataGridViewContentAlignment.MiddleCenter or DataGridViewContentAlignment.TopCenter or DataGridViewContentAlignment.BottomCenter;
                float x=cell.X+(centered?Math.Max(2,(cell.Width-widths.Sum())/2f):e.CellStyle.Padding.Left+3);
                for(int i=0;i<parts.Length;i++)
                {
                    var (s,f)=parts[i];
                    g.DrawString(s,f,brush,x,cell.Top+(cell.Height-f.GetHeight(g))/2f,format);
                    x+=widths[i];
                }
                e.Handled=true;
            }
            finally {g.Restore(state);}
        };
    }

    internal const string InitialFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    internal static (int Number, bool White) Turn(string startFen, int ply)
    {
        var fields = startFen.Split(' ');
        int first = fields.Length >= 6 && int.TryParse(fields[5], out int n) ? Math.Max(1, n) : 1;
        int offset = ply - 1 + (fields.ElementAtOrDefault(1) == "b" ? 1 : 0);
        return (first + offset / 2, offset % 2 == 0);
    }

    internal static void AppendSetup(System.Text.StringBuilder builder, string fen)
    {
        if (fen == InitialFen) return;
        builder.AppendLine("[SetUp \"1\"]");
        builder.AppendLine($"[FEN \"{fen}\"]");
    }

    internal static (string Pieces,int Lead) Material(string fen,bool white)
    {
        var board=fen.Split(' ')[0];
        string pieces="";
        int lead=0;
        foreach(char type in "QRBNP")
        {
            int diff=(board.Count(c=>c==type)-board.Count(c=>c==char.ToLowerInvariant(type)))*(white?1:-1);
            lead+=diff*(type switch {'Q'=>9,'R'=>5,'P'=>1,_=>3});
            if(diff>0)pieces+=new string(white?char.ToLowerInvariant(type):type,diff);
        }
        return (pieces,lead);
    }
}
