using System;
using System.Globalization;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;

namespace DoeQol.UI
{
    // Slot labels inherit the Storage key, but their text belongs to the shelf.
    // Keep this guard through Russian-off refresh and deferred native activation.
    internal static class ShelfText
    {
        private const string StorageKey = "playerroom.storage";
        private struct Snapshot
        {
            public ShelfSlot Slot;
            public string Text;
        }

        private static HarmonyLib.Harmony _patches;
        private static bool _running;
        private static int _mainThread;
        private static long _retryAfter, _nextLog;

        // Called on a Unity frame. No scene scan or retained label registry is needed.
        public static void Initialize()
        {
            if (_running || Environment.TickCount64 < _retryAfter) return;
            _mainThread = Environment.CurrentManagedThreadId;
            try
            {
                if (!Stop()) return; // Finish a partial installation before retrying.
                _patches = new HarmonyLib.Harmony("DOE-QOL.ShelfText");
                foreach (string name in new[] { "LocalizeText", "OnEnable", "OnLanguageChanged" })
                {
                    var target = AccessTools.DeclaredMethod(typeof(LocalizedTextMesh), name);
                    if (target == null) throw new MissingMethodException(typeof(LocalizedTextMesh).FullName, name);
                    _patches.Patch(target,
                        prefix: new HarmonyMethod(typeof(ShelfText), nameof(Capture)),
                        finalizer: new HarmonyMethod(typeof(ShelfText), nameof(Finish)));
                }
                _running = true;
            }
            catch (Exception error)
            {
                _retryAfter = Environment.TickCount64 + 5000;
                Report(error);
                Stop();
            }
        }

        private static void Capture(LocalizedTextMesh __instance, out Snapshot __state)
        {
            __state = default;
            if (!_running || Environment.CurrentManagedThreadId != _mainThread) return;
            try
            {
                if (!PanelReadiness.Alive(__instance) || __instance.stringID != StorageKey) return;
                var slot = __instance.GetComponentInParent<ShelfSlot>(true);
                if (!PanelReadiness.Alive(slot) || !PanelReadiness.Alive(slot.textMesh) ||
                    slot.textMesh.Pointer != __instance.Pointer) return;
                __state = new Snapshot { Slot = slot, Text = __instance.text };
            }
            catch (Exception error) { Report(error); }
        }

        private static Exception Finish(LocalizedTextMesh __instance, Snapshot __state, Exception __exception)
        {
            if (ReferenceEquals(__state.Slot, null) || Environment.CurrentManagedThreadId != _mainThread)
                return __exception;
            try
            {
                var slot = __state.Slot;
                if (!PanelReadiness.Alive(slot) || !PanelReadiness.Alive(__instance) ||
                    !PanelReadiness.Alive(slot.textMesh) || slot.textMesh.Pointer != __instance.Pointer ||
                    __instance.stringID != StorageKey) return __exception;

                string storage = LocalizationManager.GetLocalizedText(StorageKey, __instance.defaultText);
                if (__instance.stripFormatting && storage != null)
                    storage = Regex.Replace(storage, LocalizedTextMesh.pattern, "");
                // A nested guard or another owner callback may already have supplied fresh text.
                if (__instance.text != storage) return __exception;

                string text = __state.Text;
                try
                {
                    var shelf = slot.shelf;
                    if (PanelReadiness.Alive(shelf) && !shelf.isPreSceneLoad && PanelReadiness.Alive(shelf.player))
                    {
                        if (shelf.TryCast<ShelfTrophies>() != null && slot.propLocalizedText != null)
                        {
                            // LocalizationKey's native conversion inlines the lookup, bypassing
                            // our Russian postfix. Use the public lookup for the same key.
                            string key = slot.propLocalizedText.key;
                            string format = string.IsNullOrEmpty(key) ? "" : LocalizationManager.GetLocalizedText(key, key);
                            text = PlayerXPTable.GetDecoratedText(slot.decorationLevel,
                                string.Format(CultureInfo.InvariantCulture, format, slot.propTextParam));
                        }
                        else if (shelf.TryCast<ShelfStorage>() != null && slot.maxCount > 0 &&
                            slot.propLocalizedText != null && !slot.propLocalizedText.IsValid)
                            text = slot.count.ToString(CultureInfo.InvariantCulture) + "/" +
                                slot.maxCount.ToString(CultureInfo.InvariantCulture);
                    }
                }
                catch (Exception error) { Report(error); } // Preserve the snapshot if the owner is not ready.
                if (__instance.text != text) __instance.text = text;
            }
            catch (Exception error) { Report(error); }
            return __exception; // Never hide an exception from the native call.
        }

        private static void Report(Exception error)
        {
            if (Environment.TickCount64 < _nextLog) return;
            _nextLog = Environment.TickCount64 + 30000;
            MelonLogger.Warning("Shelf text protection: " + error);
        }

        public static bool Stop()
        {
            _running = false;
            try
            {
                _patches?.UnpatchSelf();
                _patches = null;
                return true;
            }
            catch (Exception error)
            {
                _retryAfter = Environment.TickCount64 + 5000;
                Report(error);
                return false;
            }
        }
    }
}
