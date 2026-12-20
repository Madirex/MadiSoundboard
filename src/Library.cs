using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace MadiSoundboard
{
    internal enum PlaybackMode { Stop, Overlay, Pause, Restart, Hold }

    [DataContract]
    internal sealed class Clip
    {
        [DataMember(EmitDefaultValue = false)] public string GroupId;
        [DataMember] public string FileName;
        [DataMember] public string Name;
        [DataMember(Name = "Cover", EmitDefaultValue = false)] internal byte[] LegacyCover;
        public byte[] Cover;
        [DataMember] public int Volume;
        [DataMember(EmitDefaultValue = false)] public int[] HotkeyKeys;
        [DataMember(EmitDefaultValue = false)] public string Id;
        [DataMember(EmitDefaultValue = false)] public int Position = -1;
        [DataMember(EmitDefaultValue = false)] public int TrimStartMs;
        [DataMember(EmitDefaultValue = false)] public int TrimEndMs;
        [DataMember(EmitDefaultValue = false)] public int Pitch;
        [DataMember(EmitDefaultValue = false)] public int Speed = 100;
        [DataMember] public uint HotkeyModifiers;
        [DataMember] public uint HotkeyKey;
        [DataMember] public PlaybackMode Mode;
        [DataMember] public bool StopOthers = true;
        [DataMember] public bool MuteOthers;
        [DataMember] public bool MuteVoice;
        [DataMember] public bool Loop;

        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            StopOthers = true;
            Speed = 100;
            Position = -1;
        }
    }

    [DataContract]
    internal sealed class SoundGroup
    {
        [DataMember] public string Id;
        [DataMember] public string Name;
        [DataMember] public string FolderName;
        [DataMember(EmitDefaultValue = false)] public string ParentId;
        [DataMember(EmitDefaultValue = false)] public int Position = -1;
        public byte[] Icon;
        public override string ToString() { return Name; }

        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            Position = -1;
        }
    }

    [DataContract]
    internal sealed class Settings
    {
        [DataMember] public List<Clip> Clips = new List<Clip>();
        [DataMember] public List<SoundGroup> Groups = new List<SoundGroup>();
        [DataMember] public string Headphones;
        [DataMember] public string VirtualOutput;
        [DataMember] public string Microphone;
        [DataMember] public int VoiceVolume = 100;
        [DataMember] public int SoundsVolume = 75;
        [DataMember] public int MonitorSoundsVolume = 75;
        [DataMember] public bool Muted;
        [DataMember] public bool ListenToMic;
        [DataMember] public int NoiseStrength = 2;
        [DataMember] public bool GateEnabled;
        [DataMember] public int GateThresholdDb = -57;

        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            VoiceVolume = 100;
            SoundsVolume = 75;
            MonitorSoundsVolume = -1; // Older profiles used the same sound volume for both outputs.
            NoiseStrength = 2;
            GateThresholdDb = -57;
            Groups = new List<SoundGroup>();
        }

        [OnDeserialized]
        private void MigrateSoundVolume(StreamingContext context)
        {
            if (MonitorSoundsVolume == -1) MonitorSoundsVolume = SoundsVolume;
        }
    }

    internal sealed class Library
    {
        public const string ImageFilter = "Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp";
        private readonly string settingsFile;
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(Settings));
        public readonly string ProfileFolder;
        public readonly Settings Settings;

        public Library(string folder)
        {
            ProfileFolder = Path.Combine(folder, "Profiles", "Default");
            settingsFile = Path.Combine(ProfileFolder, "profile.json");
            string legacy = Path.Combine(folder, "biblioteca.json");
            if (!File.Exists(settingsFile) && File.Exists(legacy))
                Migrate(folder, legacy);

            Directory.CreateDirectory(ProfileFolder);
            Settings = File.Exists(settingsFile) ? Load(settingsFile) : new Settings();
            if (Settings.Groups == null) Settings.Groups = new List<SoundGroup>();
            bool changed = false;
            foreach (var group in Settings.Groups)
            {
                string icon = GroupIconPath(group);
                if (File.Exists(icon)) group.Icon = File.ReadAllBytes(icon);
            }
            foreach (var clip in Settings.Clips)
            {
                if (string.IsNullOrEmpty(clip.Id)) { clip.Id = Guid.NewGuid().ToString("N"); changed = true; }
                if (clip.HotkeyKeys == null) { clip.HotkeyKeys = Hotkeys.KeysFor(clip); changed = true; }
                string cover = CoverPathFor(clip);
                if (File.Exists(cover))
                    clip.Cover = File.ReadAllBytes(cover);
            }
            if (changed || !File.Exists(settingsFile)) Save();
        }

        private Settings Load(string file)
        {
            Settings data;
            using (var stream = File.OpenRead(file))
                data = (Settings)serializer.ReadObject(stream);
            if (data == null || data.Clips == null)
                throw new InvalidDataException("La biblioteca local no se ha podido leer.");
            return data;
        }

        private void Migrate(string root, string legacy)
        {
            var data = Load(legacy);
            string oldFolder = Path.Combine(root, "Sonidos");
            string stage = ProfileFolder + ".import-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(stage);
            try
            {
                foreach (var clip in data.Clips)
                {
                    string source = AudioPath(oldFolder, clip.FileName);
                    clip.FileName = AvailableName(stage, clip.Name, Path.GetExtension(source), null);
                    string target = AudioPath(stage, clip.FileName);
                    File.Copy(source, target);
                    if (clip.LegacyCover != null)
                    {
                        File.WriteAllBytes(Path.ChangeExtension(target, ".png"), PngBytes(clip.LegacyCover));
                        clip.LegacyCover = null;
                    }
                }
                string manifest = Path.Combine(stage, "profile.json");
                using (var stream = File.Create(manifest))
                {
                    serializer.WriteObject(stream, data);
                    stream.Flush(true);
                }
                Load(manifest);
                if (Directory.Exists(ProfileFolder) && !Directory.EnumerateFileSystemEntries(ProfileFolder).Any())
                    Directory.Delete(ProfileFolder);
                Directory.Move(stage, ProfileFolder);
            }
            catch
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
                throw;
            }

            // Archive only after the complete profile is in place.
            string backup = Path.Combine(root, "Backups", "Legacy");
            if (Directory.Exists(backup)) return;
            Directory.CreateDirectory(backup);
            File.Move(legacy, Path.Combine(backup, "biblioteca.json"));
            if (Directory.Exists(oldFolder))
                Directory.Move(oldFolder, Path.Combine(backup, "Sonidos"));
        }

        private static string AudioPath(string folder, string file)
        {
            if (string.IsNullOrEmpty(file) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !IsAudio(Path.GetExtension(file)))
                throw new InvalidDataException("La ruta del sonido no es válida.");
            return Path.Combine(folder, file);
        }

        private static bool IsAudio(string extension)
        {
            return string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase);
        }

        public string PathFor(Clip clip)
        {
            return AudioPath(FolderFor(clip.GroupId), clip.FileName);
        }

        public string CoverPathFor(Clip clip)
        {
            return ExistingImagePath(PathFor(clip));
        }

        private static string ExistingImagePath(string audioPath)
        {
            string png = Path.ChangeExtension(audioPath, ".png");
            return File.Exists(png) ? png : Path.ChangeExtension(audioPath, ".jpg");
        }

        private string GroupIconPath(SoundGroup group)
        {
            string png = Path.Combine(GroupFolder(group), "__group_icon.png");
            return File.Exists(png) ? png : Path.Combine(GroupFolder(group), "__group_icon.jpg");
        }

        public string FolderFor(string groupId)
        {
            var group = Settings.Groups.FirstOrDefault(item => item.Id == groupId);
            return group == null ? ProfileFolder : GroupFolder(group);
        }

        private string GroupFolder(SoundGroup group)
        {
            string path = ProfileFolder;
            var visited = new HashSet<string>();
            var parts = new Stack<string>();
            while (group != null)
            {
                if (string.IsNullOrEmpty(group.FolderName) || group.FolderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || group.FolderName == "." || group.FolderName == "..")
                    throw new InvalidDataException("La carpeta del grupo no es válida.");
                if (!visited.Add(group.Id)) throw new InvalidDataException("Los grupos forman un ciclo.");
                parts.Push(group.FolderName);
                if (string.IsNullOrEmpty(group.ParentId)) group = null;
                else
                {
                    group = Settings.Groups.FirstOrDefault(item => item.Id == group.ParentId);
                    if (group == null) throw new InvalidDataException("Falta una carpeta principal.");
                }
            }
            while (parts.Count > 0) path = Path.Combine(path, parts.Pop());
            return path;
        }

        public SoundGroup CreateGroup(string name, string parentId = null)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new InvalidDataException("Escribe un nombre para el grupo.");
            if (parentId != null && !Settings.Groups.Any(item => item.Id == parentId))
                throw new InvalidDataException("La carpeta principal no existe.");
            string folder = AvailableFolderName(name, parentId);
            var group = new SoundGroup { Id = Guid.NewGuid().ToString("N"), Name = name, FolderName = folder, ParentId = parentId };
            Directory.CreateDirectory(GroupFolder(group));
            Settings.Groups.Add(group);
            try { Save(); }
            catch { Settings.Groups.Remove(group); Directory.Delete(GroupFolder(group)); throw; }
            return group;
        }

        private string AvailableFolderName(string name, string parentId)
        {
            string stem = new string(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.', ' ');
            if (stem.Length == 0) stem = "Group";
            if (System.Text.RegularExpressions.Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)) stem = "_" + stem;
            if (stem.Length > 70) stem = stem.Substring(0, 70).TrimEnd('.', ' ');
            for (int i = 1; ; i++)
            {
                string candidate = i == 1 ? stem : stem + " (" + i + ")";
                if (!Directory.Exists(Path.Combine(FolderFor(parentId), candidate)) && !File.Exists(Path.Combine(FolderFor(parentId), candidate)))
                    return candidate;
            }
        }

        public void SetGroupIcon(SoundGroup group, byte[] icon)
        {
            string png = Path.Combine(GroupFolder(group), "__group_icon.png");
            string jpg = Path.Combine(GroupFolder(group), "__group_icon.jpg");
            byte[] normalized = icon == null ? null : PngBytes(icon);
            if (normalized == null) File.Delete(png);
            else WriteImage(png, normalized);
            File.Delete(jpg);
            group.Icon = normalized;
        }

        public static byte[] ImageBytes(string path)
        {
            return PngBytes(File.ReadAllBytes(path));
        }

        private static byte[] PngBytes(byte[] source)
        {
            if (WebPImage.IsWebP(source))
            {
                using (var original = WebPImage.Decode(source))
                    return PngBytes(original);
            }
            using (var stream = new MemoryStream(source))
            using (var original = Image.FromStream(stream))
                return original.RawFormat.Guid == ImageFormat.Png.Guid ? source : PngBytes(original);
        }

        private static byte[] PngBytes(Image original)
        {
            using (var square = new Bitmap(300, 300, PixelFormat.Format32bppArgb))
            using (var graphics = Graphics.FromImage(square))
            using (var stream = new MemoryStream())
            {
                int side = Math.Min(original.Width, original.Height);
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.Clear(Color.Transparent);
                graphics.DrawImage(original, new Rectangle(0, 0, 300, 300),
                    (original.Width - side) / 2, (original.Height - side) / 2, side, side, GraphicsUnit.Pixel);
                square.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        private static string AvailableName(string folder, string name, string extension, string current)
        {
            string stem = name ?? "";
            foreach (char invalid in Path.GetInvalidFileNameChars())
                stem = stem.Replace(invalid, '_');
            stem = stem.Trim().TrimEnd('.', ' ');
            if (stem.Length == 0) stem = "Sound";
            if (System.Text.RegularExpressions.Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                stem = "_" + stem;
            if (stem.Length > 96)
                stem = stem.Substring(0, char.IsHighSurrogate(stem[95]) ? 95 : 96).TrimEnd('.', ' ');

            for (int i = 1; ; i++)
            {
                string candidate = i == 1 ? stem : stem + " (" + i + ")";
                if (string.Equals(candidate + extension, current, StringComparison.OrdinalIgnoreCase))
                    return current;
                string path = Path.Combine(folder, candidate);
                if (!File.Exists(path + ".wav") && !File.Exists(path + ".mp3") && !File.Exists(path + ".jpg") && !File.Exists(path + ".png"))
                    return candidate + extension;
            }
        }

        public void SaveClip(Clip clip, string previousName, byte[] previousCover, string previousGroupId = null)
        {
            string original = clip.FileName;
            string source = AudioPath(FolderFor(previousGroupId), original);
            string folder = FolderFor(clip.GroupId);
            string current = string.Equals(FolderFor(previousGroupId), folder, StringComparison.OrdinalIgnoreCase) ? original : null;
            string targetName = clip.Name == previousName && current != null ? original :
                AvailableName(folder, clip.Name, Path.GetExtension(original), current);
            string target = AudioPath(FolderFor(clip.GroupId), targetName);
            string oldImage = ExistingImagePath(source);
            string image = Path.ChangeExtension(target, ".png");
            bool renamed = !string.Equals(source, target, StringComparison.OrdinalIgnoreCase);
            bool writeCover = clip.Cover != null && (renamed || previousCover != clip.Cover);
            bool copied = false;
            bool written = false;
            byte[] previousImage = writeCover && File.Exists(image) ? File.ReadAllBytes(image) : null;
            try
            {
                if (renamed)
                {
                    File.Copy(source, target);
                    copied = true;
                }
                if (writeCover)
                {
                    WriteImage(image, PngBytes(clip.Cover));
                    written = true;
                }
                clip.FileName = targetName;
                Save();
            }
            catch
            {
                clip.FileName = original;
                if (copied) File.Delete(target);
                if (written)
                {
                    if (previousImage != null) WriteImage(image, previousImage);
                    else File.Delete(image);
                }
                throw;
            }

            if (renamed) DeleteUnused(source);
            if (renamed || (previousCover != null && clip.Cover == null) || (writeCover && oldImage != image)) DeleteUnused(oldImage);
        }

        private static void DeleteUnused(string path)
        {
            // A streaming reader may still hold the previous file after a rename.
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void WriteImage(string path, byte[] bytes)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }

        public Clip Import(string source, string groupId = null, string name = null, byte[] cover = null)
        {
            var extension = Path.GetExtension(source).ToLowerInvariant();
            if (!IsAudio(extension))
                throw new InvalidDataException("Elige un archivo WAV o MP3.");

            var clip = new Clip
            {
                GroupId = groupId,
                FileName = AvailableName(FolderFor(groupId), name ?? Path.GetFileNameWithoutExtension(source), extension, null),
                Name = name ?? Path.GetFileNameWithoutExtension(source),
                Id = Guid.NewGuid().ToString("N"),
                HotkeyKeys = new int[0],
                Volume = 100
            };
            string destination = PathFor(clip);
            bool created = false;
            try
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                {
                    created = true;
                    input.CopyTo(output);
                }
                AudioEngine.ValidateClip(destination);
                if (cover != null)
                {
                    clip.Cover = PngBytes(cover);
                    WriteImage(Path.ChangeExtension(destination, ".png"), clip.Cover);
                }
                string coverSource = new[] { ".png", ".jpg", ".jpeg", ".webp" }
                    .Select(ext => Path.ChangeExtension(source, ext)).FirstOrDefault(File.Exists);
                if (cover == null && coverSource != null)
                {
                    try
                    {
                        clip.Cover = ImageBytes(coverSource);
                        WriteImage(Path.ChangeExtension(destination, ".png"), clip.Cover);
                    }
                    catch (Exception) { clip.Cover = null; }
                }
                Settings.Clips.Add(clip);
                Save();
            }
            catch
            {
                Settings.Clips.Remove(clip);
                if (created) File.Delete(destination);
                File.Delete(Path.ChangeExtension(destination, ".png"));
                throw;
            }
            return clip;
        }

        public void Remove(Clip clip)
        {
            int position = Settings.Clips.IndexOf(clip);
            string path = PathFor(clip);
            Settings.Clips.RemoveAt(position);
            try
            {
                Save();
            }
            catch
            {
                Settings.Clips.Insert(position, clip);
                throw;
            }
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".png"));
            File.Delete(Path.ChangeExtension(path, ".jpg"));
        }

        public string ArchiveGroup(SoundGroup group)
        {
            if (group == null || !Settings.Groups.Contains(group))
                throw new InvalidDataException("La carpeta ya no existe.");
            var ids = new HashSet<string> { group.Id };
            bool added;
            do
            {
                added = false;
                foreach (var child in Settings.Groups.Where(item => item.ParentId != null && ids.Contains(item.ParentId)))
                    added |= ids.Add(child.Id);
            } while (added);
            string source = GroupFolder(group);
            string root = Directory.GetParent(Directory.GetParent(ProfileFolder).FullName).FullName;
            string backups = Path.Combine(root, "Backups");
            Directory.CreateDirectory(backups);
            string archive = Path.Combine(backups, "DeletedFolder-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
            var clips = Settings.Clips.ToList();
            var groups = Settings.Groups.ToList();
            Directory.Move(source, archive);
            try
            {
                Settings.Clips.RemoveAll(item => ids.Contains(item.GroupId));
                Settings.Groups.RemoveAll(item => ids.Contains(item.Id));
                Save();
            }
            catch
            {
                Settings.Clips.Clear(); Settings.Clips.AddRange(clips);
                Settings.Groups.Clear(); Settings.Groups.AddRange(groups);
                Directory.Move(archive, source);
                throw;
            }
            return archive;
        }

        public void Save()
        {
            string temporary = settingsFile + ".tmp";
            try
            {
                using (var stream = File.Create(temporary))
                {
                    serializer.WriteObject(stream, Settings);
                    stream.Flush(true);
                }
                if (File.Exists(settingsFile))
                    File.Replace(temporary, settingsFile, null);
                else
                    File.Move(temporary, settingsFile);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }
}
