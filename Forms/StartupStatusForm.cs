using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace ChessKit
{
    internal sealed class StartupStatusForm : Form
    {
        private const int BaseWidth = 624, BaseHeight = 260;
        private static readonly Color Mint = Color.FromArgb(119, 246, 202);
        private static readonly string VersionText = "v" + typeof(StartupStatusForm).Assembly.GetName().Version?.ToString(3);
        private readonly WinFormsTimer _pulse = new() { Interval = 32 };
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Font _wordmark = new("Segoe UI", 57, FontStyle.Bold, GraphicsUnit.Pixel);
        private readonly Font _caption = new("Segoe UI", 16, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly Font _mono = new("Consolas", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        private Bitmap? _scene;
        private string _status = "Preparing application...";
        private int? _percent;
        private bool _busy = true;

        public StartupStatusForm()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = ShowIcon = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(8, 15, 17);
            ForeColor = Color.White;
            Text = "ChessKit starting";
            AccessibleDescription = _status;
            BorderlessFormDrag.Enable(this);
            _pulse.Tick += (_, _) => Invalidate(new Rectangle(0, ClientSize.Height * 4 / 5,
                ClientSize.Width, ClientSize.Height / 5 + 2));
            FitScreen(Screen.FromPoint(Cursor.Position).WorkingArea, DeviceDpi);
        }

        private void FitScreen(Rectangle work, int dpi)
        {
            float scale = Math.Min(Math.Max(1f, dpi / 96f),
                Math.Min(work.Width / (float)BaseWidth, work.Height / (float)BaseHeight));
            if (scale <= 0) return;
            int width = (int)Math.Round(BaseWidth * scale), height = (int)Math.Round(BaseHeight * scale);
            Bounds = new Rectangle(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            FitScreen(Screen.FromRectangle(e.SuggestedRectangle).WorkingArea, e.DeviceDpiNew);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            _scene?.Dispose();
            _scene = null;
            base.OnSizeChanged(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Disposing && !IsDisposed) _pulse.Enabled = Visible && _busy && SystemInformation.IsMenuAnimationEnabled;
        }

        public void SetStatus(string status, int? progressPercent = null, bool indeterminate = false)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                if (IsHandleCreated)
                    BeginInvoke(new Action(() => SetStatus(status, progressPercent, indeterminate)));
                return;
            }
            _status = string.IsNullOrWhiteSpace(status) ? "Preparing application..." : status.Trim();
            _percent = progressPercent is int n ? Math.Clamp(n, 0, 100) : null;
            _busy = indeterminate || !_percent.HasValue;
            AccessibleDescription = _busy ? _status : $"{_status} {_percent}%";
            _pulse.Enabled = Visible && _busy && SystemInformation.IsMenuAnimationEnabled;
            Invalidate();
        }

        // Decode and resample only on first paint or monitor scale changes.
        private Bitmap BuildScene()
        {
            var scene = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(scene);
            g.Clear(BackColor);
            using var stream = typeof(StartupStatusForm).Assembly.GetManifestResourceStream("ChessKit.StartupKnight");
            if (stream != null)
            {
                using var image = Image.FromStream(stream);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, ClientRectangle);
            }
            g.ScaleTransform(ClientSize.Width / (float)BaseWidth, ClientSize.Height / (float)BaseHeight);
            using var shade = new LinearGradientBrush(new Rectangle(0, 160, BaseWidth, 57),
                Color.Transparent, Color.FromArgb(225, 5, 14, 17), LinearGradientMode.Vertical);
            g.FillRectangle(shade, 0, 160, BaseWidth, 56);
            using var band = new SolidBrush(Color.FromArgb(225, 5, 14, 17));
            g.FillRectangle(band, 0, 216, BaseWidth, BaseHeight - 216);
            using var edge = new Pen(Color.FromArgb(88, 123, 188, 171));
            g.DrawRectangle(edge, .5f, .5f, BaseWidth - 1, BaseHeight - 1);
            using var accent = new SolidBrush(Mint);
            using var muted = new SolidBrush(Color.FromArgb(175, 198, 196));
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString("ChessKit", _wordmark, Brushes.White, 27, 62);
            g.DrawString("AI BOARD RECOGNITION", _mono, accent, 35, 141);
            g.DrawString(VersionText, _mono, muted, 35, 28);
            return scene;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
            var g = e.Graphics;
            _scene ??= BuildScene();
            g.DrawImageUnscaled(_scene, 0, 0);
            g.ScaleTransform(ClientSize.Width / (float)BaseWidth, ClientSize.Height / (float)BaseHeight);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var accent = new SolidBrush(Mint);
            using var status = new SolidBrush(Color.FromArgb(225, 238, 236));
            using var format = new StringFormat { FormatFlags = StringFormatFlags.NoWrap,
                Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
            g.DrawString(_status, _caption, status, new RectangleF(34, 191, 473, 30), format);
            format.Alignment = StringAlignment.Far;
            if (!_busy)
                g.DrawString($"{_percent}%", _mono, accent, new RectangleF(512, 191, 78, 30), format);
            const int width = BaseWidth - 72;
            using var track = new SolidBrush(Color.FromArgb(46, 69, 69));
            g.FillRectangle(track, 36, 228, width, 5);
            if (!_busy)
                g.FillRectangle(accent, 36, 228, width * _percent.GetValueOrDefault() / 100f, 5);
            else
            {
                // A moving highlight signals activity, not an invented percentage.
                float phase = _pulse.Enabled ? _clock.ElapsedMilliseconds % 1500 / 1500f : .5f;
                float x = 36 + (width - 164) * (.5f - .5f * MathF.Cos(phase * 2 * MathF.PI));
                using var sweep = new LinearGradientBrush(new RectangleF(x, 227, 164, 7),
                    track.Color, Mint, LinearGradientMode.Horizontal);
                sweep.SetBlendTriangularShape(.5f);
                g.FillRectangle(sweep, x, 228, 164, 5);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _pulse.Dispose();
                _wordmark.Dispose();
                _caption.Dispose();
                _mono.Dispose();
                _scene?.Dispose();
                _scene = null;
            }
            base.Dispose(disposing);
        }
    }
}
