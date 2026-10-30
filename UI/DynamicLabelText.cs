using System;
using System.Globalization;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;

namespace DoeQol.UI
{
    // Some prefab labels inherit a key although their text belongs to a dynamic owner.
    // Keep this guard through Russian-off refresh and deferred native activation.
    internal static class DynamicLabelText
    {
        private const string StorageKey = "playerroom.storage";
        private struct Snapshot
        {
            public ShelfSlot Slot;
            public InteractableButton Button;
            public string Key;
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
                _patches = new HarmonyLib.Harmony("DOE-QOL.DynamicLabelText");
                // OnEnable/OnLanguageChanged now call this method without inlining it.
                var target = AccessTools.DeclaredMethod(typeof(LocalizedTextMesh), "LocalizeText");
                if (target == null) throw new MissingMethodException(typeof(LocalizedTextMesh).FullName, "LocalizeText");
                _patches.Patch(target,
                    prefix: new HarmonyMethod(typeof(DynamicLabelText), nameof(Capture)),
                    finalizer: new HarmonyMethod(typeof(DynamicLabelText), nameof(Finish)));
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
                if (!PanelReadiness.Alive(__instance) || string.IsNullOrWhiteSpace(__instance.stringID)) return;
                var button = __instance.GetComponentInParent<InteractableButton>(true);
                if (PanelReadiness.Alive(button) && PanelReadiness.Alive(button.label) &&
                    button.label.Pointer == __instance.Pointer && HasDynamicCaption(button))
                {
                    __state = new Snapshot { Button = button, Key = __instance.stringID, Text = __instance.text };
                    return;
                }
                if (__instance.stringID != StorageKey) return;
                var slot = __instance.GetComponentInParent<ShelfSlot>(true);
                if (!PanelReadiness.Alive(slot) || !PanelReadiness.Alive(slot.textMesh) ||
                    slot.textMesh.Pointer != __instance.Pointer) return;
                var shelf = slot.shelf;
                if ((!PanelReadiness.Alive(shelf) || shelf.TryCast<ShelfTrophies>() == null) &&
                    !PanelReadiness.Alive(slot.GetComponentInParent<ShelfTrophies>(true))) return;
                __state = new Snapshot { Slot = slot, Key = __instance.stringID, Text = __instance.text };
            }
            catch (Exception error) { Report(error); }
        }

        private static bool SameButton(InteractableButton candidate, InteractableButton button) =>
            PanelReadiness.Alive(candidate) && candidate.Pointer == button.Pointer;

        private static bool HasDynamicCaption(InteractableButton button)
        {
            var chest = button.GetComponentInParent<InventoryChest>(true);
            if (PanelReadiness.Alive(chest) && (SameButton(chest.storeAllButton, button) ||
                SameButton(chest.takeOneButton, button) || SameButton(chest.takeAllButton, button))) return true;
            var table = button.GetComponentInParent<TradingTable>(true);
            return PanelReadiness.Alive(table) && (SameButton(table.readyButton, button) ||
                SameButton(table.offerCancelButton, button) || SameButton(table.approveButton, button) ||
                SameButton(table.disapproveButton, button) || SameButton(table.messageButton1, button) ||
                SameButton(table.messageButton2, button) || SameButton(table.equipLeftButton, button) ||
                SameButton(table.equipRightButton, button) || SameButton(table.equipBackButton, button) ||
                SameButton(table.storeSidearmButton, button) || SameButton(table.storeBackButton, button) ||
                SameButton(table.doneButton, button));
        }

        private static Exception Finish(LocalizedTextMesh __instance, Snapshot __state, Exception __exception)
        {
            if ((ReferenceEquals(__state.Slot, null) && ReferenceEquals(__state.Button, null)) ||
                Environment.CurrentManagedThreadId != _mainThread)
                return __exception;
            try
            {
                if (!PanelReadiness.Alive(__instance) || __instance.stringID != __state.Key) return __exception;
                var slot = __state.Slot;
                var button = __state.Button;
                if (!ReferenceEquals(button, null))
                {
                    if (!PanelReadiness.Alive(button) || !PanelReadiness.Alive(button.label) ||
                        button.label.Pointer != __instance.Pointer) return __exception;
                }
                else if (!PanelReadiness.Alive(slot) || !PanelReadiness.Alive(slot.textMesh) ||
                    slot.textMesh.Pointer != __instance.Pointer) return __exception;

                string caption = LocalizationManager.GetLocalizedText(__state.Key.Trim(), __instance.defaultText);
                if (__instance.stripFormatting && caption != null)
                    caption = Regex.Replace(caption, LocalizedTextMesh.pattern, "");
                // A nested guard or another owner callback may already have supplied fresh text.
                if (__instance.text != caption) return __exception;

                string text = __state.Text;
                if (!ReferenceEquals(button, null))
                {
                    // The owning chest/table supplies the caption on language changes.
                    // Keep font localization, but never replace its caption with a prefab key.
                    if (__instance.text != text) __instance.text = text;
                    return __exception;
                }
                try
                {
                    var shelf = slot.shelf;
                    if (PanelReadiness.Alive(shelf) && !shelf.isPreSceneLoad && PanelReadiness.Alive(shelf.player))
                    {
                        if (shelf.TryCast<ShelfTrophies>() != null && slot.propLocalizedText != null)
                        {
                            // Resolve the trophy's own key, not the inherited Storage caption.
                            string key = slot.propLocalizedText.key;
                            string format = string.IsNullOrEmpty(key) ? "" : LocalizationManager.GetLocalizedText(key, key);
                            text = PlayerXPTable.GetDecoratedText(slot.decorationLevel,
                                string.Format(CultureInfo.InvariantCulture, format, slot.propTextParam));
                        }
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
            MelonLogger.Warning("Dynamic label protection: " + error);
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
