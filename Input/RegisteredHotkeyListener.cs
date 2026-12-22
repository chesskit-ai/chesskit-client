using System.Runtime.InteropServices;

namespace ChessKit
{
    internal sealed class RegisteredHotkeyListener : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int BaseHotkeyId = 0x4300;
        private readonly Dictionary<int, Keys> _registered = new();
        private bool _disposed;

        public event Action<Keys>? KeyPressed;

        public RegisteredHotkeyListener()
        {
            CreateHandle(new CreateParams());
        }

        public void UpdateBindings(HotkeyBindings bindings, bool autoMoveKeyEnabled = false)
        {
            if (_disposed)
                return;

            UnregisterAll();
            bindings = bindings.Clone();
            bindings.Normalize();

            RegisterBinding(0, bindings.ToggleOverlay);
            RegisterBinding(1, bindings.AnalyzeWhite);
            RegisterBinding(2, bindings.AnalyzeBlack);
            RegisterBinding(3, bindings.AnalyzeBoth);
            RegisterBinding(4, bindings.CopyFen);
            RegisterBinding(5, bindings.ToggleEngineLines);
            RegisterBinding(6, bindings.ToggleEvalBar);
            // Ordinary keys must never be claimed system-wide: the hook only
            // consumes them while Semi Auto is armed and its board has focus.
            if (autoMoveKeyEnabled && HotkeyBindings.IsValidFunctionKey(bindings.PlayAutoMove))
                RegisterBinding(7, bindings.PlayAutoMove, noRepeat: true);
        }

        internal void SuspendBindings()
        {
            if (!_disposed) UnregisterAll();
        }

        private void RegisterBinding(int slot, Keys key, bool noRepeat = false)
        {
            if (key == Keys.None)
                return;

            int id = BaseHotkeyId + slot;
            if (RegisterHotKey(Handle, id, noRepeat ? 0x4000u : 0, (uint)key))
            {
                _registered[id] = key;
                DebugRuntime.WriteLine($"[INFO] Registered system hotkey fallback: {key}");
            }
            else
            {
                DebugRuntime.WriteLine($"[WARN] Could not register system hotkey fallback: {key}");
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && _registered.TryGetValue(m.WParam.ToInt32(), out Keys key))
            {
                if (m.WParam.ToInt32() == BaseHotkeyId + 7 &&
                    unchecked((uint)(Environment.TickCount - GetMessageTime())) >= 250) return;
                try
                {
                    KeyPressed?.Invoke(key);
                }
                catch (Exception ex)
                {
                    DebugRuntime.WriteLine($"[ERROR] Registered hotkey handler error: {ex.Message}");
                }

                return;
            }

            base.WndProc(ref m);
        }

        private void UnregisterAll()
        {
            foreach (int id in _registered.Keys.ToArray())
            {
                try { UnregisterHotKey(Handle, id); } catch { }
            }

            _registered.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            UnregisterAll();
            try { DestroyHandle(); } catch { }
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern int GetMessageTime();
    }
}
