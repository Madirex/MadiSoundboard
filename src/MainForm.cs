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
        private const string DragFormat = "MadiSoundboard.Tile";
        private Control draggedTile;
        private int dragMarkIndex = -1;
        private readonly System.Windows.Forms.Panel viewport = new System.Windows.Forms.Panel();
        private readonly System.Windows.Forms.Panel sidePanel = new System.Windows.Forms.Panel();
        private readonly Label emptyEditor = new Label();
        private readonly DarkScrollBar scroll = new DarkScrollBar();
        private readonly FlowLayoutPanel groupsBar = new FlowLayoutPanel();
        private int scrollOffset;
        private string selectedGroupId;
        private readonly System.Windows.Forms.Panel mixer = new System.Windows.Forms.Panel();
        private readonly System.Windows.Forms.Panel toolbar = new System.Windows.Forms.Panel();
        private readonly TextBox search = new TextBox();
        private readonly ToolTip tips = new ToolTip();
        private readonly Label route = new Label();
        private readonly Label notice = new Label();
        private readonly Label count = new Label();
        private readonly LevelField voice;
        private readonly LevelField monitorSounds;
        private readonly LevelField broadcastSounds;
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
        private RecordPanel recorder;
        private LoadingOverlay loading;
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
            DoubleBuffered = true;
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
            route.SetBounds(485, 29, 360, 28);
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
            voice = AddVolume(375, Settings.VoiceVolume, "Volumen de voz", 250);
            AddLabel("Sonidos (yo) %", 484, 155, 125, 24, Secondary);
            monitorSounds = AddVolume(610, Settings.MonitorSoundsVolume, "Volumen de sonidos en mis auriculares", AudioMix.MaxSoundVolume);
            AddLabel("Sonidos (otros) %", 722, 155, 150, 24, Secondary);
            broadcastSounds = AddVolume(875, Settings.SoundsVolume, "Volumen de sonidos en el micrófono virtual", AudioMix.MaxSoundVolume);
            tips.SetToolTip(monitorSounds, "Solo cambia el volumen de los sonidos que escuchas tú.");
            tips.SetToolTip(broadcastSounds, "Solo cambia el volumen de los sonidos enviados a los demás por el micrófono virtual.");
            mute.SetBounds(678, 193, 265, 26);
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
            monitorSounds.ValueChanged += (sender, args) => UpdateLevels();
            broadcastSounds.ValueChanged += (sender, args) => UpdateLevels();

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
            var add = AddButton("+   Añadir sonido", 791, 13, 183, Import, true);
            var record = AddButton("●   Grabar", 665, 13, 116, RecordComputerAudio, true);
            toolbar.Controls.Add(add);
            toolbar.Controls.Add(record);
            record.Anchor = add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            groupsBar.SetBounds(23, 146, 964, 45);
            groupsBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            groupsBar.AutoScroll = false;
            groupsBar.WrapContents = false;
            Controls.Add(groupsBar);
            viewport.SetBounds(23, 195, 629, 429);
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
            sidePanel.SetBounds(660, viewport.Top, 326, viewport.Height + 4);
            sidePanel.BackColor = Color.FromArgb(26, 26, 39);
            emptyEditor.Text = "No hay ningún audio en edición";
            emptyEditor.ForeColor = Secondary;
            emptyEditor.TextAlign = ContentAlignment.MiddleCenter;
            emptyEditor.Dock = DockStyle.Fill;
            sidePanel.Controls.Add(emptyEditor);
            Controls.Add(sidePanel);
            MouseWheel += ScrollWheel;
            viewport.MouseWheel += ScrollWheel;
            grid.MouseWheel += ScrollWheel;
            grid.AllowDrop = true;
            grid.DragOver += GridDragOver;
            grid.DragLeave += (sender, args) => InvalidateDragMark();
            grid.DragDrop += GridDragDrop;
            grid.Paint += (sender, args) =>
            {
                if (draggedTile == null) return;
                if (dragMarkIndex >= 0 && dragMarkIndex < grid.Controls.Count)
                {
                    var control = grid.Controls[dragMarkIndex];
                    using (var pen = new Pen(Color.MediumAquamarine, 3)) args.Graphics.DrawLine(pen, control.Left - 5, control.Top + 8, control.Left - 5, control.Bottom - 8);
                }
            };
            viewport.Resize += (sender, args) => LayoutGrid();
            playbackTimer.Tick += (sender, args) => UpdatePlayback();
            mixer.VisibleChanged += (sender, args) => LayoutPanels();
            ClientSizeChanged += (sender, args) => LayoutPanels();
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
            loading = new LoadingOverlay();
            Controls.Add(loading);
            loading.BringToFront();
        }

        private void LayoutPanels()
        {
            // Windows can report an empty client area during minimized startup.
            if (WindowState == FormWindowState.Minimized || ClientSize.IsEmpty) return;

            toolbar.Top = mixer.Visible ? 290 : 78;
            groupsBar.Top = toolbar.Bottom + 3;
            int top = groupsBar.Bottom + 4;
            int height = Math.Max(0, ClientSize.Height - top - 54);
            int editorLeft = ClientSize.Width - 14 - sidePanel.Width;
            sidePanel.SetBounds(editorLeft, top, sidePanel.Width, height + 4);
            viewport.SetBounds(viewport.Left, top, Math.Max(0, editorLeft - 8 - viewport.Left), height);
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            LayoutPanels();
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
            var overlay = loading;
            loading = null;
            if (overlay != null && !overlay.IsDisposed)
                overlay.FadeOut(() => { if (!IsDisposed && !overlay.IsDisposed) { Controls.Remove(overlay); overlay.Dispose(); } });
            base.OnShown(args);
        }

        protected override void OnFormClosed(FormClosedEventArgs args)
        {
            CloseRecorder();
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

        private LevelField AddVolume(int x, int value, string name, int maximum)
        {
            var control = new LevelField
            {
                Maximum = maximum,
                Value = value,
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
                string parentId = parent == null ? null : parent.ParentId;
                var back = new FolderTile(null, true, () => OpenGroup(parentId), null);
                back.MouseWheel += ScrollWheel;
                BindFolderDrop(back, parentId);
                tips.SetToolTip(back, "Suelta un sonido aquí para moverlo a la carpeta anterior");
                grid.Controls.Add(back);
            }
            foreach (var group in Settings.Groups.Where(item => item.ParentId == selectedGroupId)
                .OrderBy(item => item.Position < 0 ? int.MaxValue : item.Position))
            {
                var folder = new FolderTile(group, false, () => OpenGroup(group.Id), point => ShowGroupMenu(group, point));
                folder.MouseWheel += ScrollWheel;
                folder.Tag = group;
                BindFolderDrop(folder, group.Id);
                grid.Controls.Add(folder);
            }
            foreach (var clip in Settings.Clips.OrderBy(item => item.Position < 0 ? int.MaxValue : item.Position))
            {
                if (clip.GroupId != selectedGroupId) continue;
                if (clip.Name.IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) < 0)
                    continue;
                int[] keys = Hotkeys.KeysFor(clip);
                string shortcut = keys.Length == 0 ? "Añadir atajo" : Hotkeys.Describe(keys);
                if (unavailable.Contains(clip))
                    shortcut += " (ocupado)";
                var tile = new Tile(clip, shortcut, key => Play(clip, key), point => ShowClipMenu(clip, point));
                tile.Tag = clip;
                tile.MouseWheel += ScrollWheel;
                BindTileDrag(tile);
                tips.SetToolTip(tile, clip.Name + "  ·  Clic derecho para editar / arrastra para mover");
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

        private void BindTileDrag(Control tile)
        {
            if (tile == null || tile.Tag == null) return;
            Point start = Point.Empty;
            tile.MouseDown += (sender, args) =>
            {
                if (args.Button == MouseButtons.Left) start = args.Location;
            };
            tile.MouseMove += (sender, args) =>
            {
                if (args.Button != MouseButtons.Left || start == Point.Empty) return;
                if (Math.Abs(args.X - start.X) + Math.Abs(args.Y - start.Y) < 8) return;
                start = Point.Empty;
                draggedTile = tile;
                tile.DoDragDrop(new DataObject(DragFormat, tile), DragDropEffects.Move);
                draggedTile = null;
                InvalidateDragMark();
            };
        }

        private void GridDragOver(object sender, DragEventArgs args)
        {
            if (draggedTile == null || !args.Data.GetDataPresent(DragFormat))
            {
                args.Effect = DragDropEffects.None;
                return;
            }
            args.Effect = DragDropEffects.Move;
            Point local = grid.PointToClient(new Point(args.X, args.Y));
            int index = grid.Controls.Count - 1;
            for (int i = 0; i < grid.Controls.Count; i++)
            {
                var control = grid.Controls[i];
                if (control == draggedTile || !(control.Tag is Clip)) continue;
                if (local.Y >= control.Top && local.Y <= control.Bottom && local.X < control.Left + control.Width / 2)
                {
                    index = i;
                    break;
                }
            }
            dragMarkIndex = index;
            grid.Invalidate();
        }

        private Clip GetDraggedClip(DragEventArgs args)
        {
            if (draggedTile == null || !args.Data.GetDataPresent(DragFormat) || args.Data.GetData(DragFormat) != draggedTile) return null;
            return draggedTile.Tag as Clip;
        }

        private void BindFolderDrop(FolderTile folder, string destinationId)
        {
            folder.AllowDrop = true;
            DragEventHandler dragOver = (sender, args) =>
            {
                var clip = GetDraggedClip(args);
                bool canMove = clip != null && clip.GroupId != destinationId;
                args.Effect = canMove ? DragDropEffects.Move : DragDropEffects.None;
                folder.SetDropTarget(canMove);
                InvalidateDragMark();
            };
            folder.DragEnter += dragOver;
            folder.DragOver += dragOver;
            folder.DragLeave += (sender, args) => folder.SetDropTarget(false);
            folder.DragDrop += (sender, args) =>
            {
                var clip = GetDraggedClip(args);
                folder.SetDropTarget(false);
                if (clip == null || clip.GroupId == destinationId) return;
                args.Effect = DragDropEffects.Move;
                // Refresh the grid once the drag has finished, so the active tile is not disposed during the drop.
                BeginInvoke((Action)(() => MoveClipToGroup(clip, destinationId)));
            };
        }

        private void MoveClipToGroup(Clip clip, string destinationId)
        {
            if (!Settings.Clips.Contains(clip) || clip.GroupId == destinationId) return;
            var destination = Settings.Groups.FirstOrDefault(item => item.Id == destinationId);
            if (destinationId != null && destination == null) return;
            if (editor != null && editor.Item == clip) CloseEditor();
            if (audio != null) audio.Stop(clip);
            string previousGroup = clip.GroupId;
            int previousPosition = clip.Position;
            try
            {
                clip.GroupId = destinationId;
                clip.Position = -1;
                library.SaveClip(clip, clip.Name, clip.Cover, previousGroup);
            }
            catch (Exception error)
            {
                clip.GroupId = previousGroup;
                clip.Position = previousPosition;
                SetNotice("No se pudo mover el sonido: " + error.Message, true);
                return;
            }
            RefreshGrid(null);
            SetNotice("«" + clip.Name + "» movido a " + (destination == null ? "la biblioteca principal" : destination.Name) + ".");
        }

        private void InvalidateDragMark()
        {
            if (dragMarkIndex < 0) return;
            dragMarkIndex = -1;
            grid.Invalidate();
        }

        private void GridDragDrop(object sender, DragEventArgs args)
        {
            var tile = args.Data.GetData(DragFormat) as Control;
            int target = dragMarkIndex;
            InvalidateDragMark();
            if (tile == null || draggedTile != tile || target < 0) return;
            if (!(tile.Tag is Clip)) return;
            int from = grid.Controls.IndexOf(tile);
            if (from < 0 || target >= grid.Controls.Count) return;
            if (target > from) target--;
            if (target == from) return;
            Point pointer = grid.PointToClient(new Point(args.X, args.Y));
            var targetTile = grid.Controls.Cast<Control>().FirstOrDefault(control => control != tile && control.Tag is Clip && control.Bounds.Contains(pointer));
            if (targetTile != null && targetTile.Tag is Clip)
            {
                var ordered = grid.Controls.Cast<Control>().Where(control => control.Tag is Clip).ToList();
                ordered.Remove(tile);
                int targetClip = ordered.IndexOf(targetTile);
                if (targetClip >= 0 && pointer.X > targetTile.Left + targetTile.Width / 2) targetClip++;
                ordered.Insert(Math.Max(0, Math.Min(targetClip, ordered.Count)), tile);
                int position = 0;
                foreach (Control control in ordered) ((Clip)control.Tag).Position = position++;
            }
            else
            {
                grid.Controls.SetChildIndex(tile, target);
                PersistTileOrder();
            }
            library.Save();
            RefreshGrid(null);
        }

        private void PersistTileOrder()
        {
            int position = 0;
            foreach (Control control in grid.Controls)
            {
                if (control.Tag is Clip) ((Clip)control.Tag).Position = position++;
                else if (control.Tag is SoundGroup) ((SoundGroup)control.Tag).Position = position++;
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
            grid.Height = Math.Max(viewport.ClientSize.Height, bottom + Math.Max(80, viewport.ClientSize.Height / 3));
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
            if (sidePanel.Visible && sidePanel.RectangleToScreen(sidePanel.ClientRectangle).Contains(Cursor.Position)) return;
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
            groupsBar.ResumeLayout();
        }

        private void EditGroup(SoundGroup group)
        {
            using (var dialog = new Form { Text = group == null ? "Nueva carpeta" : "Editar carpeta", ClientSize = new Size(360, 185),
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
                    using (var picker = new OpenFileDialog { Filter = Library.ImageFilter })
                        if (picker.ShowDialog(dialog) == DialogResult.OK) { iconPath = picker.FileName; icon.Text = "Icono elegido ✓"; }
                };
                dialog.Controls.Add(icon);
                if (group != null)
                {
                                        var remove = new Pill { Text = "Eliminar", BackColor = Color.FromArgb(65, 42, 51), ForeColor = Color.LightSalmon,
                        Bounds = new Rectangle(20, 136, 110, 34) };
                    remove.Click += (sender, args) =>
                    {
                        if (DeleteGroup(group, dialog)) dialog.DialogResult = DialogResult.OK;
                    };
                    dialog.Controls.Add(remove);
                }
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
                candidate.SetLevels(monitorSounds.Value, broadcastSounds.Value, voice.Value, mute.Checked);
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
            Settings.MonitorSoundsVolume = monitorSounds.Value;
            Settings.SoundsVolume = broadcastSounds.Value;
            Settings.VoiceVolume = (int)voice.Value;
            Settings.Muted = mute.Checked;
            if (audio != null)
                audio.SetLevels(Settings.MonitorSoundsVolume, Settings.SoundsVolume, Settings.VoiceVolume, Settings.Muted);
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
        }

        [DataContract]
        private sealed class DeckGroup
        {
            [DataMember] public string id;
            [DataMember] public string name;
            [DataMember] public string parentId;
            [DataMember] public string icon;
        }

        [DataContract]
        private sealed class DeckCatalog
        {
            [DataMember] public DeckSound[] sounds;
            [DataMember] public DeckGroup[] groups;
        }

        [DataContract]
        private sealed class DeckPlayback
        {
            [DataMember] public string id;
            [DataMember(EmitDefaultValue = false)] public string name;
            [DataMember] public int remainingMs;
            [DataMember] public int durationMs;
            [DataMember] public float peak;
            [DataMember] public bool paused;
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
            if (request.StartsWith("art-frame\t", StringComparison.Ordinal))
            {
                string[] fields = request.Split(new[] { '\t' }, 3);
                if (fields.Length != 3) return "";
                var clip = Settings.Clips.Find(candidate => candidate.Id == fields[1]);
                if (clip == null) return "";
                try
                {
                    var frame = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<DeckFrame>(fields[2]);
                    byte[] cover = clip.Cover;
                    if (cover == null && !string.IsNullOrEmpty(frame.fallback)) cover = Convert.FromBase64String(frame.fallback);
                    return DeckArtwork.Render(cover, frame);
                }
                catch (Exception) { return ""; }
            }
            if (request.StartsWith("art\t", StringComparison.Ordinal) || request.StartsWith("art-fit\t", StringComparison.Ordinal))
            {
                var clip = Settings.Clips.Find(candidate => candidate.Id == request.Substring(request.IndexOf('\t') + 1));
                return clip == null ? "" : DeckArtwork.Render(clip.Cover, null);
            }
            if (request == "track" || request.StartsWith("seek\t", StringComparison.Ordinal))
            {
                int delta = 0;
                if (request != "track" && (!int.TryParse(request.Substring(5), out delta) || delta == 0))
                    return "error";
                var track = audio == null ? null : audio.Track(delta);
                if (track == null) return "null";
                return Json(new DeckPlayback { id = track.Clip.Id, name = track.Clip.Name, durationMs = track.DurationMs,
                    remainingMs = track.RemainingMs, paused = track.Paused });
            }
            if (request == "status")
            {
                if (audio == null) return Json(new DeckPlayback[0]);
                return Json(Settings.Clips.Select(clip => new { clip, state = audio.Current(clip) })
                    .Where(entry => entry.state != null && entry.state.DurationMs > 0)
                    .Select(entry => new DeckPlayback { id = entry.clip.Id, remainingMs = entry.state.RemainingMs,
                        durationMs = entry.state.DurationMs, peak = entry.state.Peak, paused = entry.state.Paused }).ToArray());
            }
            if (request == "list" || request == "catalog")
            {
                var sounds = Settings.Clips.Select(clip => new DeckSound {
                    id = clip.Id, name = clip.Name,
                    cover = clip.Cover == null ? null : library.CoverPathFor(clip),
                    groupId = clip.GroupId
                }).ToArray();
                if (request == "list") return Json(sounds);
                return Json(new DeckCatalog { sounds = sounds,
                    groups = Settings.Groups.Select(group => new DeckGroup { id = group.Id, name = group.Name, parentId = group.ParentId,
                        icon = group.Icon == null ? null : Convert.ToBase64String(group.Icon) }).ToArray() });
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
                dialog.Title = "Añadir sonidos";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                ImportFiles(dialog.FileNames);
            }
        }

        private string RecordingFolder()
        {
            string path = Path.Combine(Path.GetTempPath(), "MadiSoundboard", "Recordings");
            Directory.CreateDirectory(path);
            return path;
        }

        private static string NewRecordingPath(string folder, string prefix)
        {
            return Path.Combine(folder, prefix + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".wav");
        }

        private void RecordComputerAudio()
        {
            if (recorder != null) { CloseRecorder(); return; }
            CloseEditor();
            try
            {
                var panel = new RecordPanel(NewRecordingPath(RecordingFolder(), "Recording")) { Visible = false };
                panel.Dismiss = CloseRecorder;
                panel.Save = (source, name, cover) =>
                {
                    Clip clip = library.Import(source, selectedGroupId, name, cover);
                    CloseRecorder();
                    search.Clear();
                    RefreshGrid(clip);
                    Edit(clip, false);
                    SetNotice("Grabación guardada.");
                };
                sidePanel.SuspendLayout();
                try
                {
                    recorder = panel;
                    panel.Dock = DockStyle.Fill;
                    sidePanel.Controls.Add(panel);
                    emptyEditor.Visible = false;
                    panel.Visible = true;
                    panel.BringToFront();
                }
                finally { sidePanel.ResumeLayout(true); }
            }
            catch (Exception error) { SetNotice("No se pudo abrir la grabadora: " + error.Message, true); }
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
            string icon = new[] { "folder.png", "cover.png", "icon.png", "group.png", "folder.jpg", "cover.jpg", "icon.jpg", "group.jpg",
                "folder.webp", "cover.webp", "icon.webp", "group.webp" }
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

        private void CloseEditor()
        {
            StopPreview();
            var previous = editor;
            editor = null;
            if (previous != null) previous.Dispose();
            emptyEditor.Visible = recorder == null;
        }

        private void CloseRecorder()
        {
            var previous = recorder;
            recorder = null;
            if (previous != null) previous.Dispose();
            emptyEditor.Visible = editor == null;
        }

        private void Edit(Clip clip, bool focusShortcut)
        {
            if (recorder != null) CloseRecorder();
            if (editor == null || editor.Item != clip)
            {
                var previous = editor;
                var panel = new ClipEditor(clip, Settings.Groups, library.PathFor(clip)) { Visible = false };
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
                panel.Preview = () => PreviewClip(clip, panel, previewSeekMs);
                panel.PreviewFromStart = () => { previewSeekMs = panel.TrimStartMs; PreviewClip(clip, panel, previewSeekMs); };
                panel.StopPreview = StopPreview;
                panel.SaveCopy = () => SaveCopyEdit(clip, panel);
                panel.SeekPreview = ms =>
                {
                    previewSeekMs = ms;
                    if (previewOut != null && previewOut.PlaybackState == NAudio.Wave.PlaybackState.Playing)
                        PreviewClip(clip, panel, ms);
                };
                sidePanel.SuspendLayout();
                try
                {
                    editor = panel;
                    panel.Dock = DockStyle.Fill;
                    sidePanel.Controls.Add(panel);
                    emptyEditor.Visible = false;
                    panel.Visible = true;
                    panel.BringToFront();
                    if (previous != null) previous.Dispose();
                }
                finally { sidePanel.ResumeLayout(true); }
            }
            if (focusShortcut) editor.FocusShortcut();
            UpdatePlayback();
        }

        private NAudio.Wave.WaveOutEvent previewOut;
        private NAudio.Wave.AudioFileReader previewReader;
        private System.Windows.Forms.Timer previewTimer;
        private int previewSeekMs;
        private DateTime previewStartedAt;
        private int previewStartMs;

        private void StopPreview()
        {
            var timer = previewTimer; previewTimer = null;
            if (timer != null) { try { timer.Stop(); } catch { } try { timer.Dispose(); } catch { } }
            var o = previewOut; previewOut = null;
            var r = previewReader; previewReader = null;
            if (o != null) { try { o.Stop(); } catch { } try { o.Dispose(); } catch { } }
            if (r != null) { try { r.Dispose(); } catch { } }
            if (editor != null) editor.SetPlayhead(-1);
        }

        private static float[] RenderEdited(Clip temp, string sourcePath)
        {
            using (var reader = new NAudio.Wave.AudioFileReader(sourcePath))
            {
                NAudio.Wave.ISampleProvider source = PlayingClip.BuildSource(reader, temp);
                var vol = new NAudio.Wave.SampleProviders.VolumeSampleProvider(source);
                vol.Volume = AudioMix.SoundGain(temp.Volume);
                var list = new System.Collections.Generic.List<float>(65536);
                var buf = new float[8192];
                int read;
                while ((read = vol.Read(buf, 0, buf.Length)) > 0)
                    for (int i = 0; i < read; i++) list.Add(buf[i]);
                var arr = list.ToArray();
                int speed = temp.Speed <= 0 ? 100 : temp.Speed;
                if (speed != 100)
                {
                    double factor = speed / 100.0;
                    int frames = arr.Length / 2;
                    int outFrames = Math.Max(1, (int)(frames / factor));
                    var outArr = new float[outFrames * 2];
                    for (int i = 0; i < outFrames; i++)
                    {
                        double src = i * factor;
                        int i0 = (int)src;
                        int i1 = Math.Min(frames - 1, i0 + 1);
                        float t = (float)(src - i0);
                        for (int ch = 0; ch < 2; ch++)
                        {
                            float a = arr[Math.Min(frames - 1, i0) * 2 + ch];
                            float b = arr[i1 * 2 + ch];
                            outArr[i * 2 + ch] = a + (b - a) * t;
                        }
                    }
                    arr = outArr;
                }
                if (temp.Volume > 100)
                    for (int i = 0; i < arr.Length; i++) arr[i] = AudioMix.LimitSample(arr[i]);
                return arr;
            }
        }

        private void PreviewClip(Clip clip, ClipEditor ed, int startMs = -1)
        {
            StopPreview();
            try
            {
                string path = library.PathFor(clip);
                var temp = new Clip
                {
                    Name = clip.Name,
                    FileName = clip.FileName,
                    GroupId = clip.GroupId,
                    Volume = ed.Volume,
                    TrimStartMs = ed.TrimStartMs,
                    TrimEndMs = ed.TrimEndMs,
                    Pitch = ed.Pitch,
                    Speed = ed.Speed == 0 ? 100 : ed.Speed
                };
                var samples = RenderEdited(temp, path);
                int skipSamples = 0;
                int totalMs = (int)(samples.Length / 2.0 / 48000.0 * 1000.0);
                int from = startMs >= 0 ? startMs : 0;
                // startMs is relative to original timeline; convert to edited timeline
                int editedStart = from - ed.TrimStartMs;
                if (editedStart < 0) editedStart = 0;
                skipSamples = (int)((long)editedStart * 48000 / 1000) * 2;
                if (skipSamples < 0) skipSamples = 0;
                if (skipSamples > samples.Length) skipSamples = samples.Length;
                if (skipSamples > 0)
                {
                    var trimmed = new float[samples.Length - skipSamples];
                    Array.Copy(samples, skipSamples, trimmed, 0, trimmed.Length);
                    samples = trimmed;
                }
                var provider = new BufferSampleProvider(samples, 48000);
                previewOut = new NAudio.Wave.WaveOutEvent();
                previewOut.Init(new NAudio.Wave.SampleProviders.SampleToWaveProvider16(provider));
                previewOut.Play();
                previewStartMs = ed.TrimStartMs + editedStart;
                previewStartedAt = DateTime.UtcNow;
                var timer = new System.Windows.Forms.Timer();
                timer.Interval = 60;
                timer.Tick += (s, a) =>
                {
                    if (previewOut == null) { timer.Stop(); return; }
                    int elapsed = (int)(DateTime.UtcNow - previewStartedAt).TotalMilliseconds;
                    int pos = previewStartMs + elapsed;
                    if (editor != null) editor.SetPlayhead(pos);
                    if (previewOut.PlaybackState != NAudio.Wave.PlaybackState.Playing)
                    {
                        timer.Stop();
                        if (editor != null) editor.SetPlayhead(-1);
                    }
                };
                previewTimer = timer;
                timer.Start();
            }
            catch (Exception ex)
            {
                StopPreview();
                SetNotice("No se pudo previsualizar: " + ex.Message, true);
            }
        }

        private string SaveCopyEdit(Clip clip, ClipEditor ed)
        {
            try
            {
                string sourcePath = library.PathFor(clip);
                var temp = new Clip
                {
                    Name = clip.Name,
                    FileName = clip.FileName,
                    GroupId = clip.GroupId,
                    Volume = ed.Volume,
                    TrimStartMs = ed.TrimStartMs,
                    TrimEndMs = ed.TrimEndMs,
                    Pitch = ed.Pitch,
                    Speed = ed.Speed == 0 ? 100 : ed.Speed
                };
                string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MadiSoundboard");
                System.IO.Directory.CreateDirectory(tempDir);
                string safeName = (ed.ClipName.Length == 0 ? clip.Name : ed.ClipName) + " (editado)";
                foreach (char ch in System.IO.Path.GetInvalidFileNameChars()) safeName = safeName.Replace(ch, '_');
                string tempFile = System.IO.Path.Combine(tempDir, safeName + ".wav");
                var samples = RenderEdited(temp, sourcePath);
                NAudio.Wave.WaveFileWriter.CreateWaveFile16(tempFile, new BufferSampleProvider(samples, 48000));
                var newClip = library.Import(tempFile, ed.GroupId);
                newClip.Cover = ed.Cover ?? clip.Cover;
                newClip.Volume = 100;
                newClip.TrimStartMs = 0; newClip.TrimEndMs = 0; newClip.Pitch = 0; newClip.Speed = 100;
                newClip.Name = safeName;
                library.SaveClip(newClip, System.IO.Path.GetFileNameWithoutExtension(newClip.FileName), null, newClip.GroupId);
                try { System.IO.File.Delete(tempFile); } catch { }
                RefreshGrid(newClip);
                SetNotice("Copia guardada: " + newClip.Name);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private string SaveEdit(Clip clip, ClipEditor editor)
        {
            int[] key = Hotkeys.KeysFor(clip);
            uint legacyKey = clip.HotkeyKey, modifiers = clip.HotkeyModifiers;
            byte[] cover = clip.Cover;
            string name = clip.Name;
            string groupId = clip.GroupId;
            int volume = clip.Volume;
            int trimStart = clip.TrimStartMs;
            int trimEnd = clip.TrimEndMs;
            int pitch = clip.Pitch;
            int speed = clip.Speed;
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
                clip.TrimStartMs = editor.TrimStartMs;
                clip.TrimEndMs = editor.TrimEndMs;
                clip.Pitch = editor.Pitch;
                clip.Speed = editor.Speed;
                bool audioChanged = trimStart != editor.TrimStartMs || trimEnd != editor.TrimEndMs || pitch != editor.Pitch || speed != editor.Speed || volume != editor.Volume;
                if (audioChanged && audio != null) audio.Stop(clip);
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
                clip.TrimStartMs = trimStart;
                clip.TrimEndMs = trimEnd;
                clip.Pitch = pitch;
                clip.Speed = speed;
                return error.Message;
            }
        }

        private void ShowClipMenu(Clip clip, Point screen)
        {
            DarkMenu.Show(screen,
                new DarkMenuItem("Editar sonido", "✎", () => Edit(clip, false)),
                new DarkMenuItem("Eliminar", "✕", () => Remove(clip), true));
        }

        private void ShowGroupMenu(SoundGroup group, Point screen)
        {
            DarkMenu.Show(screen,
                new DarkMenuItem("Editar carpeta", "✎", () => EditGroup(group)),
                new DarkMenuItem("Eliminar", "✕", () => DeleteGroup(group, this), true));
        }

        private bool DeleteGroup(SoundGroup group, IWin32Window owner)
        {
            if (group == null) return false;
            if (MessageBox.Show(owner, "¿Eliminar esta carpeta y sus subcarpetas? Sus sonidos se guardarán en una copia de seguridad.",
                "Eliminar carpeta", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;            try
            {
                var ids = new HashSet<string> { group.Id };
                bool added;
                do
                {
                    added = false;
                    foreach (var child in Settings.Groups.Where(item => item.ParentId != null && ids.Contains(item.ParentId)))
                        added |= ids.Add(child.Id);
                } while (added);
                var removedClips = Settings.Clips.Where(item => ids.Contains(item.GroupId)).ToArray();
                foreach (var clip in removedClips)
                    if (audio != null) audio.Stop(clip);
                string archive = library.ArchiveGroup(group);
                if (editor != null && removedClips.Contains(editor.Item)) CloseEditor();
                foreach (var clip in removedClips) Unregister(clip);
                selectedGroupId = group.ParentId;
                RefreshGroups();
                RefreshGrid(null);
                SetNotice("Carpeta eliminada. Copia de seguridad: " + archive);
                return true;
            }
            catch (Exception error)
            {
                MessageBox.Show(owner, error.Message, "Carpeta", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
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






















