namespace ChessKit
{
    internal sealed class OrientationPromptHost : IDisposable
    {
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _sync = new();
        private readonly Thread _thread;
        private ApplicationContext? _context;
        private OrientationPromptForm? _form;
        private bool _disposed;
        private bool _promptShowing;
        private int _revision;

        public event Action<bool>? DirectionChosen;
        public event Action? Dismissed;

        public OrientationPromptHost()
        {
            _thread = new Thread(RunPromptThread)
            {
                IsBackground = true,
                Name = "Orientation Prompt UI"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.Task.GetAwaiter().GetResult();
        }

        public bool TryShowPrompt(char referenceColor, Rectangle? anchorRect)
        {
            OrientationPromptForm? form;
            int revision;
            lock (_sync)
            {
                if (_disposed || _promptShowing)
                    return false;

                form = _form;
                if (form == null || form.IsDisposed || !form.IsHandleCreated)
                    return false;

                _promptShowing = true;
                revision = ++_revision;
            }

            void ShowNow()
            {
                lock (_sync)
                    if (_disposed || revision != _revision || form.IsDisposed) return;

                try
                {
                    form.ShowPrompt(referenceColor, anchorRect);
                }
                catch (Exception ex)
                {
                    CrashDiagnostics.WriteCrash("OrientationPrompt.Show", ex, terminating: false);
                    Complete(null);
                }
            }

            try
            {
                form.BeginInvoke(new Action(ShowNow));
                return true;
            }
            catch (InvalidOperationException)
            {
                lock (_sync)
                    if (revision == _revision) _promptShowing = false;
                return false;
            }
        }

        public void Hide()
        {
            OrientationPromptForm? form;
            int revision;
            lock (_sync)
            {
                form = _form;
                _promptShowing = false;
                revision = ++_revision;
            }

            if (form == null || form.IsDisposed)
                return;

            void HideNow()
            {
                lock (_sync)
                    if (_disposed || revision != _revision) return;
                if (!form.IsDisposed)
                    form.Hide();
            }

            try
            {
                if (form.InvokeRequired)
                    form.BeginInvoke(new Action(HideNow));
                else
                    HideNow();
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void Dispose()
        {
            OrientationPromptForm? form;
            ApplicationContext? context;
            lock (_sync)
            {
                if (_disposed)
                    return;

                _disposed = true;
                _promptShowing = false;
                form = _form;
                context = _context;
            }

            if (form == null || form.IsDisposed)
                return;

            void CloseNow()
            {
                context?.ExitThread();
            }

            try
            {
                if (form.InvokeRequired)
                    form.BeginInvoke(new Action(CloseNow));
                else
                    CloseNow();
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void RunPromptThread()
        {
            try
            {
                Application.EnableVisualStyles();
                using var context = new ApplicationContext();
                using var form = new OrientationPromptForm();
                _ = form.Handle;

                form.DirectionChosen += value => Complete(value);
                form.Dismissed += () => Complete(null);

                lock (_sync)
                {
                    _context = context;
                    _form = form;
                }

                _ready.TrySetResult();
                Application.Run(context);
            }
            catch (Exception ex)
            {
                CrashDiagnostics.WriteCrash("OrientationPrompt.Thread", ex, terminating: false);
            }
            finally
            {
                lock (_sync) _form = null;
                _ready.TrySetResult();
                Complete(null);
            }
        }

        private void Complete(bool? choice)
        {
            lock (_sync)
            {
                if (_disposed || !_promptShowing) return;
                _promptShowing = false;
                _revision++;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (_sync)
                    if (_disposed) return;
                try
                {
                    if (choice.HasValue) DirectionChosen?.Invoke(choice.Value);
                    else Dismissed?.Invoke();
                }
                catch (Exception ex)
                {
                    CrashDiagnostics.WriteCrash("OrientationPrompt.Callback", ex, terminating: false);
                }
            });
        }
    }
}
