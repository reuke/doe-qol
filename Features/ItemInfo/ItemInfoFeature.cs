using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppTMPro;
using DoeQol.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.Features.ItemInfo
{
    public sealed class ItemInfoFeature : IFeature
    {
        private Fabricator[] _fabricators = Array.Empty<Fabricator>();
        private AvatarCustomizer[] _equipment = Array.Empty<AvatarCustomizer>();
        private readonly Dictionary<int, InfoPanel> _panels = new();
        private readonly HashSet<int> _seen = new();
        private readonly List<int> _removed = new();
        private float _nextSample, _nextSearch;
        private readonly PanelReadiness _readiness = new();
        public string Name => "ItemInfo";
        public bool Enabled => ModSettings.Current.ItemInfo || ModSettings.Current.ExoInfo;
        public void Update()
        {
            if (Time.unscaledTime < _nextSample) return;
            _nextSample = Time.unscaledTime + 0.2f;
            if (Time.unscaledTime >= _nextSearch)
            {
                _nextSearch = Time.unscaledTime + 2;
                _fabricators = Object.FindObjectsOfType<Fabricator>(true);
                _equipment = Object.FindObjectsOfType<AvatarCustomizer>(true);
            }
            _seen.Clear();
            foreach (var fab in _fabricators)
            {
                int id = 0;
                try
                {
                    if (!fab || !ModSettings.Current.ItemInfo || !fab.isActiveAndEnabled || !fab.visible || !fab.statsText) continue;
                    id = fab.GetInstanceID();
                    if (!InfoPanel.TextVisible(fab.statsText))
                    {
                        if (_panels.TryGetValue(id, out var panel)) { panel.Hide(); _seen.Add(id); }
                        continue;
                    }
                    BaseModule module = fab.selectedModule;
                    if (fab.itemButtons != null)
                        foreach (var button in fab.itemButtons)
                            if (button && button.isActiveAndEnabled && button.isHovering) { module = button.module; break; }
                    var weapon = module?.TryCast<WeaponModule>();
                    var ring = module?.TryCast<EquippableModule>();
                    var vendor = fab.TryCast<WeaponVendor>();
                    if (weapon == null && ring == null && module?.GetModuleType() != BaseModule.ModuleType.ResurrectPotion)
                    {
                        if (_panels.Remove(id, out var old)) old.Dispose();
                        continue;
                    }
                    if (vendor)
                    {
                        // WeaponVendor inherits Fabricator, but its rotating stats/comparison block
                        // has its own layout. Only show details for the weapon being described.
                        if (!vendor.visible || weapon == null) continue;
                        var frame = vendor.statsText.transform.parent;
                        var statsPivot = frame ? frame.parent : null;
                        if (!statsPivot) continue;
                        // _item_stats_pivot contains the main frame and the animated comparison.
                        // Active child colliders extend the right edge when comparison is shown.
                        Show(id, frame, vendor.statsText, statsPivot, weapon, false,
                            () => vendor && vendor.isActiveAndEnabled && vendor.visible && ModSettings.Current.ItemInfo);
                        continue;
                    }
                    Show(id, fab.statsText.transform.parent, fab.statsText, fab.propertiesParent, module, true,
                        () => fab && fab.isActiveAndEnabled && fab.visible && ModSettings.Current.ItemInfo);
                }
                catch (Exception error) when (_readiness.Retry(error, "Fabricator item panel")) { Suspend(id); }
            }
            foreach (var equipment in _equipment)
            {
                int id = 0;
                try
                {
                    // The cosmetic/consumable merchant also derives from an interface we scan.
                    // It is deliberately excluded, regardless of the selected module's type.
                    if (equipment && equipment.TryCast<CosmeticVendorCustomizer>() != null) continue;
                    if (!equipment || !equipment.visible || !equipment.isActiveAndEnabled || !equipment.statsText) continue;
                    id = equipment.GetInstanceID();
                    if (!InfoPanel.TextVisible(equipment.statsText))
                    {
                        // Preserve an existing detail across the native hover-exit text gap, but
                        // never query/create item UI for an uninitialized or hidden stats panel.
                        if (_panels.TryGetValue(id, out var panel)) { panel.Hide(); _seen.Add(id); }
                        continue;
                    }
                    BaseModule module = null;
                    // The displayed hover target takes precedence over the currently equipped slot.
                    if (equipment.itemButtons != null)
                        foreach (var button in equipment.itemButtons)
                            if (button && button.isActiveAndEnabled && button.isHovering) { module = button.module; break; }
                    var avatar = AvatarPlayer.LocalAvatar;
                    // GetCurrentModule's native fallback dereferences LocalAvatar.FullBody.
                    // The main-menu customizer can be visible before either exists.
                    if (module == null && avatar && avatar.FullBody) module = equipment.GetCurrentModule();
                    bool exo = module?.TryCast<ExosuitModule>() != null;
                    // Equipment shares one rotating stats panel for weapons, rings and EXO.
                    Show(id, equipment.itemStatsPanel, equipment.statsText,
                        null, module, false,
                        () => equipment && equipment.isActiveAndEnabled && equipment.visible &&
                            (exo ? ModSettings.Current.ExoInfo : ModSettings.Current.ItemInfo));
                }
                catch (Exception error) when (_readiness.Retry(error, "Equipment item panel")) { Suspend(id); }
            }
            _removed.Clear();
            foreach (int id in _panels.Keys) if (!_seen.Contains(id)) _removed.Add(id);
            foreach (int id in _removed) { _panels[id].Dispose(); _panels.Remove(id); }
        }
        private void Show(int id, Transform frame, TMP_Text sourceText, Transform group, BaseModule module, bool left, Func<bool> visible)
        {
            var exo = module?.TryCast<ExosuitModule>();
            var document = exo != null ? (ModSettings.Current.ExoInfo ? ExoInfo.ExoDetails.Describe(exo) : null) :
                (ModSettings.Current.ItemInfo ? ItemDescriptions.Describe(module) : null);
            if (document == null) return;
            if (!_panels.TryGetValue(id, out var panel) || !panel.IsAlive)
            {
                panel?.Dispose();
                panel = InfoPanel.CreateDescription();
                if (panel == null) return;
                _panels[id] = panel;
            }
            panel.SourceText = sourceText;
            panel.VisibleWhen = visible;
            _seen.Add(id);
            // Native hover-exit briefly clears stats before restoring the selected item.
            // Keep this document/detail while the item is unchanged; SourceText still hides
            // it immediately during the gap instead of rebuilding the view.
            if (!panel.PlaceBeside(frame, group, left, left ? 35 : 0)) return;
            panel.SetDocument(document);
        }
        private void Suspend(int id)
        {
            if (!_panels.TryGetValue(id, out var panel)) return;
            panel.Hide();
            _seen.Add(id); // Retry this owner without losing its detail or other panels.
        }
        public void LateUpdate() { foreach (var panel in _panels.Values) panel.LateUpdate(); }
        public void Reset()
        {
            foreach (var panel in _panels.Values) panel.Dispose();
            _panels.Clear();
            _fabricators = Array.Empty<Fabricator>();
            _equipment = Array.Empty<AvatarCustomizer>();
            _nextSample = _nextSearch = 0;
        }
    }
}
