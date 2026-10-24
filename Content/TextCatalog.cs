using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using MelonLoader;
using MelonLoader.Utils;

namespace DoeQol.Content
{
    internal static class TextCatalog
    {
        internal sealed class Entry
        {
            public string en { get; set; }
            public string ru { get; set; }
            public string briefEn { get; set; }
            public string briefRu { get; set; }
        }

        private static readonly Dictionary<string, Dictionary<string, Entry>> Files = new();
        private static Dictionary<string, string> _game = new();
        private static bool _loaded;

        public static void Load()
        {
            if (_loaded) return;
            foreach (string name in new[] { "ui", "weapons", "weapon-perks", "weapon-descriptions", "ring-perks", "ring-descriptions", "exo-perks", "exo-ranks" })
                Files[name] = Read<Dictionary<string, Entry>>(name + ".json");
            _game = Read<Dictionary<string, string>>("game.ru.json");
            _loaded = true;
        }

        internal static T Read<T>(string name) where T : class, new()
        {
            string path = Path.Combine(MelonEnvironment.ModsDirectory, "DOE-QOL-Content", name);
            try
            {
                if (File.Exists(path)) return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T();
            }
            catch (Exception exception) { MelonLogger.Warning("Cannot read " + name + ": " + exception.Message); }
            using var stream = typeof(MainMod).Assembly.GetManifestResourceStream("DoeQol.Content." + name);
            return stream == null ? new T() : JsonSerializer.Deserialize<T>(stream) ?? new T();
        }

        public static string Note(string group, string id)
        {
            if (!_loaded) Load();
            if (id == null || !Files.TryGetValue(group, out var entries) || !entries.TryGetValue(id, out var entry) || entry == null) return null;
            string value = ModSettings.Current.Russian && !string.IsNullOrWhiteSpace(entry.ru) ? entry.ru : entry.en;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        public static string Ui(string id) => Note("ui", id) ?? id;
        public static string Brief(string group, string id)
        {
            if (!_loaded) Load();
            if (id == null || !Files.TryGetValue(group, out var entries) || !entries.TryGetValue(id, out var entry) || entry == null) return null;
            string value = ModSettings.Current.Russian && !string.IsNullOrWhiteSpace(entry.briefRu) ? entry.briefRu : entry.briefEn;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        public static string Format(string id, params object[] args) => string.Format(CultureInfo.InvariantCulture, Ui(id), args);
        public static string GameTranslation(string id) => id != null && _game.TryGetValue(id, out var text) &&
            !string.IsNullOrWhiteSpace(text) ? text : null;
    }
}
