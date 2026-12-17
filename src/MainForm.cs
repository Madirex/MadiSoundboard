using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using NAudio.CoreAudioApi;

namespace MadiSoundboard
{
    internal sealed class MainForm : Form
    {
        private static readonly Color Canvas = Color.FromArgb(22, 23, 33);
        private static readonly Color Panel = Color.FromArgb(32, 34, 48);
        private static readonly Color TextColor = Color.FromArgb(246, 245, 255);
        private static readonly Color Secondary = Color.FromArgb(178, 181, 202);
        private static readonly Color Accent = Color.FromArgb(85, 67, 196);
        private static readonly Color Green = Color.FromArgb(110, 229, 179);
        private readonly Library library;
        private Settings Settings { get { return library.Settings; } }
        private readonly Dictionary<int, Clip> registered = new Dictionary<int, Clip>();
        private readonly HashSet<Clip> unavailable = new HashSet<Clip>();
        private readonly ComboBox mic = new ComboBox();
        private readonly ComboBox headphones = new ComboBox();
        private readonly ComboBox reduction = new ComboBox();
        private readonly DataGridView grid = new DataGridView();
        private readonly Label route = new Label();
        private readonly Label notice = new Label();
        private readonly Label count = new Label();
        private readonly NumericUpDown voice;
        private readonly NumericUpDown sounds;
        private readonly CheckBox mute = new CheckBox();
        private readonly CheckBox startup = new CheckBox();
        private readonly Button connect;
        private readonly Button refresh;
        private readonly Button edit;
        private readonly Button remove;
        private AudioEngine audio;
        private string outputId;
        private int nextHotkey;

        public MainForm(Library library)
        {
            this.library = library;
            Text = "Madi Soundboard";
            Font = new Font("Segoe UI", 10);
            ForeColor = TextColor;
            BackColor = Canvas;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1000, 678);
            MinimumSize = new Size(1016, 599);
            StartPosition = FormStartPosition.CenterScreen;

            var title = AddLabel("Madi Soundboard", 24, 21, 390, 40, TextColor);
            title.Font = new Font("Segoe UI", 23, FontStyle.Bold);
            route.SetBounds(485, 29, 490, 28);
            route.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            route.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(route);

            AddLabel("Micrófono físico", 24, 85, 295, 23, Secondary);
            AddLabel("Auriculares", 351, 85, 295, 23, Secondary);
            AddLabel("Reducción de ruido del micrófono", 678, 85, 297, 23, Secondary);
            AddCombo(mic, 24);
            AddCombo(headphones, 351);
            AddCombo(reduction, 678);
            reduction.Items.AddRange(new[] { "Desactivada", "Suave", "Alta" });
            reduction.SelectedIndex = Math.Max(0, Math.Min(2, Settings.NoiseStrength));
            reduction.SelectedIndexChanged += (sender, args) =>
            {
                Settings.NoiseStrength = reduction.SelectedIndex;
                if (audio != null)
                    audio.SetNoiseReduction(Settings.NoiseStrength);
                SaveSettings();
            };

            connect = AddButton("Conectar audio", 24, 150, 152, ToggleAudio, true);
            refresh = AddButton("Actualizar", 185, 150, 105, RefreshDevices);
            AddLabel("Voz %", 351, 155, 55, 24, Secondary);
            voice = AddVolume(407, Settings.VoiceVolume, "Volumen de voz");
            AddLabel("Sonidos %", 497, 155, 80, 24, Secondary);
            sounds = AddVolume(579, Settings.SoundsVolume, "Volumen general de sonidos");
            mute.SetBounds(678, 153, 212, 28);
            mute.Text = "Silenciar micrófono";
            mute.Checked = Settings.Muted;
            mute.CheckedChanged += (sender, args) => UpdateLevels();
            Controls.Add(mute);
            startup.SetBounds(24, 193, 265, 26);
            startup.Text = "Iniciar con Windows";
            startup.Checked = Startup.Enabled;
            startup.Click += (sender, args) =>
            {
                try { Startup.SetEnabled(startup.Checked); }
                catch (Exception error)
                {
                    startup.Checked = !startup.Checked;
                    SetNotice("No se pudo cambiar el inicio con Windows: " + error.Message, true);
                }
            };
            Controls.Add(startup);
            voice.ValueChanged += (sender, args) => UpdateLevels();
            sounds.ValueChanged += (sender, args) => UpdateLevels();

            var heading = AddLabel("Biblioteca local", 24, 245, 230, 34, TextColor);
            heading.Font = new Font("Segoe UI", 17, FontStyle.Bold);
            count.SetBounds(265, 251, 185, 27);
            count.ForeColor = Secondary;
            Controls.Add(count);
            AddButton("Importar WAV o MP3", 24, 290, 180, Import, true);
            edit = AddButton("Editar sonido", 213, 290, 130, Edit);
            remove = AddButton("Eliminar", 352, 290, 93, Remove);
            AddButton("Detener sonidos", 806, 290, 169, StopSounds).Anchor = AnchorStyles.Top | AnchorStyles.Right;

            SetUpGrid();
            notice.SetBounds(24, 638, 952, 23);
            notice.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            notice.AutoEllipsis = true;
            Controls.Add(notice);
            UpdateRoute();
        }

        protected override void OnShown(EventArgs args)
        {
            RefreshDevices();
            if (!string.IsNullOrEmpty(Settings.Headphones) && SelectedId(headphones) == Settings.Headphones
                && (string.IsNullOrEmpty(outputId) || (SelectedId(mic) == Settings.Microphone && outputId == Settings.VirtualOutput)))
                ToggleAudio();
            foreach (var clip in Settings.Clips)
                if (clip.HotkeyKey != 0 && !Register(clip))
                    unavailable.Add(clip);
            RefreshGrid(null);
            if (unavailable.Count > 0)
                SetNotice("Algunos atajos están ocupados. Puedes cambiarlos en Editar sonido.", true);
            base.OnShown(args);
        }

        protected override void OnFormClosed(FormClosedEventArgs args)
        {
            Disconnect();
            foreach (int id in registered.Keys)
                Hotkeys.UnregisterHotKey(Handle, id);
            base.OnFormClosed(args);
        }

        protected override void WndProc(ref Message message)
        {
            Clip clip;
            if (message.Msg == Hotkeys.Message && registered.TryGetValue(message.WParam.ToInt32(), out clip))
            {
                if (audio != null && Enabled && Application.OpenForms.Count == 1)
                    Play(clip);
                return;
            }
            base.WndProc(ref message);
        }

        private Label AddLabel(string text, int x, int y, int width, int height, Color foreground)
        {
            var label = new Label { Text = text, ForeColor = foreground };
            label.SetBounds(x, y, width, height);
            Controls.Add(label);
            return label;
        }

        private Button AddButton(string label, int x, int y, int width, Action action, bool primary = false)
        {
            var button = new Button
            {
                Text = label, FlatStyle = FlatStyle.Flat, BackColor = primary ? Accent : Panel,
                ForeColor = TextColor, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(65, 68, 91);
            button.SetBounds(x, y, width, 34);
            button.Click += (sender, args) => action();
            Controls.Add(button);
            return button;
        }

        private void AddCombo(ComboBox combo, int x)
        {
            combo.SetBounds(x, 109, 297, 29);
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.DropDownWidth = 470;
            combo.FlatStyle = FlatStyle.Flat;
            combo.BackColor = Panel;
            combo.ForeColor = TextColor;
            Controls.Add(combo);
        }

        private NumericUpDown AddVolume(int x, int value, string name)
        {
            var control = new NumericUpDown
            {
                Maximum = 150, Increment = 5, Value = Math.Max(0, Math.Min(150, value)),
                AccessibleName = name, BackColor = Panel, ForeColor = TextColor
            };
            control.SetBounds(x, 154, 64, 29);
            Controls.Add(control);
            return control;
        }

        private void SetUpGrid()
        {
            grid.SetBounds(24, 336, 951, 287);
            grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            grid.BackgroundColor = Panel;
            grid.BorderStyle = BorderStyle.None;
            grid.GridColor = Color.FromArgb(53, 56, 76);
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeight = 38;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(39, 42, 59);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Secondary;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
            grid.DefaultCellStyle.BackColor = Panel;
            grid.DefaultCellStyle.ForeColor = TextColor;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(56, 51, 94);
            grid.DefaultCellStyle.SelectionForeColor = TextColor;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.MultiSelect = false;
            grid.ReadOnly = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.RowTemplate.Height = 40;
            grid.Columns.Add(new DataGridViewButtonColumn { HeaderText = "", Width = 100, FlatStyle = FlatStyle.Flat });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Sonido", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Atajo global", Width = 235 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Volumen", Width = 110 });
            foreach (DataGridViewColumn column in grid.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.CellContentClick += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.ColumnIndex == 0)
                    Play((Clip)grid.Rows[args.RowIndex].Tag);
            };
            grid.SelectionChanged += (sender, args) => UpdateSelection();
            grid.KeyDown += (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter || SelectedClip == null)
                    return;
                args.SuppressKeyPress = true;
                Play(SelectedClip);
            };
            Controls.Add(grid);
        }

        private Clip SelectedClip { get { return grid.CurrentRow == null ? null : grid.CurrentRow.Tag as Clip; } }

        private void RefreshGrid(Clip selected)
        {
            grid.Rows.Clear();
            foreach (var clip in Settings.Clips)
            {
                string shortcut = Hotkeys.Describe(clip.HotkeyModifiers, clip.HotkeyKey);
                if (unavailable.Contains(clip))
                    shortcut += " (ocupado)";
                int row = grid.Rows.Add("Reproducir", clip.Name, shortcut, clip.Volume + " %");
                grid.Rows[row].Tag = clip;
                if (clip == selected)
                    grid.CurrentCell = grid.Rows[row].Cells[1];
            }
            int total = Settings.Clips.Count;
            count.Text = total == 1 ? "1 sonido" : total + " sonidos";
            UpdateSelection();
        }

        private void UpdateSelection()
        {
            edit.Enabled = remove.Enabled = SelectedClip != null;
        }

        private sealed class Endpoint
        {
            public readonly string Id;
            public readonly string Name;
            public Endpoint(string id, string name) { Id = id; Name = name; }
            public bool IsCable { get { return Contains("CABLE ") && Contains("VB-Audio"); } }
            public bool IsVirtual { get { return Contains("VB-Audio") || Contains("Virtual") || Contains("Voicemod") || Contains("Dummy"); } }
            private bool Contains(string text) { return Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0; }
            public override string ToString() { return Name; }
        }

        private static string SelectedId(ComboBox combo)
        {
            var item = combo.SelectedItem as Endpoint;
            return item == null ? null : item.Id;
        }

        private static List<Endpoint> Endpoints(MMDeviceEnumerator enumerator, DataFlow flow)
        {
            var list = new List<Endpoint>();
            foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
                using (device) list.Add(new Endpoint(device.ID, device.FriendlyName));
            return list.OrderBy(item => item.Name).ToList();
        }

        private static string PhysicalDefault(MMDeviceEnumerator enumerator, DataFlow flow, List<Endpoint> list)
        {
            try
            {
                using (var device = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia))
                {
                    if (list.Any(item => item.Id == device.ID && !item.IsVirtual))
                        return device.ID;
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }
            var physical = list.FirstOrDefault(item => !item.IsVirtual);
            return physical == null ? null : physical.Id;
        }

        private static void Fill(ComboBox combo, List<Endpoint> endpoints, string desired, string fallback)
        {
            combo.Items.Clear();
            combo.Items.AddRange(endpoints.ToArray());
            combo.SelectedItem = endpoints.FirstOrDefault(item => item.Id == desired)
                ?? endpoints.FirstOrDefault(item => item.Id == fallback);
        }

        private void RefreshDevices()
        {
            try
            {
                using (var enumerator = new MMDeviceEnumerator())
                {
                    var inputs = Endpoints(enumerator, DataFlow.Capture);
                    var outputs = Endpoints(enumerator, DataFlow.Render);
                    outputId = DriverInstaller.FindEndpoint(enumerator, DataFlow.Render);
                    if (DriverInstaller.FindEndpoint(enumerator, DataFlow.Capture) == null)
                        outputId = null;
                    Fill(mic, inputs.Where(item => !item.IsCable).ToList(), SelectedId(mic) ?? Settings.Microphone, PhysicalDefault(enumerator, DataFlow.Capture, inputs));
                    Fill(headphones, outputs.Where(item => !item.IsCable).ToList(), SelectedId(headphones) ?? Settings.Headphones, PhysicalDefault(enumerator, DataFlow.Render, outputs));
                    UpdateRoute();
                    SetNotice(outputId == null
                        ? "Puedes escuchar los clips aquí. Para Discord, ejecuta el instalador de Madi Soundboard."
                        : "En Discord selecciona CABLE Output como dispositivo de entrada.");
                }
            }
            catch (Exception error)
            {
                SetNotice("No se pudieron leer los dispositivos: " + error.Message, true);
            }
        }

        private void ToggleAudio()
        {
            if (audio != null)
            {
                Disconnect();
                SetNotice("Audio desconectado.");
                return;
            }

            AudioEngine candidate = null;
            try
            {
                candidate = new AudioEngine();
                candidate.SetLevels((int)sounds.Value, (int)voice.Value, mute.Checked);
                candidate.Failed += error =>
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke((Action)(() =>
                        {
                            if (audio != candidate)
                                return;
                            Disconnect();
                            SetNotice("Se interrumpió el audio: " + error.Message, true);
                        }));
                };
                candidate.Start(SelectedId(headphones), outputId, SelectedId(mic), Settings.NoiseStrength);
                audio = candidate;
            }
            catch (Exception error)
            {
                if (candidate != null)
                    candidate.Dispose();
                SetNotice("No se pudo conectar: " + error.Message, true);
                return;
            }
            Settings.Headphones = SelectedId(headphones);
            Settings.VirtualOutput = outputId;
            Settings.Microphone = SelectedId(mic);
            UpdateRoute();
            SetNotice(audio.SendsToDiscord ? "En Discord, elige CABLE Output. Recibe tu voz y los sonidos." : "Los sonidos se reproducen en tus auriculares.");
            SaveSettings();
        }

        private void Disconnect()
        {
            var previous = audio;
            audio = null;
            if (previous != null)
                previous.Dispose();
            UpdateRoute();
        }

        private void UpdateRoute()
        {
            bool connected = audio != null;
            route.Text = !connected ? "Audio desconectado" : audio.SendsToDiscord ? "Discord y auriculares activos" : "Solo auriculares";
            route.ForeColor = connected ? Green : Secondary;
            connect.Text = connected ? "Desconectar audio" : "Conectar audio";
            mic.Enabled = headphones.Enabled = refresh.Enabled = !connected;
        }

        private void UpdateLevels()
        {
            Settings.SoundsVolume = (int)sounds.Value;
            Settings.VoiceVolume = (int)voice.Value;
            Settings.Muted = mute.Checked;
            if (audio != null)
                audio.SetLevels(Settings.SoundsVolume, Settings.VoiceVolume, Settings.Muted);
            SaveSettings();
        }

        private void SaveSettings()
        {
            try { library.Save(); }
            catch (Exception error) { SetNotice("No se pudieron guardar los ajustes: " + error.Message, true); }
        }

        private void Play(Clip clip)
        {
            if (audio == null)
            {
                SetNotice("Pulsa Conectar audio para reproducir los sonidos.", true);
                return;
            }
            try
            {
                audio.Play(library.PathFor(clip), clip.Volume);
                SetNotice("Reproduciendo «" + clip.Name + "»");
            }
            catch (Exception error) { SetNotice("No se pudo reproducir «" + clip.Name + "»: " + error.Message, true); }
        }

        private void StopSounds()
        {
            if (audio != null)
                audio.StopClips();
            SetNotice("Sonidos detenidos.");
        }

        private void Import()
        {
            using (var dialog = new OpenFileDialog { Filter = "Audio local (*.wav;*.mp3)|*.wav;*.mp3", Multiselect = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                Clip last = null;
                var errors = new List<string>();
                int imported = 0;
                foreach (string file in dialog.FileNames)
                {
                    try
                    {
                        last = library.Import(file);
                        imported++;
                    }
                    catch (Exception error)
                    {
                        errors.Add(System.IO.Path.GetFileName(file) + " · " + error.Message);
                    }
                }
                RefreshGrid(last);
                SetNotice(imported == 1 ? "1 sonido copiado a tu biblioteca." : imported + " sonidos copiados a tu biblioteca.");
                if (errors.Count > 0)
                    MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Archivos sin importar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private bool Register(Clip clip)
        {
            if (registered.Values.Any(other => other.HotkeyKey == clip.HotkeyKey && other.HotkeyModifiers == clip.HotkeyModifiers))
                return false;
            if (nextHotkey == 0xBFFF)
                nextHotkey = 0;
            while (registered.ContainsKey(++nextHotkey))
            {
                if (nextHotkey == 0xBFFF)
                    nextHotkey = 0;
            }
            if (!Hotkeys.Register(Handle, nextHotkey, clip.HotkeyModifiers, clip.HotkeyKey))
                return false;
            registered.Add(nextHotkey, clip);
            return true;
        }

        private void Unregister(Clip clip)
        {
            int id = registered.FirstOrDefault(pair => pair.Value == clip).Key;
            if (id == 0)
                return;
            Hotkeys.UnregisterHotKey(Handle, id);
            registered.Remove(id);
        }

        private void Edit()
        {
            Clip clip = SelectedClip;
            if (clip == null)
                return;
            using (var editor = new ClipEditor(clip))
            {
                editor.Save = () => SaveEdit(clip, editor);
                if (editor.ShowDialog(this) != DialogResult.OK)
                    return;
            }
            RefreshGrid(clip);
            SetNotice("Cambios guardados.");
        }

        private string SaveEdit(Clip clip, ClipEditor editor)
        {
            uint key = clip.HotkeyKey, modifiers = clip.HotkeyModifiers;
            string name = clip.Name;
            int volume = clip.Volume;
            bool wasUnavailable = unavailable.Contains(clip);
            bool changesKey = key != editor.HotkeyKey || modifiers != editor.HotkeyModifiers || wasUnavailable;
            if (changesKey)
            {
                Unregister(clip);
                clip.HotkeyKey = editor.HotkeyKey;
                clip.HotkeyModifiers = editor.HotkeyModifiers;
            }
            try
            {
                if (changesKey && clip.HotkeyKey != 0 && !Register(clip))
                    throw new InvalidOperationException("Ese atajo está ocupado o reservado por Windows.");
                clip.Name = editor.ClipName;
                clip.Volume = editor.Volume;
                library.Save();
                unavailable.Remove(clip);
                return null;
            }
            catch (Exception error)
            {
                if (changesKey)
                {
                    Unregister(clip);
                    clip.HotkeyKey = key;
                    clip.HotkeyModifiers = modifiers;
                    if (key != 0 && !wasUnavailable && !Register(clip))
                        unavailable.Add(clip);
                }
                clip.Name = name;
                clip.Volume = volume;
                return error.Message;
            }
        }

        private void Remove()
        {
            var clip = SelectedClip;
            if (clip == null || MessageBox.Show(this, "¿Eliminar «" + clip.Name + "» de la biblioteca?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                if (audio != null)
                    audio.StopClips();
                library.Remove(clip);
                SetNotice("Sonido eliminado.");
            }
            catch (Exception error)
            {
                SetNotice("No se pudo completar la eliminación: " + error.Message, true);
            }
            if (!Settings.Clips.Contains(clip))
            {
                Unregister(clip);
                unavailable.Remove(clip);
                RefreshGrid(null);
            }
        }

        private void SetNotice(string text, bool warning = false)
        {
            notice.Text = text;
            notice.ForeColor = warning ? Color.FromArgb(255, 189, 145) : Secondary;
        }
    }
}
