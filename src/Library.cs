using System;
using System.Collections.Generic;
using System.IO;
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
        [DataMember] public byte[] Cover;
        [DataMember] public int Volume;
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
        public readonly string SoundsFolder;
        public readonly Settings Settings;

        public Library(string folder)
        {
            SoundsFolder = Path.Combine(folder, "Sonidos");
            Directory.CreateDirectory(SoundsFolder);
            settingsFile = Path.Combine(folder, "biblioteca.json");
            if (!File.Exists(settingsFile))
            {
                Settings = new Settings();
                return;
            }

            using (var stream = File.OpenRead(settingsFile))
                Settings = (Settings)serializer.ReadObject(stream);
            if (Settings == null || Settings.Clips == null)
                throw new InvalidDataException("La biblioteca local no se ha podido leer.");
        }

        public string PathFor(Clip clip)
        {
            if (string.IsNullOrEmpty(clip.FileName) || clip.FileName != Path.GetFileName(clip.FileName))
                throw new InvalidDataException("La ruta del sonido no es válida.");
            return Path.Combine(SoundsFolder, clip.FileName);
        }

        public Clip Import(string source)
        {
            var extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension != ".wav" && extension != ".mp3")
                throw new InvalidDataException("Elige un archivo WAV o MP3.");

            var clip = new Clip
            {
                FileName = Guid.NewGuid().ToString("N") + extension,
                Name = Path.GetFileNameWithoutExtension(source),
                Volume = 100
            };
            string destination = PathFor(clip);
            try
            {
                File.Copy(source, destination);
                AudioEngine.ValidateClip(destination);
                Settings.Clips.Add(clip);
                Save();
            }
            catch
            {
                Settings.Clips.Remove(clip);
                File.Delete(destination);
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
