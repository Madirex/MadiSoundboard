using System;
using System.Collections.Generic;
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
        [DataMember] public string FileName;
        [DataMember] public string Name;
        [DataMember(Name = "Cover", EmitDefaultValue = false)] internal byte[] LegacyCover;
        public byte[] Cover;
        [DataMember] public int Volume;
        [DataMember(EmitDefaultValue = false)] public int[] HotkeyKeys;
        [DataMember(EmitDefaultValue = false)] public string Id;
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
        }
    }

    [DataContract]
    internal sealed class Settings
    {
        [DataMember] public List<Clip> Clips = new List<Clip>();
        [DataMember] public string Headphones;
        [DataMember] public string VirtualOutput;
        [DataMember] public string Microphone;
        [DataMember] public int VoiceVolume = 100;
        [DataMember] public int SoundsVolume = 75;
        [DataMember] public bool Muted;
        [DataMember] public bool ListenToMic;
        [DataMember] public int NoiseStrength = 2;

        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            VoiceVolume = 100;
            SoundsVolume = 75;
            NoiseStrength = 2;
        }
    }

    internal sealed class Library
    {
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
            bool changed = false;
            foreach (var clip in Settings.Clips)
            {
                if (string.IsNullOrEmpty(clip.Id)) { clip.Id = Guid.NewGuid().ToString("N"); changed = true; }
                if (clip.HotkeyKeys == null) { clip.HotkeyKeys = Hotkeys.KeysFor(clip); changed = true; }
                string cover = Path.ChangeExtension(PathFor(clip), ".jpg");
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
                        File.WriteAllBytes(Path.ChangeExtension(target, ".jpg"), clip.LegacyCover);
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
            return AudioPath(ProfileFolder, clip.FileName);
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
                if (!File.Exists(path + ".wav") && !File.Exists(path + ".mp3") && !File.Exists(path + ".jpg"))
                    return candidate + extension;
            }
        }

        public void SaveClip(Clip clip, string previousName, byte[] previousCover)
        {
            string original = clip.FileName;
            string source = PathFor(clip);
            string targetName = clip.Name == previousName ? original :
                AvailableName(ProfileFolder, clip.Name, Path.GetExtension(original), original);
            string target = AudioPath(ProfileFolder, targetName);
            string oldImage = Path.ChangeExtension(source, ".jpg");
            string image = Path.ChangeExtension(target, ".jpg");
            bool renamed = original != targetName;
            bool writeCover = clip.Cover != null && (renamed || previousCover != clip.Cover);
            bool copied = false;
            bool written = false;
            try
            {
                if (renamed)
                {
                    File.Copy(source, target);
                    copied = true;
                }
                if (writeCover)
                {
                    WriteImage(image, clip.Cover);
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
                    if (!renamed && previousCover != null) WriteImage(image, previousCover);
                    else File.Delete(image);
                }
                throw;
            }

            if (renamed) DeleteUnused(source);
            if (renamed || (previousCover != null && clip.Cover == null)) DeleteUnused(oldImage);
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

        public Clip Import(string source)
        {
            var extension = Path.GetExtension(source).ToLowerInvariant();
            if (!IsAudio(extension))
                throw new InvalidDataException("Elige un archivo WAV o MP3.");

            var clip = new Clip
            {
                FileName = AvailableName(ProfileFolder, Path.GetFileNameWithoutExtension(source), extension, null),
                Name = Path.GetFileNameWithoutExtension(source),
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
                Settings.Clips.Add(clip);
                Save();
            }
            catch
            {
                Settings.Clips.Remove(clip);
                if (created) File.Delete(destination);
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
            File.Delete(Path.ChangeExtension(path, ".jpg"));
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
