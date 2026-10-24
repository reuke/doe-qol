using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;

namespace DoeQol.UI
{
    // Observe the game's own preview once. Both localization and the optional notes
    // need its identity; generating it again would reseed Unity's shared RNG.
    internal static class CryptPreview
    {
        internal sealed class Entry
        {
            public int Seed, Tier, Meta;
            public string Name;
            public WeaponFactory.EquippableStats Primary, Secondary;
            public WeaponFactory.EquippableType Type;
            public Il2CppSystem.Collections.Generic.List<int> NameIds;
            public bool HasEffects;
            public Entry Previous;
        }

        [ThreadStatic] private static Entry _capturing;
        private static readonly Dictionary<(int Seed, int Tier, int Meta), Entry> Entries = new();
        private static HarmonyLib.Harmony _patches;
        private static readonly PanelReadiness Readiness = new();

        public static void Initialize()
        {
            _patches = new HarmonyLib.Harmony("DOE-QOL.CryptPreview");
            _patches.Patch(AccessTools.Method(typeof(WeaponFactory), nameof(WeaponFactory.GetCryptRingName)),
                prefix: new HarmonyMethod(typeof(CryptPreview), nameof(Begin)),
                postfix: new HarmonyMethod(typeof(CryptPreview), nameof(Complete)),
                finalizer: new HarmonyMethod(typeof(CryptPreview), nameof(Finish)));
            _patches.Patch(AccessTools.Method(typeof(WeaponFactory), nameof(WeaponFactory.GetRandomEquippableStats)),
                postfix: new HarmonyMethod(typeof(CryptPreview), nameof(ReadEffects)));
            _patches.Patch(AccessTools.Method(typeof(EquippableNameData), nameof(EquippableNameData.Generate),
                new[] { typeof(int), typeof(WeaponFactory.EquippableType), typeof(WeaponFactory.EquippableStats),
                    typeof(WeaponFactory.WeaponClass), typeof(string).MakeByRefType() }),
                postfix: new HarmonyMethod(typeof(CryptPreview), nameof(ReadNameIds)));
        }

        private static void Begin(int __0, TierOverride __1, out Entry __state)
        {
            __state = new Entry { Seed = __0, Tier = (int)__1, Meta = -1, Previous = _capturing };
            _capturing = __state;
            try
            {
                // Same pure getter as native GetCryptRingName: it falls back to the
                // profile while the avatar or its level is still being initialized.
                __state.Meta = AvatarPlayer.GetLocalPlayerMetaLevel();
            }
            catch (Exception error) when (Readiness.Retry(error, "Crypt preview identity")) { }
        }

        private static void ReadEffects(WeaponFactory.EquippableDef __result)
        {
            if (_capturing == null || __result == null) return;
            _capturing.Primary = __result.primaryPerk;
            _capturing.Secondary = __result.secondaryPerk;
            _capturing.HasEffects = true;
            // The preview's tier-zero statValue is not the final reward roll.
        }

        private static void ReadNameIds(WeaponFactory.EquippableType __1, Il2CppSystem.Collections.Generic.List<int> __result)
        {
            if (_capturing == null || __result == null) return;
            _capturing.Type = __1;
            _capturing.NameIds = __result;
        }

        private static void Complete(string __result, Entry __state)
        {
            if (__state == null || !__state.HasEffects || __state.Meta < 0) return;
            __state.Name = __result;
            Entries[(__state.Seed, __state.Tier, __state.Meta)] = __state;
        }

        private static Exception Finish(Exception __exception, Entry __state)
        {
            if (__state != null) _capturing = __state.Previous;
            return __exception;
        }

        public static bool IsCurrent(CryptDialingDevice device)
        {
            if (!device || !device.seedReady || device.cryptInvalid || device.generatedDungeon == null ||
                device.currentRunes == null) return false;
            int count = device.currentRunes.Count;
            if (count < 3 || count > 7) return false;
            int seed = GameManager.GetDungeonSeedFromRunes(
                device.currentRunes.Cast<Il2CppSystem.Collections.Generic.IList<byte>>());
            return device.generatedDungeon.seed == seed;
        }

        public static Entry Find(CryptDialingDevice device)
        {
            if (!IsCurrent(device) || !device.infoPanel || !device.infoPanel.ringTypeValue) return null;
            int seed = device.generatedDungeon.seed, count = device.currentRunes.Count;
            int tier = count == 3 ? seed & 1 : count == 4 ? (seed & 1) | 2 : count - 1;
            return Entries.TryGetValue((seed, tier, AvatarPlayer.GetLocalPlayerMetaLevel()), out var entry) &&
                entry.Name == device.infoPanel.ringTypeValue.text ? entry : null;
        }

        public static bool RefreshName(CryptDialingDevice device)
        {
            var entry = Find(device);
            var generator = GameManager.equippableNameGenerator;
            if (entry?.NameIds == null) return true; // No captured preview to repaint.
            if (!generator) return false;
            // This overload only joins the captured word IDs. It does not roll a name or reward.
            string name = generator.Generate(entry.NameIds, entry.Type);
            if (string.IsNullOrEmpty(name)) return false;
            if (name == entry.Name) return true;
            device.infoPanel.ringTypeValue.text = name;
            entry.Name = name;
            return true;
        }

        public static void Reset() { Entries.Clear(); _capturing = null; }
        public static void Stop() { _patches?.UnpatchSelf(); Reset(); }
    }
}
