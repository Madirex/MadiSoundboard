using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MadiSoundboard
{
    internal sealed class DeckDevice
    {
        public string Name;
        public string Model;
        public string Uuid;
        public int Rows;
        public int Columns;
        public override string ToString() { return Name + " · " + Model + " · " + (Rows * Columns) + " teclas"; }
    }

    internal sealed class DeckProfileExporter
    {
        private readonly Library library;
        private readonly Settings settings;
        private readonly DeckDevice device;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private readonly Dictionary<string, object> pages = new Dictionary<string, object>();
        private readonly Dictionary<string, byte[]> images = new Dictionary<string, byte[]>();
        private string profileFolder;

        private DeckProfileExporter(Library library, DeckDevice device)
        {
            this.library = library;
            settings = library.Settings;
            this.device = device;
        }

        public static List<DeckDevice> InstalledDevices()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Elgato", "StreamDeck", "ProfilesV3");
            var result = new Dictionary<string, DeckDevice>();
            if (!Directory.Exists(root)) return result.Values.ToList();
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            foreach (string folder in Directory.EnumerateDirectories(root, "*.sdProfile"))
            {
                try
                {
                    var manifest = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(folder, "manifest.json")));
                    var device = (Dictionary<string, object>)manifest["Device"];
                    var pages = (Dictionary<string, object>)manifest["Pages"];
                    string uuid = device["UUID"] as string;
                    string model = device["Model"] as string;
                    if (string.IsNullOrEmpty(uuid) || string.IsNullOrEmpty(model)) continue;
                    int rows = 0, columns = 0;
                    string current = pages["Current"] as string;
                    string page = Path.Combine(folder, "Profiles", current, "manifest.json");
                    if (File.Exists(page))
                        foreach (Match match in Regex.Matches(File.ReadAllText(page), "\\\"([0-9]+),([0-9]+)\\\"\\s*:"))
                        {
                            rows = Math.Max(rows, int.Parse(match.Groups[1].Value) + 1);
                            columns = Math.Max(columns, int.Parse(match.Groups[2].Value) + 1);
                        }
                    if (rows * columns < 6) { rows = 3; columns = 5; }
                    DeckDevice existing;
                    if (!result.TryGetValue(uuid, out existing) || rows * columns > existing.Rows * existing.Columns)
                        result[uuid] = new DeckDevice { Name = manifest["Name"] as string ?? "Stream Deck",
                            Model = model, Uuid = uuid, Rows = rows, Columns = columns };
                }
                catch (Exception) { }
            }
            return result.Values.OrderBy(item => item.Model).ToList();
        }

        public static void Export(Library library, string groupId, DeckDevice device, string path)
        {
            new DeckProfileExporter(library, device).Write(groupId, path);
        }

        private void Write(string groupId, string path)
        {
            profileFolder = Guid.NewGuid().ToString("D").ToUpperInvariant() + ".sdProfile";
            string rootPage = BuildPage(Items(groupId), true);
            string title = groupId == null ? "Madi Soundboard" : settings.Groups.First(item => item.Id == groupId).Name;
            var root = new Dictionary<string, object> {
                { "Device", new { Model = device.Model, UUID = device.Uuid } },
                { "Name", "Madi Soundboard · " + title },
                { "Pages", new { Current = rootPage, Default = rootPage, Pages = new[] { rootPage } } },
                { "Version", "3.0" }
            };
            string temporary = path + ".tmp";
            try
            {
                using (var file = File.Create(temporary))
                using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
                {
                    AddText(archive, profileFolder + "/manifest.json", json.Serialize(root));
                    foreach (var page in pages)
                        AddText(archive, profileFolder + "/Profiles/" + page.Key + "/manifest.json", json.Serialize(page.Value));
                    foreach (var image in images)
                    {
                        using (var stream = archive.CreateEntry(profileFolder + "/Profiles/" + image.Key).Open())
                            stream.Write(image.Value, 0, image.Value.Length);
                    }
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }

        private sealed class Item
        {
            public SoundGroup Group;
            public Clip Clip;
            public List<Item> More;
        }

        private List<Item> Items(string groupId)
        {
            return settings.Groups.Where(item => item.ParentId == groupId).Select(item => new Item { Group = item })
                .Concat(settings.Clips.Where(item => item.GroupId == groupId).Select(item => new Item { Clip = item })).ToList();
        }

        private string BuildPage(List<Item> items, bool root)
        {
            string id = Guid.NewGuid().ToString("D").ToUpperInvariant();
            int capacity = Math.Max(2, device.Rows * device.Columns);
            int available = capacity - (root ? 0 : 1);
            if (items.Count > available)
                items = items.Take(available - 1).Concat(new[] { new Item { More = items.Skip(available - 1).ToList() } }).ToList();
            var actions = new Dictionary<string, object>();
            int slot = 0;
            if (!root) actions[Key(slot++)] = BackAction();
            foreach (var item in items)
            {
                if (item.Clip != null) actions[Key(slot++)] = SoundAction(item.Clip);
                else
                {
                    string child = BuildPage(item.More ?? Items(item.Group.Id), false);
                    string label = item.More == null ? item.Group.Name : "Más sonidos";
                    actions[Key(slot++)] = FolderAction(label, child, item.Group == null ? null : item.Group.Icon, id);
                }
            }
            pages[id] = new { Controllers = new[] { new { Actions = actions, Type = "Keypad" } }, Icon = "", Name = "" };
            return id;
        }

        private string Key(int slot) { return (slot / device.Columns) + "," + (slot % device.Columns); }

        private static object BaseAction(string name, string pluginName, string pluginUuid, string uuid, object settings, object[] states)
        {
            return new { ActionID = Guid.NewGuid().ToString("D"), LinkedTitle = true, Name = name,
                Plugin = new { Name = pluginName, UUID = pluginUuid, Version = "1.0" },
                Resources = (object)null, Settings = settings, State = 0, States = states, UUID = uuid };
        }

        private static object BackAction()
        {
            const string id = "com.elgato.streamdeck.profile.backtoparent";
            return BaseAction("Parent Folder", "Open Parent Folder", id, id, new { }, new object[] { new { } });
        }

        private object SoundAction(Clip clip)
        {
            const string plugin = "com.madirex.madisoundboard";
            return new { ActionID = Guid.NewGuid().ToString("D"), LinkedTitle = true, Name = "Reproducir sonido",
                Plugin = new { Name = "Madi Soundboard", UUID = plugin, Version = "1.3.0.0" },
                Resources = (object)null, Settings = new { soundId = clip.Id, groupId = clip.GroupId }, State = 0,
                States = new[] { new { FontFamily = clip.DeckFont ?? "Impact", Title = " ",
                    TitleAlignment = clip.DeckPosition ?? "top" } }, UUID = plugin + ".play" };
        }

        private object FolderAction(string name, string child, byte[] icon, string page)
        {
            const string id = "com.elgato.streamdeck.profile.openchild";
            var state = new Dictionary<string, object> { { "Title", name }, { "FontFamily", settings.DeckFont ?? "Impact" },
                { "TitleAlignment", settings.DeckPosition ?? "top" } };
            if (icon != null)
            {
                string image = "Images/" + Guid.NewGuid().ToString("N") + ".png";
                state["Image"] = image;
                using (var input = new MemoryStream(icon))
                using (var original = Image.FromStream(input))
                using (var thumbnail = new Bitmap(original, 144, 144))
                using (var output = new MemoryStream())
                {
                    thumbnail.Save(output, ImageFormat.Png);
                    images[page + "/" + image] = output.ToArray();
                }
            }
            return BaseAction("Create Folder", "Create Folder", id, id,
                new { ProfileUUID = child }, new object[] { state });
        }

        private static void AddText(ZipArchive archive, string path, string value)
        {
            using (var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false)))
                writer.Write(value);
        }
    }
}
