using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Drawing;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class ClipEditor : UserControl
    {
        private readonly TextBox name = new TextBox();
        private readonly TextBox shortcut = new TextBox();
        private readonly LevelField volume = new LevelField();
        private readonly LevelField pitch = new LevelField();
        private readonly LevelField speed = new LevelField();
        private readonly Label hint = new Label();
        private readonly Choice groupChoice = new Choice();
        private readonly DarkScrollBar editorScroll = new DarkScrollBar();
        private readonly Dictionary<Control, int> originalTop = new Dictionary<Control, int>();
        private int scrollOffset;
        private readonly TrimWaveControl trim = new TrimWaveControl();

        private sealed class GroupOption
        {
            public SoundGroup Group;
            public string Label;
            public override string ToString() { return Label; }
        }
        public string GroupId { get { return groupChoice.SelectedIndex <= 0 ? null : ((GroupOption)groupChoice.SelectedItem).Group.Id; } }
        public int[] HotkeyKeys { get; private set; }
        private int[] recording = new int[0];
        public string ClipName { get { return name.Text.Trim(); } }
        public int Volume { get { return (int)volume.Value; } }
        public int TrimStartMs { get { return trim.TrimStartMs; } }
        public int TrimEndMs { get { return trim.TrimEndMs; } }
        public int Pitch { get { return (int)pitch.Value; } }
        public int Speed { get { return (int)speed.Value; } }
        public Func<string> Save;
        public Func<string> SaveCopy;
        public Action Preview;
        public Action PreviewFromStart;
        public Action StopPreview;
        public Action<int> SeekPreview;

        public byte[] Cover { get; private set; }
        public readonly Clip Item;
        public Action Remove;
        public Action Dismiss;
        public Action SaveOptions;
        public bool CapturingShortcut { get { return shortcut.Focused; } }
        public bool HasTextFocus { get { return name.Focused || volume.ContainsFocus || shortcut.Focused || pitch.ContainsFocus || speed.ContainsFocus; } }
        public void FocusShortcut() { shortcut.Focus(); }
        private readonly Label status = new Label();

        public void ShowStatus(string value)
        {
            if (status.Text != value) status.Text = value;
        }
        private readonly PictureBox preview = new PictureBox();

        public ClipEditor(Clip clip, IEnumerable<SoundGroup> groups, string audioPath)
        {
            DoubleBuffered = true;
            Item = clip;
            Size = new Size(326, 760);
            AutoScroll = false;
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(26, 26, 39);
            ForeColor = Color.FromArgb(246, 245, 255);
            status.SetBounds(16, 13, 238, 24);
            status.ForeColor = Color.FromArgb(123, 227, 188);
            Controls.Add(status);
            AddButton("✕", 265, 6, 32, () => Dismiss());

            Cover = clip.Cover;
            preview.SetBounds(16, 48, 74, 74);
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = Color.FromArgb(43, 42, 62);
            preview.Paint += (sender, args) =>
            {
                if (preview.Image == null)
                    TextRenderer.DrawText(args.Graphics, "📷", Font, preview.ClientRectangle, ForeColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            preview.Click += (sender, args) => ChooseCover();
            preview.Cursor = Cursors.Hand;
            Controls.Add(preview);
            ShowCover();
            name.Text = clip.Name;
            name.MaxLength = Math.Max(160, clip.Name.Length);
            name.AccessibleName = "Nombre del sonido";
            Controls.Add(new Field(name, 101, 47, 196));
            AddButton("Miniatura", 101, 86, 108, ChooseCover);
            AddButton("Quitar", 216, 86, 81, () => { Cover = null; ShowCover(); TrySave(); });

            AddLabel("Volumen %", 16, 139, 102, 24);
            volume.Value = Math.Max(0, Math.Min(100, clip.Volume));
            volume.SetBounds(199, 129, 98, 34);
            Controls.Add(volume);
            HotkeyKeys = Hotkeys.KeysFor(clip);
            shortcut.Enter += (sender, args) => { recording = new int[0]; hint.Text = "Mantén las teclas juntas y suéltalas."; };
            shortcut.Leave += (sender, args) => { recording = new int[0]; ShowShortcut(); };
            shortcut.ReadOnly = true;
            shortcut.Cursor = Cursors.Hand;
            shortcut.AccessibleName = "Atajo global";
            Controls.Add(new Field(shortcut, 16, 170, 193));
            AddButton("Quitar", 216, 170, 81, () =>
            {
                HotkeyKeys = new int[0];
                ShowShortcut();
                TrySave();
            });
            hint.SetBounds(16, 204, 281, 33);
            hint.Font = new Font("Segoe UI", 9);
            hint.ForeColor = Color.FromArgb(185, 183, 210);
            Controls.Add(hint);
            ShowShortcut();
            name.Leave += (sender, args) => { if (ClipName != Item.Name) TrySave(); };
            name.KeyDown += (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                TrySave();
            };
            volume.ValueChanged += (sender, args) => TrySave();

            AddLabel("Modo de reproducción", 16, 232, 280, 23);
            var modes = new Choice { ForeColor = ForeColor, AccessibleName = "Modo de reproducción" };
            modes.Items.AddRange(new[] { "Reproducir y detener", "Reproducir y superponer",
                "Reproducir y pausar", "Reproducir y reiniciar", "Pulsa para bucle" });
            modes.SetBounds(16, 253, 281, 34);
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
            AddLabel("Grupo", 16, 430, 280, 24);
            groupChoice.ForeColor = ForeColor;
            groupChoice.Items.Add("Sin grupo");
            var groupList = groups.ToList();
            Action<string, int> append = null;
            append = (parent, depth) =>
            {
                foreach (var group in groupList.Where(item => item.ParentId == parent))
                {
                    groupChoice.Items.Add(new GroupOption { Group = group, Label = new string(' ', depth * 3) + group.Name });
                    if (depth < 12) append(group.Id, depth + 1);
                }
            };
            append(null, 0);
            groupChoice.SetBounds(16, 454, 281, 34);
            groupChoice.SelectedIndex = Math.Max(0, groupChoice.Items.FindIndex(item => item is GroupOption && ((GroupOption)item).Group.Id == clip.GroupId));
            Controls.Add(groupChoice);
            groupChoice.SelectedIndexChanged += (sender, args) => TrySave();

            AddLabel("Editar audio (arrastra los bordes)", 16, 500, 280, 24);
            trim.SetBounds(16, 526, 281, 118);
            trim.AccessibleName = "Recorte de audio";
            Controls.Add(trim);
            trim.LoadAudio(audioPath);
            trim.TrimStartMs = Math.Max(0, clip.TrimStartMs);
            trim.TrimEndMs = Math.Max(0, clip.TrimEndMs);
            trim.TrimChanged += (s, e) => { /* live visual only */ };
            trim.SeekRequested += ms => { if (SeekPreview != null) SeekPreview(ms); };

            AddLabel("Pitch (semitonos)", 16, 652, 170, 24);
            pitch.Minimum = -12; pitch.Maximum = 12; pitch.Step = 1; pitch.Value = Math.Max(-12, Math.Min(12, clip.Pitch));
            pitch.SetBounds(199, 646, 98, 34); pitch.AccessibleName = "Pitch"; Controls.Add(pitch);
            AddLabel("Velocidad (%)", 16, 686, 170, 24);
            speed.Minimum = 50; speed.Maximum = 200; speed.Step = 5; speed.Value = Math.Max(50, Math.Min(200, clip.Speed == 0 ? 100 : clip.Speed));
            speed.SetBounds(199, 680, 98, 34); speed.AccessibleName = "Velocidad"; Controls.Add(speed);

            AddButton("|◀", 16, 724, 44, () => { if (PreviewFromStart != null) PreviewFromStart(); });
            AddButton("▶", 66, 724, 44, () => { if (Preview != null) Preview(); });
            AddButton("■", 116, 724, 44, () => { if (StopPreview != null) StopPreview(); });

            AddButton("Guardar copia", 16, 766, 140, () => { string err = SaveCopy == null ? "No disponible." : SaveCopy(); hint.Text = err ?? "Copia guardada."; });
            AddButton("Guardar", 162, 766, 135, () => { if (TrySave()) Dismiss(); }, true);
            AddButton("Eliminar", 16, 806, 103, () => Remove()).ForeColor = Color.LightSalmon;

            foreach (Control control in Controls.Cast<Control>().ToArray()) originalTop[control] = control.Top;
            editorScroll.SetBounds(Width - 11, 0, 10, Height);
            editorScroll.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            editorScroll.Scrolled = SetEditorScroll;
            Controls.Add(editorScroll);
            MouseWheel += EditorMouseWheel;
            foreach (Control control in Controls.Cast<Control>().ToArray()) BindWheel(control);
            Resize += (sender, args) => LayoutEditorScroll();
            LayoutEditorScroll();
        }

        private void BindWheel(Control control)
        {
            control.MouseWheel += EditorMouseWheel;
            foreach (Control child in control.Controls) BindWheel(child);
        }

        private void LayoutEditorScroll()
        {
            if (editorScroll == null || originalTop.Count == 0) return;
            int bottom = originalTop.Max(item => item.Value + item.Key.Height + item.Key.Margin.Bottom);
            editorScroll.Maximum = Math.Max(0, bottom + Math.Max(96, ClientSize.Height / 2) - ClientSize.Height);
            editorScroll.Visible = editorScroll.Maximum > 0;
            SetEditorScroll(scrollOffset);
        }

        private void SetEditorScroll(int value)
        {
            scrollOffset = Math.Max(0, Math.Min(editorScroll.Maximum, value));
            foreach (var item in originalTop) item.Key.Top = item.Value - scrollOffset;
            editorScroll.Value = scrollOffset;
        }

        private void EditorMouseWheel(object sender, MouseEventArgs args)
        {
            if (editorScroll.Maximum == 0 || args.Delta == 0) return;
            var handled = args as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            SetEditorScroll(scrollOffset - Math.Sign(args.Delta) * 86);
        }

        public void SetPlayhead(int ms)
        {
            trim.PositionMs = ms;
        }

        public void MovePlayhead(int deltaMs)
        {
            trim.MovePlayhead(deltaMs);
        }

        private CheckBox Option(string text, int y, bool value)
        {
            var option = new Switch { Text = text, Checked = value };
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

        public void RecordShortcut(int[] held, bool down)
        {
            if (!CapturingShortcut) return;
            if (down && held.Length == 1 && held[0] == (int)Keys.Escape)
            {
                recording = new int[0];
                name.Focus();
                return;
            }
            if (down && held.Length >= recording.Length)
            {
                recording = held;
                shortcut.Text = Hotkeys.Describe(recording);
            }
            if (held.Length == 0 && recording.Length != 0)
            {
                HotkeyKeys = recording;
                recording = new int[0];
                if (TrySave()) name.Focus();
                else
                {
                    HotkeyKeys = Hotkeys.KeysFor(Item);
                    shortcut.Text = HotkeyKeys.Length == 0 ? "Haz clic y pulsa las teclas" : Hotkeys.Describe(HotkeyKeys);
                }
            }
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
            shortcut.Text = HotkeyKeys == null || HotkeyKeys.Length == 0 ? "Haz clic y pulsa las teclas" : Hotkeys.Describe(HotkeyKeys);
            hint.Text = "Mantén las teclas juntas y suéltalas.";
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


