using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Forms;
using NAudio.CoreAudioApi;

namespace MadiSoundboard
{
    internal sealed class MainForm : Form
    {
        private static readonly Color Canvas = Color.FromArgb(16, 16, 24);
        private static readonly Color Panel = Color.FromArgb(32, 34, 48);
        private static readonly Color TextColor = Color.FromArgb(246, 245, 255);
        private static readonly Color Secondary = Color.FromArgb(178, 181, 202);
        private static readonly Color Accent = Color.FromArgb(102, 79, 221);
        private static readonly Color Green = Color.FromArgb(110, 229, 179);
        private readonly Library library;
        private Settings Settings { get { return library.Settings; } }
        private Hotkeys hotkeys;
        private StreamDeckBridge streamDeck;
        private readonly HashSet<Clip> deckHeld = new HashSet<Clip>();
        private readonly Dictionary<Clip, int[]> heldChords = new Dictionary<Clip, int[]>();
        private readonly HashSet<Clip> unavailable = new HashSet<Clip>();
        private readonly Choice mic = new Choice();
        private readonly Choice headphones = new Choice();
        private readonly Switch reduction = new Switch();
        private readonly Switch gate = new Switch();
        private readonly GateSlider gateSlider = new GateSlider();
        private readonly Label gateValue = new Label();
        private readonly FlowLayoutPanel grid = new FlowLayoutPanel();
        private readonly System.Windows.Forms.Panel viewport = new System.Windows.Forms.Panel();
        private readonly DarkScrollBar scroll = new DarkScrollBar();
        private readonly FlowLayoutPanel groupsBar = new FlowLayoutPanel();
        private int scrollOffset;
        private string selectedGroupId;
        private readonly System.Windows.Forms.Panel mixer = new System.Windows.Forms.Panel();
        private readonly TextBox search = new TextBox();
        private readonly ToolTip tips = new ToolTip();
        private readonly Label route = new Label();
        private readonly Label notice = new Label();
        private readonly Label count = new Label();
        private readonly LevelField voice;
        private readonly LevelField sounds;
        private readonly CheckBox mute = new Switch();
        private readonly CheckBox startup = new Switch();
        private readonly Switch listen = new Switch();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
        private bool exiting;
        public bool StartInTray;
        private readonly Button connect;
        private readonly Button refresh;
        private AudioEngine audio;
        private ClipEditor editor;
        private readonly Timer playbackTimer = new Timer { Interval = 30 };
        private readonly HashSet<Clip> triggered = new HashSet<Clip>();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        private string outputId;
        private string inputLabel;


        public MainForm(Library library)
        {
            this.library = library;
            Text = "Madi Soundboard";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            KeyPreview = true;
            KeyDown += (sender, args) => { if (args.KeyCode == Keys.Escape) StopSounds(); };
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

            int mixerStart = Controls.Count;
            AddLabel("Micrófono físico", 24, 85, 295, 23, Secondary);
            AddLabel("Auriculares", 351, 85, 295, 23, Secondary);
            AddLabel("Procesamiento del micrófono", 678, 85, 297, 23, Secondary);
            AddCombo(mic, 24);
            AddCombo(headphones, 351);
            reduction.SetBounds(678, 107, 297, 34);
            reduction.Text = "Reducir ruido de fondo";
            reduction.Checked = Settings.NoiseStrength != 0;
            Controls.Add(reduction);
            reduction.CheckedChanged += (sender, args) =>
            {
                Settings.NoiseStrength = reduction.Checked ? 2 : 0;
                if (audio != null)
                    audio.SetNoiseReduction(Settings.NoiseStrength);
                SaveSettings();
            };

            connect = AddButton("Conectar audio", 24, 150, 152, ToggleAudio, true);
            refresh = AddButton("Actualizar", 185, 150, 105, RefreshDevices);
            AddLabel("Voz %", 322, 155, 55, 24, Secondary);
            voice = AddVolume(375, Settings.VoiceVolume, "Volumen de voz");
            AddLabel("Sonidos %", 484, 155, 80, 24, Secondary);
            sounds = AddVolume(564, Settings.SoundsVolume, "Volumen general de sonidos");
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
            listen.SetBounds(322, 193, 265, 26);
            listen.Text = "Escuchar mi micrófono";
            listen.Checked = Settings.ListenToMic;
            listen.Click += (sender, args) =>
            {
                try
                {
                    if (audio != null) audio.SetListening(listen.Checked);
                    Settings.ListenToMic = listen.Checked;
                    SaveSettings();
                }
                catch (Exception error)
                {
                    listen.Checked = Settings.ListenToMic;
                    SetNotice("No se pudo activar la escucha: " + error.Message, true);
                }
            };
            Controls.Add(listen);
            gate.SetBounds(24, 230, 265, 26);
            gate.Text = "Puerta de ruido";
            gate.Checked = Settings.GateEnabled;
            Controls.Add(gate);
            gateSlider.SetBounds(322, 228, 356, 30);
            gateSlider.Value = Settings.GateThresholdDb;
            gateSlider.Enabled = gate.Checked;
            Controls.Add(gateSlider);
            gateValue.SetBounds(690, 231, 125, 25);
            gateValue.Text = Settings.GateThresholdDb + " dB";
            gateValue.ForeColor = Secondary;
            Controls.Add(gateValue);
            gate.CheckedChanged += (sender, args) =>
            {
                Settings.GateEnabled = gate.Checked;
                gateSlider.Enabled = gate.Checked;
                if (audio != null) audio.SetNoiseGate(gate.Checked, Settings.GateThresholdDb);
                SaveSettings();
            };
            gateSlider.ValueChanged += (sender, args) =>
            {
                Settings.GateThresholdDb = gateSlider.Value;
                gateValue.Text = gateSlider.Value + " dB";
                if (audio != null) audio.SetNoiseGate(gate.Checked, gateSlider.Value);
                SaveSettings();
            };
            voice.ValueChanged += (sender, args) => UpdateLevels();
            sounds.ValueChanged += (sender, args) => UpdateLevels();

            var children = Controls.Cast<Control>().Skip(mixerStart).ToArray();
            mixer.SetBounds(0, 70, 1000, 214);
            mixer.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            mixer.BackColor = Color.FromArgb(25, 25, 38);
            Controls.Add(mixer);
            foreach (var child in children)
            {
                child.Top -= 70;
                mixer.Controls.Add(child);
            }
            mixer.Visible = false;
            AddButton("Audio", 858, 24, 116, () => mixer.Visible = !mixer.Visible).Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var toolbar = new System.Windows.Forms.Panel();
            toolbar.SetBounds(0, 78, 1000, 65);
            toolbar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(toolbar);
            var heading = AddLabel("Mis sonidos", 30, 12, 161, 35, TextColor);
            heading.Font = new Font("Segoe UI", 17, FontStyle.Bold);
            toolbar.Controls.Add(heading);
            count.SetBounds(195, 21, 60, 25);
            count.ForeColor = Secondary;
            toolbar.Controls.Add(count);
            var searchBox = new Field();
            searchBox.SetBounds(265, 13, 268, 35);
            searchBox.Controls.Add(new Label { Text = "Buscar", BackColor = Field.Fill, ForeColor = Secondary, Location = new Point(10, 7), Size = new Size(58, 24) });
            search.SetBounds(70, 8, 186, 24);
            search.BorderStyle = BorderStyle.None;
            search.BackColor = Field.Fill;
            search.ForeColor = TextColor;
            search.AccessibleName = "Buscar sonidos";
            search.TextChanged += (sender, args) => RefreshGrid(null);
            searchBox.Controls.Add(search);
            toolbar.Controls.Add(searchBox);
            var folder = AddButton("Ver perfil", 545, 13, 105, () =>
            {
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + library.ProfileFolder + "\""); }
                catch (Exception error) { SetNotice(error.Message, true); }
            });
            toolbar.Controls.Add(folder);
            folder.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var stop = AddButton("■   Detener", 661, 13, 125, StopSounds);
            var add = AddButton("＋   Añadir sonido", 799, 13, 175, Import, true);
            toolbar.Controls.Add(stop);
            toolbar.Controls.Add(add);
            stop.Anchor = add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            groupsBar.SetBounds(23, 146, 964, 45);
            groupsBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            groupsBar.AutoScroll = false;
            groupsBar.WrapContents = false;
            Controls.Add(groupsBar);
            viewport.SetBounds(23, 195, 964, 429);
            viewport.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            viewport.BackColor = Canvas;
            viewport.TabStop = true;
            viewport.Controls.Add(grid);
            grid.SetBounds(0, 0, viewport.Width - 14, viewport.Height);
            grid.AutoScroll = false;
            grid.WrapContents = true;
            scroll.SetBounds(viewport.Width - 11, 0, 10, viewport.Height);
            scroll.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            scroll.Scrolled = SetScroll;
            viewport.Controls.Add(scroll);
            scroll.BringToFront();
            Controls.Add(viewport);
            MouseWheel += ScrollWheel;
            viewport.MouseWheel += ScrollWheel;
            grid.MouseWheel += ScrollWheel;
            viewport.Resize += (sender, args) => LayoutGrid();
            Resize += (sender, args) => PositionEditor();
            playbackTimer.Tick += (sender, args) => UpdatePlayback();
            mixer.VisibleChanged += (sender, args) =>
            {
                toolbar.Top = mixer.Visible ? 290 : 78;
                groupsBar.Top = toolbar.Bottom + 3;
                viewport.Top = groupsBar.Bottom + 4;
                viewport.Height = ClientSize.Height - viewport.Top - 54;
                PositionEditor();
            };
            AllowDrop = true;
            DragEnter += (sender, args) =>
            {
                if (args.Data.GetDataPresent(DataFormats.FileDrop))
                    args.Effect = DragDropEffects.Copy;
            };
            DragDrop += (sender, args) => ImportFiles((string[])args.Data.GetData(DataFormats.FileDrop));
            notice.SetBounds(24, 638, 952, 23);
            notice.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            notice.AutoEllipsis = true;
            Controls.Add(notice);
            UpdateRoute();
            tray.Text = Text;
            tray.Icon = Icon;
            trayMenu.Items.Add("Abrir Madi Soundboard", null, (s, e) => RestoreFromTray());
            trayMenu.Items.Add("Detener sonidos", null, (s, e) => StopSounds());
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Salir", null, (s, e) => ExitApplication());
            tray.ContextMenuStrip = trayMenu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void ExitApplication()
        {
            exiting = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
            base.OnFormClosing(e);
        }

        protected override void OnShown(EventArgs args)
        {
            RefreshDevices();
            tray.Visible = true;
            bool missingHeadphones = !string.IsNullOrEmpty(Settings.Headphones) && SelectedId(headphones) != Settings.Headphones;
            bool missingMic = !string.IsNullOrEmpty(Settings.Microphone) && SelectedId(mic) != Settings.Microphone;
            if (missingHeadphones || missingMic)
                SetNotice("Falta un dispositivo guardado. Revisa la selección en Audio.", true);
            else
                ToggleAudio();
            mixer.Visible = audio == null;
            if (StartInTray && audio != null) Hide();
            else if (StartInTray) RestoreFromTray();
            try
            {
                hotkeys = new Hotkeys();
                hotkeys.Capturing = () => Visible && editor != null && editor.CapturingShortcut;
                hotkeys.CaptureChanged = (keys, down) => BeginInvoke((Action)(() => { if (editor != null) editor.RecordShortcut(keys, down); }));
                hotkeys.Triggered = clip => BeginInvoke((Action)(() => TriggerHotkey(clip)));
            }
            catch (Exception error) { SetNotice("No se pudieron iniciar los atajos: " + error.Message, true); }
            foreach (var clip in Settings.Clips)
                if (Hotkeys.KeysFor(clip).Length != 0 && !Register(clip))
                    unavailable.Add(clip);
            streamDeck = new StreamDeckBridge(
                request => (string)Invoke((Func<string>)(() => HandleDeckRequest(request))),
                () => { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)ReleaseDeckKeys); });
            RefreshGroups();
            RefreshGrid(null);
            if (unavailable.Count > 0)
                SetNotice("Algunos atajos están ocupados. Puedes cambiarlos en Editar sonido.", true);
            base.OnShown(args);
        }

        protected override void OnFormClosed(FormClosedEventArgs args)
        {
            if (streamDeck != null) streamDeck.Dispose();
            Disconnect();
            if (hotkeys != null) hotkeys.Dispose();
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            playbackTimer.Dispose();
            tips.Dispose();
            base.OnFormClosed(args);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == Program.RestoreMessage)
            {
                RestoreFromTray();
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
            var button = new Pill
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

        private void AddCombo(Choice combo, int x)
        {
            combo.SetBounds(x, 107, 297, 34);
            combo.ForeColor = TextColor;
            Controls.Add(combo);
        }

        private LevelField AddVolume(int x, int value, string name)
        {
            var control = new LevelField
            {
                Maximum = name == "Volumen de voz" ? 250 : 100,
                Value = Math.Max(0, Math.Min(name == "Volumen de voz" ? 250 : 100, value)),
                AccessibleName = name, BackColor = Panel, ForeColor = TextColor
            };
            control.SetBounds(x, 150, 98, 34);
            Controls.Add(control);
            return control;
        }

        private void RefreshGrid(Clip selected)
        {
            grid.SuspendLayout();
            scrollOffset = 0;
            foreach (var control in grid.Controls.Cast<Control>().ToArray())
            {
                tips.SetToolTip(control, null);
                control.Dispose();
            }
            int visible = 0;
            if (selectedGroupId != null)
            {
                var parent = Settings.Groups.FirstOrDefault(item => item.Id == selectedGroupId);
                var back = new FolderTile(null, true, () => OpenGroup(parent == null ? null : parent.ParentId), null);
                back.MouseWheel += ScrollWheel;
                grid.Controls.Add(back);
            }
            foreach (var group in Settings.Groups.Where(item => item.ParentId == selectedGroupId))
            {
                var folder = new FolderTile(group, false, () => OpenGroup(group.Id), () => EditGroup(group));
                folder.MouseWheel += ScrollWheel;
                grid.Controls.Add(folder);
            }
            foreach (var clip in Settings.Clips)
            {
                if (clip.GroupId != selectedGroupId) continue;
                if (clip.Name.IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) < 0)
                    continue;
                int[] keys = Hotkeys.KeysFor(clip);
                string shortcut = keys.Length == 0 ? "Añadir atajo" : Hotkeys.Describe(keys);
                if (unavailable.Contains(clip))
                    shortcut += " (ocupado)";
                var tile = new Tile(clip, shortcut, key => Play(clip, key), focus => Edit(clip, focus));
                tile.Tag = clip;
                tile.MouseWheel += ScrollWheel;
                tips.SetToolTip(tile, clip.Name + "  ·  Clic derecho para editar");
                grid.Controls.Add(tile);
                visible++;
            }
            var add = new Tile(null, null, key => Import(), null);
            add.MouseWheel += ScrollWheel;
            grid.Controls.Add(add);
            count.Text = visible.ToString();
            grid.ResumeLayout();
            LayoutGrid();
            if (selected != null)
            {
                var tile = grid.Controls.Cast<Control>().FirstOrDefault(item => item.Tag == selected);
                if (tile != null && tile.Bottom > viewport.Height) SetScroll(tile.Bottom - viewport.Height + 15);
            }
        }

        private void OpenGroup(string id)
        {
            CloseEditor();
            selectedGroupId = id;
            RefreshGroups();
            RefreshGrid(null);
        }

        private void LayoutGrid()
        {
            if (viewport.Width <= 0) return;
            grid.Width = Math.Max(148, viewport.ClientSize.Width - 14);
            grid.Height = Math.Max(viewport.Height, grid.Controls.Count * 206 + 32);
            grid.PerformLayout();
            int bottom = grid.Controls.Count == 0 ? 0 : grid.Controls.Cast<Control>().Max(item => item.Bottom + item.Margin.Bottom);
            grid.Height = Math.Max(viewport.ClientSize.Height, bottom + 24);
            scroll.Maximum = Math.Max(0, grid.Height - viewport.ClientSize.Height);
            scroll.Visible = scroll.Maximum > 0;
            SetScroll(scrollOffset);
        }

        private void SetScroll(int value)
        {
            scrollOffset = Math.Max(0, Math.Min(scroll.Maximum, value));
            grid.Top = -scrollOffset;
            scroll.Value = scrollOffset;
        }

        private void ScrollWheel(object sender, MouseEventArgs args)
        {
            if (scroll.Maximum == 0) return;
            SetScroll(scrollOffset - Math.Sign(args.Delta) * 112);
        }

        private void RefreshGroups()
        {
            groupsBar.SuspendLayout();
            foreach (Control control in groupsBar.Controls.Cast<Control>().ToArray()) control.Dispose();
            var home = AddButton("⌂  Mis carpetas", 0, 0, 154, () => OpenGroup(null));
            Controls.Remove(home);
            home.Margin = new Padding(3);
            groupsBar.Controls.Add(home);
            var current = Settings.Groups.FirstOrDefault(item => item.Id == selectedGroupId);
            if (current != null)
            {
                var location = new Label { Text = "›  " + current.Name, ForeColor = TextColor, AutoSize = false,
                    TextAlign = ContentAlignment.MiddleLeft, Width = 210, Height = 34, Margin = new Padding(4, 3, 3, 3) };
                groupsBar.Controls.Add(location);
            }
            var create = AddButton("＋ Carpeta", 0, 0, 112, () => EditGroup(null), true);
            Controls.Remove(create);
            create.Margin = new Padding(3);
            groupsBar.Controls.Add(create);
            var folder = AddButton("Importar carpeta", 0, 0, 150, ImportFolder);
            Controls.Remove(folder);
            folder.Margin = new Padding(3);
            groupsBar.Controls.Add(folder);
            var export = AddButton("Enviar a Stream Deck", 0, 0, 180, ExportDeckProfile);
            Controls.Remove(export);
            export.Margin = new Padding(3);
            groupsBar.Controls.Add(export);
            groupsBar.ResumeLayout();
        }

        private void ExportDeckProfile()
        {
            try
            {
                var devices = DeckProfileExporter.InstalledDevices();
                if (devices.Count == 0) throw new InvalidOperationException("Abre Stream Deck al menos una vez para detectar tu dispositivo.");
                DeckDevice selected = devices[0];
                if (devices.Count > 1)
                {
                    using (var dialog = new Form { Text = "Dispositivo Stream Deck", ClientSize = new Size(420, 125),
                        FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                        StartPosition = FormStartPosition.CenterParent, BackColor = Panel, ForeColor = TextColor, Font = Font })
                    {
                        var choice = new Choice { ForeColor = TextColor, Bounds = new Rectangle(20, 20, 380, 34) };
                        choice.Items.AddRange(devices.Cast<object>().ToArray());
                        choice.SelectedIndex = Math.Max(0, devices.FindIndex(item => item.Model == "GRETSCH"));
                        dialog.Controls.Add(choice);
                        var accept = new Pill { Text = "Continuar", BackColor = Accent, ForeColor = TextColor,
                            Bounds = new Rectangle(280, 70, 120, 34), DialogResult = DialogResult.OK };
                        dialog.Controls.Add(accept);
                        dialog.AcceptButton = accept;
                        if (dialog.ShowDialog(this) != DialogResult.OK) return;
                        selected = (DeckDevice)choice.SelectedItem;
                    }
                }
                using (var save = new SaveFileDialog { Filter = "Perfil de Stream Deck|*.streamDeckProfile",
                    FileName = "MadiSoundboard.streamDeckProfile" })
                {
                    if (save.ShowDialog(this) != DialogResult.OK) return;
                    DeckProfileExporter.Export(library, selectedGroupId, selected, save.FileName);
                    SetNotice("Perfil creado con sus carpetas y teclas. Ábrelo para importarlo en Stream Deck.");
                    try { System.Diagnostics.Process.Start(save.FileName); }
                    catch (Exception) { }
                }
            }
            catch (Exception error) { SetNotice("No se pudo crear el perfil: " + error.Message, true); }
        }

        private void EditGroup(SoundGroup group)
        {
            using (var dialog = new Form { Text = group == null ? "Nuevo grupo" : "Editar grupo", ClientSize = new Size(360, 185),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, BackColor = Panel, ForeColor = TextColor, Font = Font })
            {
                var name = new TextBox { Text = group == null ? "" : group.Name, MaxLength = 80 };
                dialog.Controls.Add(new Label { Text = "Nombre del grupo", ForeColor = Secondary, Bounds = new Rectangle(20, 15, 320, 24) });
                dialog.Controls.Add(new Field(name, 20, 42, 320));
                string iconPath = null;
                var icon = new Pill { Text = "Elegir icono", BackColor = Accent, ForeColor = TextColor, Bounds = new Rectangle(20, 91, 150, 34) };
                icon.Click += (sender, args) =>
                {
                    using (var picker = new OpenFileDialog { Filter = "Imagen|*.png;*.jpg;*.jpeg;*.bmp;*.gif" })
                        if (picker.ShowDialog(dialog) == DialogResult.OK) { iconPath = picker.FileName; icon.Text = "Icono elegido ✓"; }
                };
                dialog.Controls.Add(icon);
                var save = new Pill { Text = "Guardar", BackColor = Accent, ForeColor = TextColor, Bounds = new Rectangle(218, 136, 122, 34) };
                save.Click += (sender, args) =>
                {
                    try
                    {
                        if (name.Text.Trim().Length == 0) throw new InvalidDataException("Escribe un nombre para el grupo.");
                        if (group == null) group = library.CreateGroup(name.Text, selectedGroupId);
                        else { group.Name = name.Text.Trim(); library.Save(); }
                        if (iconPath != null) library.SetGroupIcon(group, Library.ImageBytes(iconPath));
                        selectedGroupId = group.ParentId;
                        dialog.DialogResult = DialogResult.OK;
                    }
                    catch (Exception error) { MessageBox.Show(dialog, error.Message, "Grupo", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                dialog.Controls.Add(save);
                dialog.AcceptButton = save;
                if (dialog.ShowDialog(this) == DialogResult.OK) { RefreshGroups(); RefreshGrid(null); }
            }
        }

        private void ImportFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Elige una carpeta de sonidos" })
                if (dialog.ShowDialog(this) == DialogResult.OK) ImportFiles(new[] { dialog.SelectedPath });
        }

        private sealed class Endpoint
        {
            public readonly string Id;
            public readonly string Name;
            public Endpoint(string id, string name) { Id = id; Name = name; }
            public bool IsCable { get { return Contains("VB-Audio Virtual Cable"); } }
            public bool IsVirtual { get { return Contains("VB-Audio") || Contains("Virtual") || Contains("Voicemod") || Contains("Dummy"); } }
            private bool Contains(string text) { return Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0; }
            public override string ToString() { return Name; }
        }

        private static string SelectedId(Choice combo)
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

        private static void Fill(Choice combo, List<Endpoint> endpoints, string desired, string fallback)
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
                    string captureId = DriverInstaller.FindEndpoint(enumerator, DataFlow.Capture);
                    if (captureId == null)
                        outputId = null;
                    else
                        inputLabel = inputs.First(item => item.Id == captureId).Name;
                    Fill(mic, inputs.Where(item => !item.IsCable).ToList(), SelectedId(mic) ?? Settings.Microphone, PhysicalDefault(enumerator, DataFlow.Capture, inputs));
                    Fill(headphones, outputs.Where(item => !item.IsCable).ToList(), SelectedId(headphones) ?? Settings.Headphones, PhysicalDefault(enumerator, DataFlow.Render, outputs));
                    UpdateRoute();
                    SetNotice(outputId == null
                        ? "Puedes escuchar los clips aquí. Para activar el micro virtual, ejecuta el instalador de Madi Soundboard."
                        : "Selecciona " + inputLabel + " como entrada en tu aplicación de voz.");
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
                candidate.SetNoiseGate(Settings.GateEnabled, Settings.GateThresholdDb);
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
                candidate.SetListening(listen.Checked);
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
            mixer.Visible = false;
            SetNotice(audio.HasVirtualMic ? inputLabel + " recibe tu voz y los sonidos." : "Los sonidos se reproducen en tus auriculares.");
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
            route.Text = !connected ? "Audio desconectado" : audio.HasVirtualMic ? "●   Micrófono virtual activo" : "Solo auriculares";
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

        [DataContract]
        private sealed class DeckSound
        {
            [DataMember] public string id;
            [DataMember] public string name;
            [DataMember] public string cover;
            [DataMember] public string groupId;
            [DataMember] public string font;
            [DataMember] public string position;
        }

        [DataContract]
        private sealed class DeckGroup
        {
            [DataMember] public string id;
            [DataMember] public string name;
            [DataMember] public string parentId;
        }

        [DataContract]
        private sealed class DeckCatalog
        {
            [DataMember] public DeckSound[] sounds;
            [DataMember] public DeckGroup[] groups;
            [DataMember] public string font;
            [DataMember] public string position;
        }

        private static string Json<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private string HandleDeckRequest(string request)
        {
            if (request == "list" || request == "catalog")
            {
                var sounds = Settings.Clips.Select(clip => new DeckSound {
                    id = clip.Id, name = clip.Name,
                    cover = clip.Cover == null ? null : Path.ChangeExtension(library.PathFor(clip), ".jpg"),
                    groupId = clip.GroupId,
                    font = clip.DeckFont ?? "Impact", position = clip.DeckPosition ?? "top"
                }).ToArray();
                if (request == "list") return Json(sounds);
                return Json(new DeckCatalog { sounds = sounds,
                    groups = Settings.Groups.Select(group => new DeckGroup { id = group.Id, name = group.Name, parentId = group.ParentId }).ToArray(),
                    font = Settings.DeckFont ?? "Impact", position = Settings.DeckPosition ?? "top" });
            }
            if (request == "stop")
            {
                StopSounds();
                deckHeld.Clear();
                return "ok";
            }
            string[] parts = request.Split('\t');
            if (parts.Length != 2) return "error";
            var item = Settings.Clips.Find(clip => clip.Id == parts[1]);
            if (item == null || audio == null) return "error";
            if (parts[0] == "down")
            {
                if (item.Mode == PlaybackMode.Hold) deckHeld.Add(item);
                Play(item, -1);
                return "ok";
            }
            if (parts[0] == "up")
            {
                if (deckHeld.Remove(item) && audio.Current(item) != null && audio.Current(item).HeldKey == -1) audio.Stop(item);
                return "ok";
            }
            return "error";
        }

        private void ReleaseDeckKeys()
        {
            if (audio != null)
                foreach (var clip in deckHeld)
                    if (audio.Current(clip) != null && audio.Current(clip).HeldKey == -1) audio.Stop(clip);
            deckHeld.Clear();
        }

        private async void Play(Clip clip, int key)
        {
            if (Visible) Edit(clip, false);
            if (audio == null)
            {
                mixer.Visible = true;
                SetNotice("Conecta el audio para reproducir sonidos.", true);
                return;
            }
            try
            {
                triggered.Add(clip);
                playbackTimer.Start();
                await audio.Play(library.PathFor(clip), clip, key);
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
                ImportFiles(dialog.FileNames);
            }
        }

        private void ImportFiles(string[] files)
        {
            if (files == null) return;
            search.Clear();
            Clip last = null;
            var errors = new List<string>();
            int imported = 0;
            foreach (string file in files)
            {
                try
                {
                    if (Directory.Exists(file))
                    {
                        var group = ImportDirectory(file, selectedGroupId, ref last, ref imported, errors);
                        selectedGroupId = group.Id;
                    }
                    else { last = library.Import(file, selectedGroupId); imported++; }
                }
                catch (Exception error)
                {
                    errors.Add(System.IO.Path.GetFileName(file) + " · " + error.Message);
                }
            }
            RefreshGroups();
            RefreshGrid(last);
            SetNotice(imported == 1 ? "1 sonido copiado a tu biblioteca." : imported + " sonidos copiados a tu biblioteca.");
            if (errors.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Archivos sin importar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private SoundGroup ImportDirectory(string folder, string parentId, ref Clip last, ref int imported, List<string> errors)
        {
            var group = library.CreateGroup(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)), parentId);
            string icon = new[] { "folder.jpg", "cover.jpg", "icon.png", "icon.jpg", "group.jpg" }
                .Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
            if (icon != null)
                try { library.SetGroupIcon(group, Library.ImageBytes(icon)); }
                catch (Exception error) { errors.Add(Path.GetFileName(icon) + " · " + error.Message); }
            foreach (string sound in Directory.EnumerateFiles(folder)
                .Where(path => new[] { ".wav", ".mp3" }.Contains(Path.GetExtension(path).ToLowerInvariant())))
            {
                try { last = library.Import(sound, group.Id); imported++; }
                catch (Exception error) { errors.Add(Path.GetFileName(sound) + " · " + error.Message); }
            }
            foreach (string child in Directory.EnumerateDirectories(folder))
                try { ImportDirectory(child, group.Id, ref last, ref imported, errors); }
                catch (Exception error) { errors.Add(Path.GetFileName(child) + " · " + error.Message); }
            return group;
        }

        private bool Register(Clip clip)
        {
            if (hotkeys == null || hotkeys.Registered.Any(other => Hotkeys.KeysFor(other).SequenceEqual(Hotkeys.KeysFor(clip))))
                return false;
            hotkeys.Registered.Add(clip);
            return true;
        }

        private void Unregister(Clip clip)
        {
            if (hotkeys != null) hotkeys.Registered.Remove(clip);
            heldChords.Remove(clip);
        }

        private void TriggerHotkey(Clip clip)
        {
            if (audio == null || !Enabled || Application.OpenForms.Count != 1 || (editor != null && editor.CapturingShortcut)) return;
            if (ContainsFocus)
            {
                Control focused = this;
                while (focused is ContainerControl && ((ContainerControl)focused).ActiveControl != null)
                    focused = ((ContainerControl)focused).ActiveControl;
                if (focused is TextBox || search.Focused || (editor != null && editor.HasTextFocus)) return;
            }
            heldChords[clip] = Hotkeys.KeysFor(clip);
            Play(clip, -2);
        }

        private bool ChordHeld(Clip clip)
        {
            int[] keys;
            return heldChords.TryGetValue(clip, out keys) && keys.All(key =>
                key == 0x5B ? (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0
                : (GetAsyncKeyState(key) & 0x8000) != 0);
        }

        private void UpdatePlayback()
        {
            triggered.RemoveWhere(clip =>
            {
                var current = audio == null ? null : audio.Current(clip);
                if (current == null) { heldChords.Remove(clip); return true; }
                if (current.HeldKey == 0 || current.HeldKey == -1 || (current.HeldKey == -2 ? ChordHeld(clip) : (GetAsyncKeyState(current.HeldKey) & 0x8000) != 0))
                    return false;
                audio.Stop(clip);
                heldChords.Remove(clip);
                return true;
            });
            foreach (Tile tile in grid.Controls.OfType<Tile>())
            {
                var item = tile.Tag as Clip;
                var current = item == null || audio == null ? null : audio.Current(item);
                tile.SetPlaying(current != null && !current.Paused);
            }
            if (editor != null)
            {
                var current = audio == null ? null : audio.Current(editor.Item);
                editor.ShowStatus(current == null ? "Editar sonido" : current.Paused ? "En pausa" : "●   Reproduciendo");
            }
            if (triggered.Count == 0) playbackTimer.Stop();
        }

        private void PositionEditor()
        {
            if (editor == null)
            {
                viewport.Width = ClientSize.Width - viewport.Left - 13;
                LayoutGrid();
                return;
            }
            editor.SetBounds(ClientSize.Width - 340, viewport.Top, 326, viewport.Height + 4);
            viewport.Width = editor.Left - viewport.Left - 8;
            LayoutGrid();
        }

        private void CloseEditor()
        {
            var previous = editor;
            editor = null;
            if (previous != null) previous.Dispose();
            PositionEditor();
        }

        private void Edit(Clip clip, bool focusShortcut)
        {
            if (editor == null || editor.Item != clip)
            {
                var previous = editor;
                var panel = new ClipEditor(clip, Settings.Groups) { Visible = false };
                panel.ShowStatus("Editar sonido");
                panel.Dismiss = CloseEditor;
                panel.Remove = () => Remove(clip);
                PlaybackMode previousMode = clip.Mode;
                panel.SaveOptions = () =>
                {
                    if (audio != null && previousMode != clip.Mode &&
                        (previousMode == PlaybackMode.Overlay || previousMode == PlaybackMode.Hold ||
                         previousMode == PlaybackMode.Pause || clip.Mode == PlaybackMode.Hold))
                        audio.Stop(clip);
                    previousMode = clip.Mode;
                    SaveSettings();
                };
                panel.Save = () =>
                {
                    bool rebuild = clip.Cover != panel.Cover || clip.Name != panel.ClipName || clip.GroupId != panel.GroupId ||
                        !Hotkeys.KeysFor(clip).SequenceEqual(panel.HotkeyKeys);
                    string error = SaveEdit(clip, panel);
                    if (error == null && rebuild) RefreshGrid(clip);
                    return error;
                };
                SuspendLayout();
                try
                {
                    editor = panel;
                    PositionEditor();
                    Controls.Add(panel);
                    panel.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
                    panel.Visible = true;
                    panel.BringToFront();
                    if (previous != null) previous.Dispose();
                }
                finally { ResumeLayout(true); }
            }
            if (focusShortcut) editor.FocusShortcut();
            UpdatePlayback();
        }

        private string SaveEdit(Clip clip, ClipEditor editor)
        {
            int[] key = Hotkeys.KeysFor(clip);
            uint legacyKey = clip.HotkeyKey, modifiers = clip.HotkeyModifiers;
            byte[] cover = clip.Cover;
            string name = clip.Name;
            string groupId = clip.GroupId;
            int volume = clip.Volume;
            string deckFont = clip.DeckFont, deckPosition = clip.DeckPosition;
            bool wasUnavailable = unavailable.Contains(clip);
            bool changesKey = !key.SequenceEqual(editor.HotkeyKeys) || wasUnavailable;
            if (changesKey)
            {
                Unregister(clip);
                clip.HotkeyKeys = editor.HotkeyKeys;
                clip.HotkeyKey = clip.HotkeyModifiers = 0;
            }
            try
            {
                if (changesKey && clip.HotkeyKeys.Length != 0 && !Register(clip))
                    throw new InvalidOperationException("Ese atajo ya está asignado a otro sonido o no está disponible.");
                clip.Cover = editor.Cover;
                clip.Name = editor.ClipName;
                clip.Volume = editor.Volume;
                clip.GroupId = editor.GroupId;
                clip.DeckFont = editor.DeckFont;
                clip.DeckPosition = editor.DeckPosition;
                library.SaveClip(clip, name, cover, groupId);
                unavailable.Remove(clip);
                return null;
            }
            catch (Exception error)
            {
                if (changesKey)
                {
                    Unregister(clip);
                    clip.HotkeyKeys = key;
                    clip.HotkeyKey = legacyKey;
                    clip.HotkeyModifiers = modifiers;
                    if (key.Length != 0 && !wasUnavailable && !Register(clip))
                        unavailable.Add(clip);
                }
                clip.Cover = cover;
                clip.Name = name;
                clip.GroupId = groupId;
                clip.Volume = volume;
                clip.DeckFont = deckFont;
                clip.DeckPosition = deckPosition;
                return error.Message;
            }
        }

        private void Remove(Clip clip)
        {
            if (clip == null || MessageBox.Show(this, "¿Eliminar «" + clip.Name + "» de la biblioteca?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                if (audio != null)
                    audio.Stop(clip);
                library.Remove(clip);
                SetNotice("Sonido eliminado.");
            }
            catch (Exception error)
            {
                SetNotice("No se pudo completar la eliminación: " + error.Message, true);
            }
            if (!Settings.Clips.Contains(clip))
            {
                CloseEditor();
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
