namespace ChessKit
{
    internal sealed class MoveKeyBindingForm : Form
    {
        private readonly KeyCaptureBox _keyBox;
        internal Keys Result => _keyBox.Binding;

        public MoveKeyBindingForm(HotkeyBindings bindings)
        {
            Text = "ChessKit  |  Move key";
            StudioVisual.Apply(this,StudioVisual.Board,IconRenderer.Paths.Keyboard);
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(400, 190);
            BackColor = Color.FromArgb(19,21,25);
            ForeColor = Color.White;
            Font = new Font("Segoe UI Semibold", 10f);

            Controls.Add(new Label { Text = "Move key", Bounds = new Rectangle(20, 16, 360, 24) });
            var status = new Label { Bounds = new Rectangle(20, 88, 360, 40),
                ForeColor = Color.FromArgb(180, 185, 195) };
            var snapshot = bindings.Clone();
            _keyBox = new KeyCaptureBox(bindings.PlayAutoMove, key =>
                Enum.GetValues<HotkeyCommand>().Any(c => c != HotkeyCommand.PlayAutoMove && snapshot.GetKey(c) == key)
                    ? $"{HotkeyBindings.KeyDisplayName(key)} is already assigned." : null)
            { Bounds = new Rectangle(20, 46, 360, 32), Font = new Font("Segoe UI", 12f) };
            var save = new AnalysisBoardForm.StudioButton { Text = "Save", DialogResult = DialogResult.OK,
                Bounds = new Rectangle(284, 136, 96, 34), FlatStyle = FlatStyle.Flat,
                BackColor = StudioVisual.Board, ForeColor = BackColor };
            var cancel = new AnalysisBoardForm.StudioButton { Text = "Cancel", DialogResult = DialogResult.Cancel, BackColor=Color.FromArgb(42,48,58),
                Bounds = new Rectangle(180, 136, 96, 34), FlatStyle = FlatStyle.Flat };
            _keyBox.ValidationFailed += message => { status.Text = message; status.ForeColor = Color.FromArgb(255, 130, 130); save.Enabled = false; };
            _keyBox.BindingChanged += () => { status.Text = ""; save.Enabled = true; };
            _keyBox.CaptureCancelled += () => DialogResult = DialogResult.Cancel;
            Controls.AddRange([_keyBox, status, cancel, save]);
            AcceptButton = save;
            CancelButton = cancel;
            Shown += (_, _) => { Activate(); _keyBox.Focus(); _keyBox.BeginCapture(); };
        }
    }
}
