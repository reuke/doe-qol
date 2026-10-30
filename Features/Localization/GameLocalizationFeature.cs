using HarmonyLib;
using System;
using Il2Cpp;
using Il2CppTMPro;
using System.Collections.Generic;
using DoeQol.Content;
using DoeQol.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.Features.Localization
{
    public sealed class GameLocalizationFeature : IFeature
    {
        private HarmonyLib.Harmony _patches;
        private static GameLocalizationFeature _instance;
        private readonly List<(TMP_FontAsset Font, TMP_FontAsset Fallback, bool Created)> _fallbacks = new();
        private static bool _refreshNeeded;
        private static float _nextRefresh;
        private static readonly PanelReadiness Readiness = new();
        private RussianNameGrammar _grammar;
        private TMP_FontAsset _uiFont;
        public string Name => "RussianText";
        public bool Enabled => ModSettings.Current.Russian;

        public void Start()
        {
            _instance = this;
            _grammar = new RussianNameGrammar();
            _patches = new HarmonyLib.Harmony("DOE-QOL.RussianText");
            _patches.Patch(AccessTools.Method(typeof(LocalizationManager), nameof(LocalizationManager.GetLocalizedText)),
                postfix: new HarmonyMethod(typeof(GameLocalizationFeature), nameof(Translate)));
            _patches.Patch(AccessTools.Method(typeof(LocalizationManager), nameof(LocalizationManager.ShouldLocalizeFont)),
                postfix: new HarmonyMethod(typeof(GameLocalizationFeature), nameof(AddCyrillicFallback)));
            _patches.Patch(AccessTools.Method(typeof(LocalizedTextMesh), "OnEnable"),
                postfix: new HarmonyMethod(typeof(GameLocalizationFeature), nameof(RefreshEnabledLabel)));
            _patches.Patch(AccessTools.Method(typeof(LocalizedTextMeshUI), "OnEnable"),
                postfix: new HarmonyMethod(typeof(GameLocalizationFeature), nameof(RefreshEnabledUiLabel)));
            _patches.Patch(AccessTools.Method(typeof(UIQuickSettings), "ShowUI"),
                postfix: new HarmonyMethod(typeof(GameLocalizationFeature), nameof(RefreshMenu)));
            _patches.Patch(AccessTools.Method(typeof(GameManager), nameof(GameManager.LoadNameGenerators)),
                prefix: new HarmonyMethod(typeof(GameLocalizationFeature), nameof(BeforeLoadNames)),
                postfix: new HarmonyMethod(typeof(GameLocalizationFeature), nameof(AfterLoadNames)));
            _grammar.Install();
            RequestRefresh();
        }

        private static void BeforeLoadNames() => _instance?._grammar?.Restore();
        private static void AfterLoadNames()
        {
            if (_instance == null || !ModSettings.Current.Russian) return;
            _instance._grammar.Install();
            RequestRefresh();
        }

        private static void RefreshEnabledLabel(LocalizedTextMesh __instance)
        {
            if (ModSettings.Current.Russian) RefreshLabel(__instance);
        }

        private static void RefreshEnabledUiLabel(LocalizedTextMeshUI __instance)
        {
            if (ModSettings.Current.Russian) RefreshLabel(__instance);
        }

        private static void RefreshMenu(UIQuickSettings __instance)
        {
            // ShowUI also initializes controls. Restore keyed labels after that native work,
            // including persistent objects reused across lobby/mission transitions.
            foreach (var label in __instance.GetComponentsInChildren<LocalizedTextMesh>(true))
                RefreshEnabledLabel(label);
            foreach (var label in __instance.GetComponentsInChildren<LocalizedTextMeshUI>(true))
                RefreshEnabledUiLabel(label);
        }

        private static void AddCyrillicFallback(TMP_FontAsset __0, TMP_FontAsset __1, bool __result)
        {
            if (_instance == null || !ModSettings.Current.Russian) return;
            try
            {
                var font = __result && __1 ? __1 : __0;
                var nativeGlyphs = NativeCyrillicGlyphs.Get(font);
                if (NativeCyrillicGlyphs.NeedsRetry(font)) _refreshNeeded = true;
                if (nativeGlyphs) _instance.AddFallback(font, nativeGlyphs, true);
                var fallback = UiFonts.Get();
                // A borrowed default is only a temporary font for our panels, not a new
                // native fallback. Update requests a refresh once our actual asset is ready.
                if (!font || !UiFonts.Owns(fallback) || font == fallback ||
                    (fallback.fallbackFontAssetTable != null && fallback.fallbackFontAssetTable.Contains(font))) return;
                _instance.AddFallback(font, fallback, false);
            }
            catch (Exception error)
            {
                // This postfix also runs directly from native Awake/OnEnable/language events,
                // outside MainMod's feature exception boundary. Never unwind their localizer.
                try
                {
                    if (PanelReadiness.IsTemporary(error))
                    {
                        _refreshNeeded = true;
                        Readiness.Retry(error, "Cyrillic fallback attachment");
                    }
                    else MelonLoader.MelonLogger.Error("Cyrillic fallback attachment failed: " + error);
                }
                catch { /* Keep native localization running even if its logger is unavailable. */ }
            }
        }

        private void AddFallback(TMP_FontAsset font, TMP_FontAsset fallback, bool first)
        {
            bool created = font.fallbackFontAssetTable == null;
            if (created) font.fallbackFontAssetTable = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
            if (font.fallbackFontAssetTable.Contains(fallback)) return;
            if (first) font.fallbackFontAssetTable.Insert(0, fallback);
            else font.fallbackFontAssetTable.Add(fallback);
            // A previous layout may have cached the same codepoint from the regular fallback.
            try { font.ReadFontAssetDefinition(); }
            catch
            {
                font.fallbackFontAssetTable.Remove(fallback);
                if (created && font.fallbackFontAssetTable.Count == 0) font.fallbackFontAssetTable = null;
                throw;
            }
            _fallbacks.Add((font, fallback, created));
            FallbackTextRefresh.Request(font);
        }

        private static void Translate(string __0, ref string __result)
        {
            if (!ModSettings.Current.Russian) return;
            // Native lookup trims asset keys too; some menu prefabs contain trailing spaces.
            string translated = TextCatalog.GameTranslation(__0?.Trim());
            if (translated != null) __result = translated;
        }

        public void Update()
        {
            _grammar?.Install();
            var font = UiFonts.Get();
            if (UiFonts.Owns(font) && (!PanelReadiness.Alive(_uiFont) || _uiFont.Pointer != font.Pointer))
            {
                _uiFont = font;
                RequestRefresh();
            }
        }

        internal static void RequestRefresh() { _refreshNeeded = true; _nextRefresh = 0; }

        // The core drains this request even after Russian is switched off. A temporarily
        // unready owner must not leave restoration half-finished or disable every overlay.
        internal static void RefreshPending()
        {
            if (!_refreshNeeded || Time.unscaledTime < _nextRefresh) return;
            _refreshNeeded = false;
            _nextRefresh = Time.unscaledTime + 1;
            try { RefreshLabels(); }
            catch (Exception error) when (Readiness.Retry(error, "Language refresh")) { _refreshNeeded = true; }
            catch (Exception error)
            {
                _refreshNeeded = false;
                MelonLoader.MelonLogger.Error("Language UI refresh failed: " + error);
            }
        }

        private static void RefreshLabel(LocalizedTextMesh label)
        {
            if (!label) return;
            label.localized = false;
            // Awake captures defaultFont only after TMP has initialized. Never call the
            // native localizer before that: a null defaultFont replaces the baked face.
            // Inactive labels keep the invalidated cache and refresh in native OnEnable.
            if (!label.isActiveAndEnabled) return;
            if (!label.defaultFont) { _refreshNeeded = true; return; }
            try { label.LocalizeText(); }
            catch (Exception error) when (Readiness.Retry(error, "Localized label")) { _refreshNeeded = true; }
        }

        private static void RefreshLabel(LocalizedTextMeshUI label)
        {
            if (!label) return;
            label.localized = false;
            if (!label.isActiveAndEnabled) return;
            if (!label.defaultFont) { _refreshNeeded = true; return; }
            try { label.LocalizeText(); }
            catch (Exception error) when (Readiness.Retry(error, "Localized UI label")) { _refreshNeeded = true; }
        }

        private static void RefreshLabels()
        {
            foreach (var scanner in Object.FindObjectsOfType<DungeonScanner>(true))
            {
                if (!scanner || !scanner.isActiveAndEnabled) continue;
                try
                {
                    if (!GameManager.nameGenerator || scanner.dungeonData == null || scanner.missions == null)
                    { _refreshNeeded = true; continue; }
                    // Native language handler re-joins saved word IDs and repaints selectors.
                    // It does not generate seeds, dungeon layouts or send scanner RPCs.
                    scanner.OnLanguageChanged(LocalizationManager.CurrentLanguage, "");
                }
                catch (Exception error) when (Readiness.Retry(error, "Dungeon names language")) { _refreshNeeded = true; }
            }
            try
            {
                var dungeon = GameManager.CurrentDungeon;
                if (dungeon != null && dungeon.nameIDs != null && dungeon.nameIDs.Count > 0)
                {
                    if (!GameManager.nameGenerator) _refreshNeeded = true;
                    else dungeon.name = GameManager.nameGenerator.Generate(dungeon.nameIDs, dungeon.sceneName,
                        dungeon.GetDungeonRealm(), dungeon.gameMode);
                }
            }
            catch (Exception error) when (Readiness.Retry(error, "Current dungeon name language")) { _refreshNeeded = true; }
            // Also refresh unkeyed labels' fonts: native LocalizeText leaves their dynamic
            // contents alone. Owner formatters below then restore the selected context.
            foreach (var label in Object.FindObjectsOfType<LocalizedTextMesh>(true)) RefreshLabel(label);
            foreach (var label in Object.FindObjectsOfType<LocalizedTextMeshUI>(true)) RefreshLabel(label);
            // Wrist descriptions cache the held prop, not the language. Invalidate hidden
            // owners too; native UpdateVisibility rebuilds the text when inspection is ready.
            // Without a cached weapon, this flag can briefly show an empty frame.
            foreach (var owner in Object.FindObjectsOfType<UIWeaponStats>(true))
            {
                try
                {
                    if (owner && owner.lastModule != null) owner.updateText = true;
                }
                catch (Exception error) when (Readiness.Retry(error, "Wrist description language")) { _refreshNeeded = true; }
            }
            foreach (var owner in Object.FindObjectsOfType<InventoryChest>(true))
            {
                if (!owner || !owner.isActiveAndEnabled || owner.isPreSceneLoad) continue;
                try
                {
                    if (owner.counts == null || owner.slotButtons == null)
                    {
                        if (owner.uiRoot && owner.uiRoot.activeInHierarchy) _refreshNeeded = true;
                        continue;
                    }
                    // Native handler repaints labels, item names, counts and paging only.
                    // It does not load/save the stash, transfer items or change ownership.
                    owner.OnLanguageChanged(LocalizationManager.CurrentLanguage, "");
                }
                catch (Exception error) when (Readiness.Retry(error, "Inventory chest language")) { _refreshNeeded = true; }
            }
            foreach (var owner in Object.FindObjectsOfType<TradingTable>(true))
            {
                if (!owner || !owner.isActiveAndEnabled || owner.isPreSceneLoad) continue;
                try
                {
                    if (owner.titleKey == null)
                    {
                        if (owner.uiRoot && owner.uiRoot.activeInHierarchy) _refreshNeeded = true;
                        continue;
                    }
                    // Reapply captions and invalidate native presentation. The table itself
                    // refreshes the current offer/screen without resubmitting any trade.
                    owner.OnLanguageChanged(LocalizationManager.CurrentLanguage, "");
                }
                catch (Exception error) when (Readiness.Retry(error, "Trading table language")) { _refreshNeeded = true; }
            }
            foreach (var owner in Object.FindObjectsOfType<Fabricator>(true))
            {
                if (!owner) continue;
                try
                {
                    // These native caches are populated in Awake/OnLanguageChanged. Calling
                    // that handler would re-open the station (and can rebuild a vendor).
                    owner.costFormatStr = LocalizationManager.GetLocalizedText("ui.fabricator.cost", "");
                    owner.salvageFormatStr = LocalizationManager.GetLocalizedText("ui.fabricator.salvage", "");
                    owner.goldCountFormatStr = LocalizationManager.GetLocalizedText("ui.fabricator.gold", "");
                    owner.soulCountFormatStr = LocalizationManager.GetLocalizedText("ui.fabricator.souls", "");
                    owner.perkInfoTitleFormatStr = LocalizationManager.GetLocalizedText("ui.fabricator.perkinfo.header", "");
                    if (!owner.isActiveAndEnabled) continue;
                    if (owner.itemButtons == null || owner.player == null)
                    { if (owner.visible) _refreshNeeded = true; continue; }
                    if (owner.goldCountText && owner.goldCountText.isActiveAndEnabled) owner.UpdateCoinsText();
                    if (owner.soulCountText && owner.soulCountText.isActiveAndEnabled) owner.UpdateSoulsText();
                    if (!owner.visible) continue;
                    if (owner.availItems == null) { _refreshNeeded = true; continue; }
                    string title = owner.mode == Fabricator.Mode.Consumables ? "ui.fabricator.potions.header" :
                        owner.mode == Fabricator.Mode.Gear ? "ui.fabricator.weapons.header" : null;
                    if (title != null && owner.propertyHeaderText && owner.propertyHeaderText.isActiveAndEnabled)
                        owner.propertyHeaderText.text = LocalizationManager.GetLocalizedText(title, "");
                    owner.UpdatePagingText();
                    int index = owner.selectedModule == null ? -1 : owner.availItems.IndexOf(owner.selectedModule) - owner.startingIdx;
                    if (owner.itemButtons != null)
                        foreach (var button in owner.itemButtons)
                            if (button && button.isActiveAndEnabled && button.isHovering) { index = button.moduleIdx; break; }
                    if (index >= 0 && (!owner.statsText || !owner.statsText.isActiveAndEnabled)) _refreshNeeded = true;
                    if (owner.statsText && owner.statsText.isActiveAndEnabled && index >= 0 &&
                        owner.startingIdx + index < owner.availItems.Count) owner.EV_ShowModuleInfo(index, true);
                }
                catch (Exception error) when (Readiness.Retry(error, "Fabricator language")) { _refreshNeeded = true; }
            }
            foreach (var owner in Object.FindObjectsOfType<AvatarCustomizer>(true))
            {
                if (!owner || !owner.isActiveAndEnabled || !owner.visible) continue;
                try
                {
                    var avatar = AvatarPlayer.LocalAvatar;
                    if (!avatar || !avatar.FullBody || owner.availItems == null)
                    { _refreshNeeded = true; continue; }
                    owner.UpdateSortButtons(owner.selectedItemType);
                    if (!owner.statsText || !owner.statsText.isActiveAndEnabled)
                    {
                        if ((owner.itemStatsPanel && owner.itemStatsPanel.gameObject.activeInHierarchy) || owner.statsCoroutine != null)
                            _refreshNeeded = true;
                        continue;
                    }
                    // This native handler only repaints current stats/title/paging. It does
                    // not select, equip, save a profile or rebuild the available item list.
                    owner.OnLanguageChanged(LocalizationManager.CurrentLanguage, "");
                    var current = owner.GetCurrentModule();
                    int index = current == null ? -1 : owner.availItems.IndexOf(current) - owner.startingIdx;
                    if (owner.itemButtons != null)
                        foreach (var button in owner.itemButtons)
                            if (button && button.isActiveAndEnabled && button.isHovering) { index = button.moduleIdx; break; }
                    if (index >= 0 && owner.startingIdx + index < owner.availItems.Count) owner.EV_ShowModuleInfo(index, true);
                }
                catch (Exception error) when (Readiness.Retry(error, "Equipment language")) { _refreshNeeded = true; }
            }
            foreach (var station in Object.FindObjectsOfType<ExoPointsStation>(true))
            {
                if (!station || !station.isActiveAndEnabled || !station.visible) continue;
                try
                {
                    if (station.itemButtons == null || !AvatarPlayer.LocalAvatar) { _refreshNeeded = true; continue; }
                    if ((station.exoPointsOwned && station.exoPointsOwned.isActiveAndEnabled) ||
                        (station.walkupExoPointsOwned && station.walkupExoPointsOwned.isActiveAndEnabled))
                        station.UpdateExopointsTotal();
                    if (station.state == ExoPointsStation.State.Completed && station.cachedExosuitModule != null)
                    { station.SetCompletionTitle(); station.SetCompletedText(); }
                    bool browsing = (int)station.state >= 1 && (int)station.state <= 4;
                    if (station.availItems == null) { if (browsing) _refreshNeeded = true; continue; }
                    if (!station.statsText || !station.statsText.isActiveAndEnabled)
                    {
                        if (browsing && (station.selectedModule != null || station.statsCoroutine != null)) _refreshNeeded = true;
                        continue;
                    }
                    string title = (int)station.state switch
                    { 1 => "ui.exopoints.arms", 2 => "ui.exopoints.chest", 3 => "ui.exopoints.legs", 4 => "ui.exopoints.mind", _ => null };
                    if (title != null && station.propertyHeaderText && station.propertyHeaderText.isActiveAndEnabled)
                        station.propertyHeaderText.text = LocalizationManager.GetLocalizedText(title, "");
                    station.UpdatePagingText();
                    var module = station.selectedModule;
                    int index = module == null ? -1 : station.availItems.IndexOf(module) - station.startingIdx;
                    foreach (var button in station.itemButtons)
                        if (button && button.isActiveAndEnabled && button.isHovering) { index = button.moduleIdx; break; }
                    if (index >= 0 && station.startingIdx + index < station.availItems.Count)
                        station.EV_ShowModuleInfo(index, true);
                    if (station.selectedModule != null) station.SetFabricateButtonText(station.selectedModule.level == 0);
                }
                catch (Exception error) when (Readiness.Retry(error, "EXO language")) { _refreshNeeded = true; }
            }
            foreach (var device in Object.FindObjectsOfType<CryptDialingDevice>(true))
            {
                if (!device || !device.isActiveAndEnabled || !device.visible) continue;
                try { device.RefreshTitle(); if (!CryptPreview.RefreshName(device)) _refreshNeeded = true; }
                catch (Exception error) when (Readiness.Retry(error, "Crypt language")) { _refreshNeeded = true; }
            }
        }
        public void LateUpdate() { }
        public void Reset() => RequestRefresh();
        public void Stop()
        {
            _grammar?.Restore();
            _grammar = null;
            _patches?.UnpatchSelf();
            _instance = null;
            _uiFont = null;
            // The game's selected language may have changed while our RU override was active.
            // Re-read it now; a snapshot taken when RU was enabled is not the restoration target.
            if (GameManager.Instance && (int)LocalizationManager.CurrentLanguage >= 0)
                GameManager.LoadNameGenerators(LocalizationManager.CurrentLanguage);
            // Reverse insertion order also restores a previously null fallback list.
            for (int i = _fallbacks.Count - 1; i >= 0; i--)
            {
                var item = _fallbacks[i];
                if (!PanelReadiness.Alive(item.Font)) { _fallbacks.RemoveAt(i); continue; }
                if (item.Font.fallbackFontAssetTable != null)
                {
                    item.Font.fallbackFontAssetTable.Remove(item.Fallback);
                    if (item.Created && item.Font.fallbackFontAssetTable.Count == 0) item.Font.fallbackFontAssetTable = null;
                }
                item.Font.ReadFontAssetDefinition();
                FallbackTextRefresh.Request(item.Font);
                _fallbacks.RemoveAt(i);
            }
            RequestRefresh();
        }
    }
}
