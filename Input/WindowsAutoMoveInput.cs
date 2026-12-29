using System.Runtime.InteropServices;

namespace ChessKit
{
    internal sealed class WindowsAutoMoveInput : IAutoMoveInput
    {
        private readonly Func<AutoMoveObservation, bool> _isCurrent;
        private readonly Action<string> _log;
        private readonly IPlatform _platform;
        public string FailureReason { get; private set; } = "";
        public bool RequiresManualRecovery { get; private set; }

        public WindowsAutoMoveInput(Func<AutoMoveObservation, bool> isCurrent, Action<string>? log = null, IPlatform? platform = null)
        {
            _isCurrent = isCurrent;
            _log = log ?? (_ => { });
            _platform = platform ?? new WindowsPlatform();
        }

        public Point CursorPosition => _platform.CursorPosition;
        public bool IsReady(AutoMoveObservation observation)
        {
            FailureReason = !_isCurrent(observation) ? "Tracked board state changed" :
                _platform.ReadinessRejection(observation) ?? "";
            return FailureReason.Length == 0;
        }

        public bool TryMovePointer(AutoMoveObservation observation, Point point)
        {
            if (!IsReady(observation)) return false;
            if (!TryBuildClickInputs(point, _platform.DesktopBounds, out var inputs))
            {
                FailureReason = "Pointer path leaves the desktop";
                return false;
            }
            var result = _platform.Send([inputs[0]]);
            if (result.Sent == 1) return true;
            FailureReason = $"Pointer move failed (error {result.Error})";
            return false;
        }

        public Point? FindPromotionChoice(AutoMoveObservation observation, Point destination)
        {
            if (!IsReady(observation) || _platform.PointRejection(destination, observation.Window) != null)
                return null;
            foreach (bool horizontal in new[] { false, true })
            {
                var strip = PromotionPicker.Bounds(observation.BoardBounds, destination, horizontal);
                if (!observation.WindowBounds.Contains(strip) || !_platform.DesktopBounds.Contains(strip))
                    continue;
                using var image = ScreenCapture.CaptureRegionGdi(strip, out var captured);
                if (captured != strip) continue;
                var choice = PromotionPicker.Find(image, observation, destination, horizontal);
                if (choice.HasValue) return choice;
            }
            return null;
        }

        public bool TryClick(AutoMoveObservation observation, Point point) =>
            Click(observation, point, observation.BoardBounds);

        public bool TryChoosePromotion(AutoMoveObservation observation, Point destination, Point point)
        {
            // Only a freshly re-identified picker can authorize a click above the board.
            if (observation.Move.Length != 5 || FindPromotionChoice(observation, destination) != point ||
                Math.Abs(CursorPosition.X - destination.X) > 24 || Math.Abs(CursorPosition.Y - destination.Y) > 24)
            {
                FailureReason = "Promotion menu or cursor changed";
                return false;
            }
            return Click(observation, point, PromotionPicker.Bounds(observation.BoardBounds, destination,
                horizontal: point.Y < observation.BoardBounds.Top));
        }

        private bool Click(AutoMoveObservation observation, Point point, Rectangle allowed)
        {
            FailureReason = "";
            RequiresManualRecovery = false;
            Rectangle desktop = _platform.DesktopBounds;
            string? rejection = !allowed.Contains(point) ? "Click target is outside the board or picker" :
                !IsReady(observation) ? FailureReason :
                _platform.PointRejection(point, observation.Window);
            if (rejection != null) return Fail(rejection);
            if (!TryBuildClickInputs(point, desktop, out var inputs)) return Fail("Click target is outside the physical desktop");
            Point before = CursorPosition;
            // Move, down and up enter the same input batch. A physical mouse
            // movement cannot split the positioning from the button events.
            if (!IsReady(observation) || _platform.PointRejection(point, observation.Window) != null)
                return Fail("Board focus or click target changed before input");
            var result = _platform.Send(inputs);
            LogInput($"[AUTO] input move={observation.Move}; target={point}; before={before}; desktop={desktop}; " +
                $"absolute={inputs[0].Mouse.X},{inputs[0].Mouse.Y}; inserted={result.Sent}/{inputs.Length}; error={result.Error}");
            if (result.Sent == inputs.Length) return true;
            // A partial batch might contain down without up. Release without
            // moving again; never retry the click or leave a synthetic drag.
            if (result.Sent >= 2)
            {
                var released = _platform.Send([new MouseInputEvent { Mouse = new MouseData { Flags = 0x0004 } }]);
                LogInput($"[AUTO] input partial-batch release inserted={released.Sent}/1; error={released.Error}");
                if (released.Sent != 1)
                {
                    RequiresManualRecovery = true;
                    return Fail("Windows could not release the mouse button; release it and re-enable Auto Move");
                }
            }
            return Fail($"Windows accepted {result.Sent}/{inputs.Length} input events (error {result.Error}); check app permissions");

            bool Fail(string reason)
            {
                FailureReason = reason;
                LogInput($"[AUTO] input rejected: {reason}; move={observation.Move}; target={point}; board={observation.BoardBounds}; desktop={desktop}");
                return false;
            }
        }

        private void LogInput(string message)
        {
            // Diagnostics must never prevent releasing a partially inserted down.
            try { _log(message); } catch { }
        }

        internal static bool TryBuildClickInputs(Point point, Rectangle desktop, out MouseInputEvent[] inputs)
        {
            inputs = [];
            if (desktop.Width <= 0 || desktop.Height <= 0 || desktop.Width > 65536 || desktop.Height > 65536 || !desktop.Contains(point))
                return false;
            // Normalize the physical pixel's center, including negative monitor origins.
            int x = (int)(((2L * (point.X - desktop.Left) + 1) * 65536) / (2L * desktop.Width));
            int y = (int)(((2L * (point.Y - desktop.Top) + 1) * 65536) / (2L * desktop.Height));
            const uint absoluteMove = 0x0001 | 0x4000 | 0x8000;
            inputs = [Event(absoluteMove), Event(absoluteMove | 0x0002), Event(absoluteMove | 0x0004)];
            return true;

            MouseInputEvent Event(uint flags) => new() { Mouse = new MouseData { X = x, Y = y, Flags = flags } };
        }

        internal readonly record struct InputResult(uint Sent, int Error);
        internal interface IPlatform
        {
            Point CursorPosition { get; }
            Rectangle DesktopBounds { get; }
            bool IsReady(AutoMoveObservation observation);
            string? ReadinessRejection(AutoMoveObservation observation) =>
                IsReady(observation) ? null : "Board focus or input readiness changed";
            string? PointRejection(Point point, IntPtr window);
            InputResult Send(MouseInputEvent[] inputs);
        }

        private sealed class WindowsPlatform : IPlatform
        {
            public Point CursorPosition => GetPhysicalCursorPos(out var point) ? point :
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Cannot read the physical mouse position");
            public Rectangle DesktopBounds => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            public bool IsReady(AutoMoveObservation observation) => ReadinessRejection(observation) == null;
            public string? ReadinessRejection(AutoMoveObservation observation)
            {
                if (observation.Window == IntPtr.Zero || !WindowTracker.IsTrackable(observation.Window))
                    return "Tracked window is not visible or available";
                if (WindowTracker.GetForegroundWindow() != observation.Window)
                    return "Board lost foreground focus";
                if (!WindowTracker.TryGetWindowRect(observation.Window, out var rect) ||
                    new Rectangle(rect.Left, rect.Top, rect.Width, rect.Height) != observation.WindowBounds)
                    return "Window moved or resized";
                if (MouseInput.IsMouseButtonDown(1) || MouseInput.IsMouseButtonDown(2) || MouseInput.IsMouseButtonDown(4) ||
                    MouseInput.IsMouseButtonDown(5) || MouseInput.IsMouseButtonDown(6))
                    return "A mouse button is held";
                if (KeyDown(Keys.ShiftKey) || KeyDown(Keys.ControlKey) || KeyDown(Keys.Menu) ||
                    KeyDown(Keys.LWin) || KeyDown(Keys.RWin) || KeyDown(Keys.Escape))
                    return "A modifier or Escape is held";
                return null;
            }
            public string? PointRejection(Point point, IntPtr window)
            {
                if (GetAncestor(WindowFromPoint(point), 2) != window) return "Another window covers the click target";
                if (!GetClipCursor(out var clip)) return "Cannot validate the mouse clipping area";
                return Rectangle.FromLTRB(clip.Left, clip.Top, clip.Right, clip.Bottom).Contains(point)
                    ? null : "Mouse is confined outside the click target";
            }
            public InputResult Send(MouseInputEvent[] inputs)
            {
                Marshal.SetLastPInvokeError(0);
                uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<MouseInputEvent>());
                return new(sent, sent == inputs.Length ? 0 : Marshal.GetLastWin32Error());
            }
        }

        internal static bool KeyDown(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInputEvent { public uint Type; public MouseData Mouse; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseData
        {
            public int X, Y;
            public uint MouseDataValue, Flags, Time;
            public UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetPhysicalCursorPos(out Point point);
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClipCursor(out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, [In] MouseInputEvent[] inputs, int size);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    }
}
