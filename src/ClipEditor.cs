using System;
using System.IO;
using System.Drawing.Imaging;
using System.Drawing;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class ClipEditor : Form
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
        public bool RemoveRequested { get; private set; }
        private readonly PictureBox preview = new PictureBox();

        public ClipEditor(Clip clip, bool focusShortcut)
        {
            Text = "Editar sonido";
            ClientSize = new Size(456, 415);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(22, 23, 33);
            ForeColor = Color.FromArgb(246, 245, 255);

            AddLabel("Nombre", 18, 19, 418, 22);
            name.Text = clip.Name;
            name.SetBounds(18, 44, 418, 28);
            name.MaxLength = Math.Max(160, clip.Name.Length);
            Controls.Add(name);

            AddLabel("Atajo global", 18, 83, 295, 22);
            HotkeyKey = clip.HotkeyKey;
            HotkeyModifiers = clip.HotkeyModifiers;
            shortcut.SetBounds(18, 109, 301, 28);
            shortcut.ReadOnly = true;
            shortcut.Cursor = Cursors.Hand;
            shortcut.AccessibleName = "Pulsa la combinación del atajo global";
            Controls.Add(shortcut);
            AddButton("Quitar atajo", 327, 106, 109, () =>
            {
                HotkeyModifiers = HotkeyKey = 0;
                ShowShortcut();
            });
            hint.SetBounds(18, 144, 418, 44);
            hint.ForeColor = Color.FromArgb(178, 181, 202);
            Controls.Add(hint);
            ShowShortcut();

            AddLabel("Volumen del sonido %", 18, 193, 184, 28);
            volume.Maximum = 150;
            volume.Increment = 5;
            volume.Value = Math.Max(0, Math.Min(150, clip.Volume));
            volume.SetBounds(212, 190, 62, 28);
            Controls.Add(volume);

            Cover = clip.Cover;
            preview.SetBounds(18, 230, 104, 104);
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = Color.FromArgb(43, 42, 62);
            Controls.Add(preview);
            ShowCover();
            AddButton("Elegir portada", 137, 245, 145, ChooseCover);
            AddButton("Quitar portada", 137, 286, 145, () => { Cover = null; ShowCover(); });
            foreach (Control control in new Control[] { name, shortcut, volume })
            {
                control.ForeColor = ForeColor;
                control.BackColor = Color.FromArgb(43, 42, 62);
            }
            if (focusShortcut)
                Shown += (sender, args) => shortcut.Focus();
            AddButton("Eliminar", 18, 361, 100, () => { RemoveRequested = true; Close(); }).ForeColor = Color.LightSalmon;
            AcceptButton = AddButton("Guardar", 336, 361, 100, TrySave, true);
            CancelButton = AddButton("Cancelar", 225, 361, 102, () => DialogResult = DialogResult.Cancel);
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

        private void TrySave()
        {
            string error = ClipName.Length == 0 ? "Escribe un nombre para el sonido." : Save();
            if (error == null)
                DialogResult = DialogResult.OK;
            else
                hint.Text = error;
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
