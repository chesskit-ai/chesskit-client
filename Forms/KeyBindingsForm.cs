namespace ChessKit
{
    internal sealed class KeyBindingsForm : Form
    {
        private readonly Dictionary<HotkeyCommand, ComboBox> _comboBoxes = new();
        private readonly KeyCaptureBox _autoMoveKeyBox;
        private readonly Label _statusLabel;
        private readonly Button _saveButton;
        private readonly HotkeyBindings _bindings;

        public HotkeyBindings Result => _bindings.Clone();

        public KeyBindingsForm(HotkeyBindings current)
        {
            _bindings = current.Clone();
            _bindings.Normalize();

            Text = "ChessKit  |  Key bindings";
            StudioVisual.Apply(this,StudioVisual.Board,IconRenderer.Paths.Keyboard);
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(440, 536);
            MinimumSize = new Size(456, 576);
            BackColor = Color.FromArgb(19,21,25);
            ForeColor = Color.FromArgb(238, 238, 242);
            Font = new Font("Segoe UI Semibold", 10f);

            _autoMoveKeyBox = new KeyCaptureBox(_bindings.PlayAutoMove, key =>
                _comboBoxes.Values.Any(combo => Equals(combo.SelectedItem, key))
                    ? $"{HotkeyBindings.KeyDisplayName(key)} is already assigned." : null);

            var title = new Label
            {
                Text = "Key bindings",
                AutoSize = false,
                Left = 22,
                Top = 14,
                Width = 380,
                Height = 32,
                Font = new Font(Font.FontFamily, 16f, FontStyle.Bold),
                ForeColor = StudioVisual.Board
            };
            Controls.Add(title);

            int y = 64;
            foreach (HotkeyCommand command in Enum.GetValues<HotkeyCommand>())
            {
                var label = new Label
                {
                    Text = GetCommandLabel(command),
                    Left = 24,
                    Top = y + 4,
                    Width = 210,
                    Height = 28,
                    TextAlign = ContentAlignment.MiddleLeft
                };
                Controls.Add(label);

                if (command == HotkeyCommand.PlayAutoMove)
                {
                    _autoMoveKeyBox.Bounds = new Rectangle(260, y, 154, 30);
                    Controls.Add(_autoMoveKeyBox);
                    y += 38;
                    continue;
                }

                var combo = new StudioSelector
                {
                    Left = 260,
                    Top = y,
                    Width = 154,
                    Height = 30,
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    BackColor = Color.FromArgb(42,48,58),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat
                };
                for (Keys key = Keys.F1; key <= Keys.F12; key++)
                    combo.Items.Add(key);
                combo.SelectedItem = _bindings.GetKey(command);
                combo.SelectedIndexChanged += (_, _) => ValidateBindings();
                Controls.Add(combo);
                _comboBoxes[command] = combo;
                y += 38;
            }

            _statusLabel = new Label
            {
                Left = 24,
                Top = y + 4,
                Width = 390,
                Height = 34,
                ForeColor = Color.FromArgb(180, 185, 195)
            };
            Controls.Add(_statusLabel);

            int buttonTop = ClientSize.Height - 78;

            var resetButton = CreateButton("Defaults", 24, buttonTop, 110);
            resetButton.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            resetButton.Click += (_, _) =>
            {
                var defaults = new HotkeyBindings();
                foreach (HotkeyCommand command in Enum.GetValues<HotkeyCommand>())
                {
                    if (command == HotkeyCommand.PlayAutoMove) _autoMoveKeyBox.SetBinding(defaults.PlayAutoMove);
                    else _comboBoxes[command].SelectedItem = defaults.GetKey(command);
                }
                ValidateBindings();
            };
            Controls.Add(resetButton);

            var cancelButton = CreateButton("Cancel", 224, buttonTop, 90);
            cancelButton.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;
            Controls.Add(cancelButton);

            _saveButton = CreateButton("Save", 324, buttonTop, 90, primary: true);
            _saveButton.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            _saveButton.Click += (_, _) =>
            {
                if (!ValidateBindings())
                    return;

                foreach (var pair in _comboBoxes)
                    _bindings.SetKey(pair.Key, (Keys)pair.Value.SelectedItem!);
                _bindings.PlayAutoMove = _autoMoveKeyBox.Binding;
                DialogResult = DialogResult.OK;
            };
            Controls.Add(_saveButton);

            _autoMoveKeyBox.BindingChanged += () => ValidateBindings();
            _autoMoveKeyBox.CaptureCancelled += () => ValidateBindings();
            _autoMoveKeyBox.ValidationFailed += message =>
            {
                _statusLabel.Text = message;
                _statusLabel.ForeColor = Color.FromArgb(255, 120, 120);
                _saveButton.Enabled = false;
            };

            Layout += (_, _) =>
            {
                // The Layout handler runs at runtime against the live (already
                // DPI-scaled) ClientSize, so the bottom inset literal must itself
                // be scaled to keep the buttons flush with the bottom at high DPI.
                // (Identity at 100% — Dpi.Scale(this, 78) == 78 at 96 DPI.)
                int top = ClientSize.Height - Dpi.Scale(this, 78);
                resetButton.Top = top;
                cancelButton.Top = top;
                _saveButton.Top = top;
            };

            ValidateBindings();
        }

        private bool ValidateBindings()
        {
            var selected = _comboBoxes.ToDictionary(p => p.Key, p => (Keys)p.Value.SelectedItem!);
            selected[HotkeyCommand.PlayAutoMove] = _autoMoveKeyBox.Binding;
            var duplicate = selected
                .GroupBy(p => p.Value)
                .FirstOrDefault(g => g.Count() > 1);

            if (duplicate != null)
            {
                _statusLabel.ForeColor = Color.FromArgb(255, 120, 120);
                _statusLabel.Text = $"{duplicate.Key} is assigned more than once.";
                _saveButton.Enabled = false;
                return false;
            }

            if (selected.Any(p => !HotkeyBindings.IsValidKey(p.Key, p.Value)))
            {
                _statusLabel.ForeColor = Color.FromArgb(255, 120, 120);
                _statusLabel.Text = "Invalid key binding.";
                _saveButton.Enabled = false;
                return false;
            }

            _statusLabel.ForeColor = Color.FromArgb(130, 220, 160);
            _statusLabel.Text = "Bindings look good.";
            _saveButton.Enabled = true;
            return true;
        }

        private Button CreateButton(string text, int x, int y, int width, bool primary = false)
        {
            return new AnalysisBoardForm.StudioButton
            {
                Text = text,
                Left = x,
                Top = y,
                Width = width,
                Height = 42,
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? StudioVisual.Board : Color.FromArgb(42,48,58),
                ForeColor = primary ? BackColor : Color.White,
                UseVisualStyleBackColor = false,
                TextAlign = ContentAlignment.MiddleCenter
            };
        }

        private static string GetCommandLabel(HotkeyCommand command) => command switch
        {
            HotkeyCommand.ToggleOverlay => "Enable / disable overlay",
            HotkeyCommand.AnalyzeWhite => "Analyze as White",
            HotkeyCommand.AnalyzeBlack => "Analyze as Black",
            HotkeyCommand.AnalyzeBoth => "Analyze both sides",
            HotkeyCommand.CopyFen => "Copy FEN",
            HotkeyCommand.ToggleEngineLines => "Engine lines",
            HotkeyCommand.ToggleEvalBar => "Eval bar",
            HotkeyCommand.PlayAutoMove => "Semi Auto move",
            _ => command.ToString()
        };
    }
}
