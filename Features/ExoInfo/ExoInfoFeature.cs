using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;
using DoeQol.UI;
using UnityEngine;
using Object = UnityEngine.Object;
using ModuleList = Il2CppSystem.Collections.Generic.List<Il2Cpp.ExosuitModule>;

namespace DoeQol.Features.ExoInfo
{
    public sealed class ExoInfoFeature : IFeature
    {
        private sealed class View
        {
            public ExoPointsStation Station;
            public ModuleList OriginalItems, Items;
            public ExosuitModule Displayed;
            public bool NativePreviewPending;
            public bool NativeButtonsPending;
            public InfoPanel Panel;
            public readonly Dictionary<int, ExoUnlockLabel> UnlockLabels = new();
        }

        private static ExoInfoFeature _instance;
        private readonly Dictionary<int, View> _views = new();
        private ExoPointsStation[] _stations = Array.Empty<ExoPointsStation>();
        private HarmonyLib.Harmony _patches;
        private float _nextSearch, _nextSample;
        private bool _restoring;
        private readonly PanelReadiness _readiness = new();
        public string Name => "ExoInfo";
        public bool Enabled => ModSettings.Current.ExoInfo;
        private bool HooksEnabled => !_restoring && Enabled;

        public void Start()
        {
            _instance = this;
            _patches = new HarmonyLib.Harmony("DOE-QOL.ExoInfo");
            _patches.Patch(AccessTools.Method(typeof(ExoPointsStation), nameof(ExoPointsStation.EV_ShowModuleInfo)),
                postfix: new HarmonyMethod(typeof(ExoInfoFeature), nameof(AfterShow)));
            _patches.Patch(AccessTools.Method(typeof(ExoPointsStation), nameof(ExoPointsStation.EV_SelectModule)),
                postfix: new HarmonyMethod(typeof(ExoInfoFeature), nameof(AfterSelect)));
            _patches.Patch(AccessTools.Method(typeof(ExoPointsStation), nameof(ExoPointsStation.ClearSelectedModule)),
                postfix: new HarmonyMethod(typeof(ExoInfoFeature), nameof(AfterClear)));
            _patches.Patch(AccessTools.Method(typeof(ExoPointsStation), nameof(ExoPointsStation.EV_BuyPerk)),
                prefix: new HarmonyMethod(typeof(ExoInfoFeature), nameof(BeforeBuy)));
            _patches.Patch(AccessTools.Method(typeof(ExoPointsStation), nameof(ExoPointsStation.EV_EquipPerk)),
                prefix: new HarmonyMethod(typeof(ExoInfoFeature), nameof(BeforeEquip)));
            _patches.Patch(AccessTools.Method(typeof(ExoPointsStation), nameof(ExoPointsStation.UpdateItemButtons)),
                postfix: new HarmonyMethod(typeof(ExoInfoFeature), nameof(AfterUpdateButtons)));
        }

        private View GetView(ExoPointsStation station)
        {
            int id = station.GetInstanceID();
            if (!_views.TryGetValue(id, out var view))
            {
                view = new View { Station = station };
                _views.Add(id, view);
            }
            return view;
        }

        public void Update()
        {
            if (Time.unscaledTime < _nextSample) return;
            _nextSample = Time.unscaledTime + 0.2f;
            if (Time.unscaledTime >= _nextSearch)
            {
                _nextSearch = Time.unscaledTime + 2;
                _stations = Object.FindObjectsOfType<ExoPointsStation>(true);
            }
            foreach (var station in _stations)
            {
                if (!station) continue;
                var view = GetView(station);
                try
                {
                    int state = (int)station.state;
                    if (!station.isActiveAndEnabled || !station.visible || state < 1 || state > 4)
                    {
                        view.Panel?.Dispose(); view.Panel = null; view.Displayed = null;
                        continue;
                    }
                    UseFullCatalog(view);
                    if (view.NativeButtonsPending)
                    {
                        station.UpdateItemButtons();
                        view.NativeButtonsPending = false;
                    }
                    UpdateUnlockLabels(view);
                    ApplyNativePreview(view);
                    var module = view.Displayed ?? station.selectedModule;
                    if (module == null || !station.propertiesParent)
                    {
                        view.Panel?.Dispose(); view.Panel = null;
                        continue;
                    }
                    // Native hover-exit can clear the text while its coroutine restores selection.
                    // Keep the selected detail; SourceText hides it until the native text returns.
                    if (!InfoPanel.TextVisible(station.statsText)) { view.Panel?.Hide(); continue; }
                    if (view.Panel == null || !view.Panel.IsAlive)
                    {
                        view.Panel?.Dispose();
                        view.Panel = InfoPanel.CreateDescription();
                        if (view.Panel == null) continue;
                        view.Panel.VisibleWhen = () => station && station.isActiveAndEnabled && station.visible &&
                            (int)station.state >= 1 && (int)station.state <= 4 && ModSettings.Current.ExoInfo;
                    }
                    view.Panel.SourceText = station.statsText;
                    if (!view.Panel.PlaceBeside(station.statsText.transform.parent, station.propertiesParent, true, 25)) continue;
                    view.Panel.SetDocument(ExoDetails.Describe(module));
                }
                catch (Exception error) when (_readiness.Retry(error, "EXO panel")) { view.Panel?.Hide(); }
            }
        }

        private static void AfterUpdateButtons(ExoPointsStation __instance)
        {
            if (_instance == null || !_instance.HooksEnabled || !__instance) return;
            try { UpdateUnlockLabels(_instance.GetView(__instance)); }
            catch (Exception error) when (_instance._readiness.Retry(error, "EXO unlock labels")) { }
        }

        private static void UpdateUnlockLabels(View view)
        {
            // Clear reused slots first, including buttons absent from a shorter/new page.
            foreach (var label in view.UnlockLabels.Values) label.SetUnlockLevel(0);
            var station = view.Station;
            var player = AvatarPlayer.LocalAvatar;
            if (!station || !player || station.itemButtons == null || station.availItems == null) return;
            int playerLevel = player.PlayerMetaLevel.Value;
            for (int i = 0; i < station.itemButtons.Count; i++)
            {
                var button = station.itemButtons[i];
                int index = station.startingIdx + i;
                if (!button || index < 0 || index >= station.availItems.Count) continue;
                var module = station.availItems[index];
                if (module == null || module.unlockAtLevel <= playerLevel) continue;
                int id = button.GetInstanceID();
                if (!view.UnlockLabels.TryGetValue(id, out var label) || !label.IsAlive)
                {
                    label?.Dispose();
                    view.UnlockLabels.Remove(id);
                    if (!station.visible || !button.gameObject.activeInHierarchy) continue;
                    label = ExoUnlockLabel.Create(button, station.statsText ? station.statsText.font : null);
                    if (label == null) continue;
                    view.UnlockLabels[id] = label;
                }
                label.SetUnlockLevel(module.unlockAtLevel);
            }
        }

        private void UseFullCatalog(View view)
        {
            var station = view.Station;
            if (station.availItems == null || station.maxPropertyItems <= 0 || GameManager.AvailableExosuitPerks == null) return;
            int type = station.lastMode switch
            {
                ExoPointsStation.Mode.Arms => 810, ExoPointsStation.Mode.Chest => 800,
                ExoPointsStation.Mode.Legs => 820, ExoPointsStation.Mode.Mind => 830, _ => -1
            };
            if (type < 0) return;
            var catalog = new List<ExosuitModule>();
            foreach (var module in GameManager.AvailableExosuitPerks.Values)
                if (module != null && (int)module.GetModuleType() == type) catalog.Add(module);
            catalog.Sort((a, b) => a.unlockAtLevel != b.unlockAtLevel ?
                a.unlockAtLevel.CompareTo(b.unlockAtLevel) : ((int)a.GetPerkType()).CompareTo((int)b.GetPerkType()));
            if (catalog.Count == 0) return;
            bool sameList = view.Items != null && station.availItems.Pointer == view.Items.Pointer;
            bool changed = !sameList || view.Items.Count != catalog.Count;
            if (!changed)
                for (int i = 0; i < catalog.Count; i++)
                    if (view.Items[i].Pointer != catalog[i].Pointer) { changed = true; break; }
            if (!changed) return;
            if (!sameList)
            {
                view.OriginalItems = station.availItems;
                view.Displayed = null;
            }
            view.Items = new ModuleList();
            foreach (var module in catalog) view.Items.Add(module);
            station.availItems = view.Items;
            station.numPages = Math.Max(1, (catalog.Count + station.maxPropertyItems - 1) / station.maxPropertyItems);
            station.currentPage = Math.Clamp(station.currentPage, 0, station.numPages - 1);
            // Commit the binding only after native initialization succeeds. If it throws
            // while the player/UI is being created, Update retries the same catalogue.
            view.NativeButtonsPending = true;
        }

        private static void AfterShow(ExoPointsStation __instance, int __0, bool __1)
        {
            if (_instance == null || !_instance.HooksEnabled || !__instance) return;
            var view = _instance.GetView(__instance);
            try
            {
                var list = __instance.availItems;
                int index = __instance.startingIdx + __0;
                var module = __1 && list != null && index >= 0 && index < list.Count
                    ? list[index] : __instance.selectedModule;
                view.Displayed = module;
                bool locked = module != null && !ExoDetails.IsUnlocked(module);
                view.NativePreviewPending = module != null && (locked || module.level >= 5);
                ApplyNativePreview(view);
                _instance._nextSample = 0;
            }
            catch (Exception error) when (_instance._readiness.Retry(error, "EXO native preview")) { view.NativePreviewPending = true; }
        }

        private static void ApplyNativePreview(View view)
        {
            if (!view.NativePreviewPending) return;
            var station = view.Station;
            var module = view.Displayed;
            if (module == null) { view.NativePreviewPending = false; return; }
            if (module.level < 5 && ExoDetails.IsUnlocked(module)) { view.NativePreviewPending = false; return; }
            if (!station || !station.statsText || !station.statsText.isActiveAndEnabled) return;
            // Native preview always adds a rank. Our full catalogue also contains rank 5;
            // show its current values instead of inventing a sixth rank. Locked rank 0
            // still previews rank 1 without changing purchase state or the profile.
            if (station.statsCoroutine != null)
            {
                station.StopCoroutine(station.statsCoroutine);
                station.statsCoroutine = null;
            }
            string description = module.GetDisplayName() + "\n\n" + module.GetStatsText(module.level < 5);
            station.SetStatsText(description, station.costLabelText ? station.costLabelText.text : "");
            view.NativePreviewPending = false;
        }

        private static void AfterSelect(ExoPointsStation __instance)
        {
            if (_instance == null || !_instance.HooksEnabled || !__instance) return;
            var module = __instance.selectedModule;
            if (module == null || ExoDetails.IsUnlocked(module)) return;
            // Native locked selection returns before updating its purchase cache; discard a stale one.
            __instance.cachedExosuitModule = null;
            if (__instance.fabricateButton) __instance.fabricateButton.gameObject.SetActive(false);
        }

        private static void AfterClear(ExoPointsStation __instance)
        {
            if (_instance == null || !_instance.HooksEnabled || !__instance) return;
            if (_instance._views.TryGetValue(__instance.GetInstanceID(), out var view))
            {
                view.Displayed = null; view.NativePreviewPending = false;
                view.Panel?.Dispose(); view.Panel = null;
            }
        }

        private static bool BeforeBuy(ExoPointsStation __instance)
        {
            if (_instance == null || !_instance.HooksEnabled) return true;
            try
            {
                var module = __instance.cachedExosuitModule;
                return module != null && __instance.selectedModule != null && module.Pointer == __instance.selectedModule.Pointer &&
                    ExoDetails.IsUnlocked(module) && module.level >= 0 && module.level < 5 && __instance.CanAffordPerk(module);
            }
            catch (Exception error) when (_instance._readiness.Retry(error, "EXO purchase readiness")) { return false; }
        }

        private static bool BeforeEquip(ExoPointsStation __instance)
        {
            if (_instance == null || !_instance.HooksEnabled) return true;
            try
            {
                var module = __instance.cachedExosuitModule;
                return module != null && __instance.selectedModule != null && module.Pointer == __instance.selectedModule.Pointer &&
                    ExoDetails.IsUnlocked(module) && module.level > 0;
            }
            catch (Exception error) when (_instance._readiness.Retry(error, "EXO equip readiness")) { return false; }
        }

        public void LateUpdate()
        {
            var player = AvatarPlayer.LocalAvatar;
            int playerLevel = -1;
            try { if (player) playerLevel = player.PlayerMetaLevel.Value; }
            catch (Exception error) when (_readiness.Retry(error, "EXO player level")) { }
            foreach (var view in _views.Values)
            {
                view.Panel?.LateUpdate();
                var station = view.Station;
                bool visible = station && station.isActiveAndEnabled && station.visible &&
                    (int)station.state >= 1 && (int)station.state <= 4 && Enabled;
                try { foreach (var label in view.UnlockLabels.Values) label.LateUpdate(visible, playerLevel); }
                catch (Exception error) when (_readiness.Retry(error, "EXO unlock placement")) { }
            }
        }
        public void Reset()
        {
            Exception pending = null;
            var restored = new List<int>();
            _restoring = true;
            try
            {
                foreach (var pair in _views)
                {
                    var view = pair.Value;
                    try
                    {
                        view.Panel?.Dispose(); view.Panel = null;
                        foreach (var label in view.UnlockLabels.Values) label.Dispose();
                        view.UnlockLabels.Clear();
                        var station = view.Station;
                        if (!PanelReadiness.Alive(station)) { restored.Add(pair.Key); continue; }
                        if (station.availItems != null && view.Items != null && station.availItems.Pointer == view.Items.Pointer &&
                            view.OriginalItems != null) station.availItems = view.OriginalItems;
                        // Selection and hover are independent. Restore the actual selected
                        // module, including a locked selection after hovering an unlocked one.
                        if (station.selectedModule != null && (!ExoDetails.IsUnlocked(station.selectedModule) ||
                            (station.availItems != null && !station.availItems.Contains(station.selectedModule))))
                            station.ClearSelectedModule();
                        if (station.availItems != null && station.itemButtons != null && station.maxPropertyItems > 0)
                        {
                            station.numPages = Math.Max(1, (station.availItems.Count + station.maxPropertyItems - 1) / station.maxPropertyItems);
                            station.currentPage = Math.Clamp(station.currentPage, 0, station.numPages - 1);
                            station.UpdateItemButtons();
                        }
                        restored.Add(pair.Key);
                    }
                    catch (Exception error) when (_readiness.Retry(error, "EXO native cleanup")) { pending ??= error; }
                }
            }
            finally
            {
                foreach (int id in restored) _views.Remove(id);
                _stations = Array.Empty<ExoPointsStation>(); _nextSample = _nextSearch = 0; _restoring = false;
            }
            // Keep failed owners and their original list until the core retries cleanup.
            if (pending != null) throw pending;
        }
        public void Stop() { try { Reset(); } finally { _patches?.UnpatchSelf(); _instance = null; } }
    }
}
