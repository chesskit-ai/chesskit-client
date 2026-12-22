namespace ChessKit
{
    internal sealed class KeyCaptureBox : TextBox
    {
        private readonly Func<Keys, string?> _validate;
        private bool _listening;
        private Keys _capturedKeyHeld;
        public Keys Binding { get; private set; }
        public event Action? BindingChanged;
        public event Action<string>? ValidationFailed;
        public event Action? CaptureCancelled;

        public KeyCaptureBox(Keys binding, Func<Keys, string?> validate)
        {
            _validate = validate;
            Binding = binding;
            ReadOnly = true;
            ShortcutsEnabled = false;
            TextAlign = HorizontalAlignment.Center;
            BorderStyle = BorderStyle.FixedSingle;
            BackColor = Color.FromArgb(38, 38, 43);
            ForeColor = Color.White;
            AccessibleName = "Semi Auto move key";
            Text = HotkeyBindings.KeyDisplayName(binding);
        }

        public void SetBinding(Keys key)
        {
            Binding = key;
            _capturedKeyHeld = Keys.None;
            _listening = false;
            Text = HotkeyBindings.KeyDisplayName(key);
        }

        public void BeginCapture()
        {
            _listening = true;
            Text = "Press a key...";
            Select(0, 0);
        }

        internal bool CaptureKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Escape)
            {
                SetBinding(Binding);
                CaptureCancelled?.Invoke();
                return false;
            }
            if (!HotkeyBindings.IsValidAutoMoveKey(keyData))
            {
                ValidationFailed?.Invoke("Choose a single keyboard key; Escape is reserved for Stop.");
                return false;
            }
            string? error = _validate(keyData);
            if (error != null)
            {
                ValidationFailed?.Invoke(error);
                return false;
            }
            SetBinding(keyData);
            _capturedKeyHeld = keyData;
            BindingChanged?.Invoke();
            return true;
        }

        protected override void OnEnter(EventArgs e)
        {
            base.OnEnter(e);
            BeginCapture();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            BeginCapture();
        }

        protected override void OnLeave(EventArgs e)
        {
            bool wasListening = _listening;
            SetBinding(Binding);
            if (wasListening) BindingChanged?.Invoke();
            base.OnLeave(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_capturedKeyHeld != Keys.None && keyData == _capturedKeyHeld) return true;
            if (!_listening) return base.ProcessCmdKey(ref msg, keyData);
            CaptureKey(keyData);
            return true;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == _capturedKeyHeld) _capturedKeyHeld = Keys.None;
            base.OnKeyUp(e);
        }
    }
}
