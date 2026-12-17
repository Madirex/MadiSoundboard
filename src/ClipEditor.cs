using System;
using System.IO;
using System.Drawing.Imaging;
using System.Drawing;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class ClipEditor : UserControl
    {
        private readonly TextBox name = new TextBox();
        private readonly TextBox shortcut = new TextBox();
        private readonly NumericUpDown volume = new NumericUpDown();
        private readonly Label hint = new Label();
        public uint HotkeyModifiers { get; private set; }
        public uint HotkeyKey { get; private set; }
        public string ClipName { get { return name.Text.Trim(); } }
        public int Volume { get { return (int)volume.Value; } }
        public Func<string> Save;

        public byte[] Cover { get; private set; }
        public readonly Clip Item;
        public Action Remove;
        public Action Dismiss;
        public Action SaveOptions;
        public bool CapturingShortcut { get { return shortcut.Focused; } }
        public void FocusShortcut() { shortcut.Focus(); }
        private readonly Label status = new Label();

        public void ShowStatus(string value)
        {
            if (status.Text != value) status.Text = value;
        }
        private readonly PictureBox preview = new PictureBox();

        public ClipEditor(Clip clip)
        {
            Item = clip;
            Size = new Size(326, 530);
            AutoScroll = true;
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(26, 26, 39);
            ForeColor = Color.FromArgb(246, 245, 255);
            status.SetBounds(16, 13, 238, 24);
            status.ForeColor = Color.FromArgb(123, 227, 188);
            Controls.Add(status);
            AddButton("×", 265, 6, 32, () => Dismiss());

            Cover = clip.Cover;
            preview.SetBounds(16, 48, 74, 74);
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = Color.FromArgb(43, 42, 62);
            preview.Paint += (sender, args) =>
            {
                if (preview.Image == null)
                    TextRenderer.DrawText(args.Graphics, "＋", Font, preview.ClientRectangle, ForeColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            preview.Click += (sender, args) => ChooseCover();
            preview.Cursor = Cursors.Hand;
            Controls.Add(preview);
            ShowCover();
            name.Text = clip.Name;
            name.SetBounds(101, 48, 196, 28);
            name.MaxLength = Math.Max(160, clip.Name.Length);
            name.AccessibleName = "Nombre del sonido";
            Controls.Add(name);
            AddButton("Miniatura", 101, 86, 108, ChooseCover);
            AddButton("Quitar", 216, 86, 81, () => { Cover = null; ShowCover(); TrySave(); });

            AddLabel("Volumen %", 16, 139, 102, 24);
            volume.Maximum = 100;
            volume.Increment = 5;
            volume.Value = Math.Max(0, Math.Min(100, clip.Volume));
            volume.SetBounds(121, 136, 74, 26);
            Controls.Add(volume);
            HotkeyKey = clip.HotkeyKey;
            HotkeyModifiers = clip.HotkeyModifiers;
            shortcut.SetBounds(16, 174, 193, 26);
            shortcut.ReadOnly = true;
            shortcut.Cursor = Cursors.Hand;
            shortcut.AccessibleName = "Atajo global";
            Controls.Add(shortcut);
            AddButton("Quitar", 216, 170, 81, () =>
            {
                HotkeyModifiers = HotkeyKey = 0;
                ShowShortcut();
                TrySave();
            });
            hint.SetBounds(16, 204, 281, 33);
            hint.Font = new Font("Segoe UI", 9);
            hint.ForeColor = Color.FromArgb(185, 183, 210);
            Controls.Add(hint);
            ShowShortcut();
            foreach (Control control in new Control[] { name, shortcut, volume })
            {
                control.ForeColor = ForeColor;
                control.BackColor = Color.FromArgb(43, 42, 62);
            }
            name.Leave += (sender, args) => { if (ClipName != Item.Name) TrySave(); };
            name.KeyDown += (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                TrySave();
            };
            volume.ValueChanged += (sender, args) => TrySave();

            AddLabel("Modo de reproducción", 16, 232, 280, 23);
            var modes = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = name.BackColor, ForeColor = ForeColor, AccessibleName = "Modo de reproducción"
            };
            modes.Items.AddRange(new[] { "Reproducir y detener", "Reproducir y superponer",
                "Reproducir y pausar", "Reproducir y reiniciar", "Pulsa para bucle" });
            modes.SetBounds(16, 254, 281, 28);
            modes.SelectedIndex = (int)clip.Mode;
            Controls.Add(modes);
            AddLabel("Opciones de reproducción", 16, 293, 280, 24);
            var stop = Option("Detener otros sonidos", 316, clip.StopOthers);
            var silence = Option("Silenciar otros sonidos", 343, clip.MuteOthers);
            var voice = Option("Silenciar voz", 370, clip.MuteVoice);
            var loop = Option("Bucle", 397, clip.Loop);
            loop.Enabled = clip.Mode != PlaybackMode.Hold;
            modes.SelectedIndexChanged += (sender, args) =>
            {
                clip.Mode = (PlaybackMode)modes.SelectedIndex;
                loop.Enabled = clip.Mode != PlaybackMode.Hold;
                SaveOptions();
            };
            stop.Click += (sender, args) =>
            {
                if (stop.Checked) silence.Checked = false;
                UpdateOptions(stop, silence, voice, loop);
            };
            silence.Click += (sender, args) =>
            {
                if (silence.Checked) stop.Checked = false;
                UpdateOptions(stop, silence, voice, loop);
            };
            voice.Click += (sender, args) => UpdateOptions(stop, silence, voice, loop);
            loop.Click += (sender, args) => UpdateOptions(stop, silence, voice, loop);
            AddButton("Eliminar", 16, 435, 103, () => Remove()).ForeColor = Color.LightSalmon;
            AddButton("Listo", 190, 435, 107, () => { if (TrySave()) Dismiss(); }, true);
        }

        private CheckBox Option(string text, int y, bool value)
        {
            var option = new CheckBox { Text = text, Checked = value };
            option.SetBounds(16, y, 280, 25);
            Controls.Add(option);
            return option;
        }

        private void UpdateOptions(CheckBox stop, CheckBox silence, CheckBox voice, CheckBox loop)
        {
            Item.StopOthers = stop.Checked;
            Item.MuteOthers = silence.Checked;
            Item.MuteVoice = voice.Checked;
            Item.Loop = loop.Checked;
            SaveOptions();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (!shortcut.Focused)
                return base.ProcessCmdKey(ref message, keyData);
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Tab || key == Keys.Escape || key == Keys.Enter)
                return base.ProcessCmdKey(ref message, keyData);
            if (key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu)
                return true;

            uint modifiers = 0;
            if ((keyData & Keys.Control) != 0) modifiers |= Hotkeys.Control;
            if ((keyData & Keys.Alt) != 0) modifiers |= Hotkeys.Alt;
            if ((keyData & Keys.Shift) != 0) modifiers |= Hotkeys.Shift;
            if ((key < Keys.F1 || key > Keys.F11) && (modifiers & (Hotkeys.Control | Hotkeys.Alt)) == 0)
            {
                hint.Text = "Usa F1–F11 o una combinación con Ctrl o Alt.";
                return true;
            }
            HotkeyKey = (uint)key;
            HotkeyModifiers = modifiers;
            ShowShortcut();
            if (TrySave()) name.Focus();
            return true;
        }

        private void ChooseCover()
        {
            using (var dialog = new OpenFileDialog { Filter = "Portada|*.png;*.jpg;*.jpeg;*.bmp;*.gif" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (var original = Image.FromFile(dialog.FileName))
                    using (var square = new Bitmap(300, 300))
                    using (var graphics = Graphics.FromImage(square))
                    using (var stream = new MemoryStream())
                    {
                        int side = Math.Min(original.Width, original.Height);
                        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        graphics.DrawImage(original, new Rectangle(0, 0, 300, 300),
                            (original.Width - side) / 2, (original.Height - side) / 2, side, side, GraphicsUnit.Pixel);
                        square.Save(stream, ImageFormat.Jpeg);
                        Cover = stream.ToArray();
                    }
                    ShowCover();
                    TrySave();
                }
                catch (Exception) { hint.Text = "No se pudo leer esa imagen. Prueba otra portada."; }
            }
        }

        private void ShowCover()
        {
            if (preview.Image != null) preview.Image.Dispose();
            preview.Image = null;
            if (Cover == null) return;
            using (var stream = new MemoryStream(Cover))
            using (var image = Image.FromStream(stream))
                preview.Image = new Bitmap(image);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && preview.Image != null) preview.Image.Dispose();
            base.Dispose(disposing);
        }

        private void ShowShortcut()
        {
            shortcut.Text = HotkeyKey == 0 ? "Haz clic y pulsa el atajo" : Hotkeys.Describe(HotkeyModifiers, HotkeyKey);
            hint.Text = "Usa F1–F11 o una combinación con Ctrl o Alt.";
        }

        private bool TrySave()
        {
            string error = ClipName.Length == 0 ? "Escribe un nombre para el sonido." : Save();
            hint.Text = error ?? "Cambios guardados";
            return error == null;
        }

        private void AddLabel(string text, int x, int y, int width, int height)
        {
            var label = new Label { Text = text };
            label.SetBounds(x, y, width, height);
            Controls.Add(label);
        }

        private Button AddButton(string title, int x, int y, int width, Action action, bool primary = false)
        {
            var button = new Pill
            {
                Text = title, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = primary ? Color.FromArgb(85, 67, 196) : Color.FromArgb(39, 42, 59)
            };
            button.FlatAppearance.BorderColor = button.BackColor;
            button.SetBounds(x, y, width, 34);
            button.Click += (sender, args) => action();
            Controls.Add(button);
            return button;
        }
    }
}
