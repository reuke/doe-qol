using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MelonLoader;
using MelonLoader.Utils;
using DoeQol.Content;

namespace DoeQol
{
    internal sealed class ModSettings
    {
        internal sealed record ToggleOption(string LabelKey, Func<bool> Read, Action<bool> Write)
        {
            public string Label => TextCatalog.Ui(LabelKey);
            public bool Value => Read();
        }

        private static readonly string FilePath = Path.Combine(MelonEnvironment.UserDataDirectory, "DOE-QOL.json");
        // System.Text.Json always uses invariant JSON numbers. Unreadable files are reset below.
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };
        public static readonly ModSettings Current = Load();

        public bool Allies { get; set; }
        public bool AllyNames { get; set; }
        public bool Enemies { get; set; }
        public bool EnemyNames { get; set; }
        public bool EnemyTraits { get; set; }
        public bool WeaponCounters { get; set; }
        public bool MovementInput { get; set; }
        public bool DisableControllerVibration { get; set; }
        public float MovementDeadZone { get; set; } = 0.2f;
        public float MovementFullInput { get; set; } = 0.5f;
        public bool ItemInfo { get; set; }
        public bool LootInfo { get; set; }
        public bool ExoInfo { get; set; }
        public bool CryptInfo { get; set; }
        public bool Russian { get; set; }
        public float WidthMeters { get; set; } = 0.48f;
        public float HeightMeters { get; set; } = 0.066f;
        public float MaxDistanceMeters { get; set; } = 30f;
        public float PanelWidthScale { get; set; } = 1f;
        public float PanelHeightScale { get; set; } = 1f;
        public float PanelFontSize { get; set; } = 26f;
        [JsonIgnore]
        public IReadOnlyList<ToggleOption> Toggles { get; }

        public ModSettings()
        {
            Toggles = new ToggleOption[]
            {
                new("settings.allies", () => Allies, value => Allies = value),
                new("settings.allyNames", () => AllyNames, value => AllyNames = value),
                new("settings.enemies", () => Enemies, value => Enemies = value),
                new("settings.enemyNames", () => EnemyNames, value => EnemyNames = value),
                new("settings.enemyTraits", () => EnemyTraits, value => EnemyTraits = value),
                new("settings.ammo", () => WeaponCounters, value => WeaponCounters = value),
                new("settings.movement", () => MovementInput, value => MovementInput = value),
                new("settings.noVibration", () => DisableControllerVibration, value => DisableControllerVibration = value),
                new("settings.items", () => ItemInfo, value => ItemInfo = value),
                new("settings.loot", () => LootInfo, value => LootInfo = value),
                new("settings.exo", () => ExoInfo, value => ExoInfo = value),
                new("settings.crypt", () => CryptInfo, value => CryptInfo = value),
                new("settings.russian", () => Russian, value => Russian = value)
            };
        }

        private static ModSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var loaded = JsonSerializer.Deserialize<ModSettings>(File.ReadAllText(FilePath), JsonOptions);
                    if (loaded != null) return loaded;
                }
            }
            catch (Exception exception) { MelonLogger.Warning("Settings reset to defaults: " + exception.Message); }
            var defaults = new ModSettings();
            defaults.Save();
            return defaults;
        }

        public void Toggle(ToggleOption option)
        {
            option.Write(!option.Value);
            Save();
        }

        private void Save()
        {
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions)); }
            catch (Exception exception) { MelonLogger.Error("Cannot save settings: " + exception.Message); }
        }

        public float Width => float.IsFinite(WidthMeters) ? Math.Clamp(WidthMeters, 0.2f, 2f) : 0.48f;
        public float Height => float.IsFinite(HeightMeters) ? Math.Clamp(HeightMeters, 0.04f, 0.3f) : 0.066f;
        public float Distance => float.IsFinite(MaxDistanceMeters) ? Math.Clamp(MaxDistanceMeters, 1f, 100f) : 30f;
        public float PanelWidth => float.IsFinite(PanelWidthScale) ? Math.Clamp(PanelWidthScale, 1f, 2f) : 1;
        public float PanelHeight => float.IsFinite(PanelHeightScale) ? Math.Clamp(PanelHeightScale, 1f, 2f) : 1;
        public float PanelFont => float.IsFinite(PanelFontSize) ? Math.Clamp(PanelFontSize, 18, 48) : 26;
        public float MoveDeadZone => float.IsFinite(MovementDeadZone) ? Math.Clamp(MovementDeadZone, 0, 0.9f) : 0.2f;
        public float MoveFullInput => Math.Clamp(float.IsFinite(MovementFullInput) ? MovementFullInput : 0.5f, MoveDeadZone, 1);
        public bool AnyEnemy => Enemies || EnemyNames || EnemyTraits;
        public int Switches => (Allies ? 1 : 0) | (Enemies ? 2 : 0) |
            (EnemyNames ? 4 : 0) | (EnemyTraits ? 8 : 0) | (AllyNames ? 16 : 0);
    }
}
