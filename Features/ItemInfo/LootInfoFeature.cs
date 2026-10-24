using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppPhoton.Pun;
using DoeQol.UI;
using DoeQol.Content;
using UnityEngine;

namespace DoeQol.Features.ItemInfo
{
    public sealed class LootInfoFeature : IFeature
    {
        private readonly Dictionary<int, InfoPanel> _panels = new();
        private readonly HashSet<int> _seen = new();
        private readonly List<int> _removed = new();
        private ScannerConsole[] _consoles = Array.Empty<ScannerConsole>();
        private DungeonScanner _scanner;
        private DungeonScanner.Dungeon _dungeon;
        private LootSelection.Scope _scope;
        private int _difficulty = -1, _meta;
        private int _revision = -1;
        private bool _hostPreview;
        private string _selectionStatus;
        private float _nextSample, _nextSearch;
        private readonly PanelReadiness _readiness = new();
        private readonly Dictionary<int, string> _status = new();
        public string Name => "LootInfo";
        public bool Enabled => ModSettings.Current.LootInfo;

        public void Update()
        {
            if (Time.unscaledTime < _nextSample) return;
            _nextSample = Time.unscaledTime + 0.2f;
            var scanner = DungeonScanner.Instance;
            var player = AvatarPlayer.LocalAvatar;
            if (!scanner || !scanner.isActiveAndEnabled || !player) { Reset(); return; }
            if (_scanner != scanner) Reset();
            if (_scanner != scanner || Time.unscaledTime >= _nextSearch)
            {
                _scanner = scanner;
                _consoles = scanner.GetComponentsInChildren<ScannerConsole>(true);
                _nextSearch = Time.unscaledTime + 2;
            }
            _meta = player.PlayerMetaLevel.Value;
            _hostPreview = CanPreview(scanner);
            // Preserve the original host preview: the active difficulty row is already
            // authoritative before Launch. The network mission snapshot is for later
            // states and guests, not a prerequisite for editing the host's difficulty.
            bool readable = LootSelection.TryRead(scanner, out _dungeon, out _difficulty, out _scope, out string reason);
            _revision = LootSelection.Revision;
            if (_hostPreview)
            {
                _difficulty = (int)GameManager.DifficultyTier;
                // Missing mission data must not block the active row, but known
                // Sandbox/tutorial/crypt missions and fixed-tier mismatches still do.
                readable = _difficulty >= 0 && _difficulty <= 6 && (_dungeon == null || readable);
            }
            if (_meta < 1 || !readable)
            {
                _dungeon = null;
                HidePanels();
                ReportSelection(FormattableString.Invariant($"waiting: {(_meta < 1 ? "player level not ready" : reason)}; host={PhotonNetwork.IsMasterClient}; launch={scanner.launchState}; meta={_meta}; rawDifficulty={_difficulty}; evidence={LootSelection.Evidence}"));
                return;
            }
            ReportSelection(_hostPreview ? FormattableString.Invariant($"host difficulty preview; difficulty={_difficulty + 1}") :
                FormattableString.Invariant($"mission={_dungeon.seed}; difficulty={_difficulty + 1}; evidence={LootSelection.Evidence}"));
            int baseline = LootRules.BaseTier(_meta);
            int tier = LootRules.OrdinaryLoot(baseline, _difficulty);
            string text = LootRules.TierText(tier) + "\n" +
                TextCatalog.Format("loot.context", _meta, _difficulty + 1) + "\n" +
                TextCatalog.Format("loot.bonus", baseline + 1, tier - baseline) + "\n" +
                TextCatalog.Ui("loot.notes");
            _seen.Clear();
            foreach (var console in _consoles)
            {
                int id = 0;
                try
                {
                    if (!CanShow(console)) continue;
                    id = console.GetInstanceID();
                    // Always measure the full Launch row, even while it is hidden.
                    // Locked puts its display-only copies at the same position, so
                    // measuring that row would move and shrink the overlay.
                    var launch = console.launchState;
                    if (!launch) { Report(console, "Launch layout not ready"); continue; }
                    DifficultyButton face = null;
                    DifficultyButton selected = null;
                    int selectedCount = 0;
                    bool matches = false;
                    foreach (var button in launch.GetComponentsInChildren<DifficultyButton>(true))
                    {
                        if (!button || button.showSelectedOnly) continue;
                        if (_hostPreview && !button.isActiveAndEnabled) continue;
                        if (!face) face = button;
                        if (!button.IsSelected) continue;
                        selectedCount++;
                        selected = button;
                        matches = (int)button.difficulty == _difficulty;
                    }
                    if (!face || selectedCount != 1 || !matches)
                    { Report(console, "difficulty row not ready or not synchronized"); continue; }
                    if (_hostPreview && !PreviewVisible(scanner, console, selected, _difficulty)) continue;
                    var group = face.transform.parent;
                    // Button faces are rotated 90 degrees relative to DifficultySettings. Measuring
                    // in the container frame treated the 0.18 mm collider thickness as panel height.
                    var basis = face.transform;
                    if (!InfoPanel.TryBounds(basis, group, out var bounds, includeInactive: true))
                    { Report(console, FormattableString.Invariant($"cannot measure difficulty faces: {bounds.size}")); continue; }
                    if (!_panels.TryGetValue(id, out var panel) || !panel.IsAlive)
                    {
                        panel?.Dispose();
                        panel = InfoPanel.Create(550, 220, 20);
                        if (panel == null) continue;
                        _panels[id] = panel;
                    }
                    bool preview = _hostPreview;
                    int shownDifficulty = _difficulty;
                    panel.VisibleWhen = () => CanShow(console) && ModSettings.Current.LootInfo &&
                        (!preview || PreviewVisible(scanner, console, selected, shownDifficulty));
                    float height = Math.Max(bounds.size.y * 3, 0.20f);
                    var inward = Vector3.ProjectOnPlane(scanner.transform.position - console.transform.position, Vector3.up).normalized;
                    if (inward.sqrMagnitude < 0.5f) { Report(console, "table direction unavailable"); continue; }
                    var offset = bounds.center + Quaternion.Inverse(basis.rotation) *
                        (inward * (height * 0.5f + 0.06f) + Vector3.up * 0.10f);
                    var worldPosition = basis.position + basis.rotation * offset;
                    var anchor = console.transform;
                    var inverse = Quaternion.Inverse(anchor.rotation);
                    // Preserve the old world pose in the console's orientation, in metres.
                    // InverseTransformPoint would inherit its nonuniform (0.45, 0.1, 0.45) scale.
                    panel.Place(anchor, inverse * (worldPosition - anchor.position),
                        inverse * Quaternion.LookRotation(inward - Vector3.up, Vector3.up), new Vector2(bounds.size.x, height));
                    Report(console, FormattableString.Invariant($"showing; state={console.state}; difficulty={_difficulty + 1}"));
                    panel.SetText(text);
                    _seen.Add(id);
                }
                catch (Exception error) when (_readiness.Retry(error, "Dungeon loot panel"))
                {
                    if (_panels.TryGetValue(id, out var panel)) { panel.Hide(); _seen.Add(id); }
                }
            }
            _removed.Clear();
            foreach (int id in _panels.Keys) if (!_seen.Contains(id)) _removed.Add(id);
            foreach (int id in _removed) { _panels[id].Dispose(); _panels.Remove(id); }
        }
        private static bool CanShow(ScannerConsole console) => console && console.isActiveAndEnabled &&
            console.state is ScannerConsole.State.Select or ScannerConsole.State.Launch or
                ScannerConsole.State.Waiting or ScannerConsole.State.Locked;

        private static bool CanPreview(DungeonScanner scanner) => scanner && scanner == DungeonScanner.Instance &&
            scanner.isActiveAndEnabled && PhotonNetwork.IsMasterClient &&
            !scanner.regeneratingDungeonSeeds && !scanner.masterClientIsSwitching &&
            scanner.launchState == DungeonScanner.LaunchState.Undefined;

        private static bool PreviewVisible(DungeonScanner scanner, ScannerConsole console, DifficultyButton selected, int difficulty) =>
            CanPreview(scanner) && console && console.state == ScannerConsole.State.Launch &&
            console.launchState && console.launchState.activeInHierarchy && selected && selected.isActiveAndEnabled &&
            selected.IsSelected && (int)selected.difficulty == difficulty && (int)GameManager.DifficultyTier == difficulty;

        private void HidePanels() { foreach (var panel in _panels.Values) panel.Hide(); }

        private void ReportSelection(string state)
        {
            if (_selectionStatus == state) return;
            _selectionStatus = state;
            MelonLoader.MelonLogger.Msg("Dungeon loot: " + state);
        }

        private void Report(ScannerConsole console, string state)
        {
            int id = console.GetInstanceID();
            if (_status.TryGetValue(id, out var previous) && previous == state) return;
            _status[id] = state;
            MelonLoader.MelonLogger.Msg("Loot panel " + console.name + ": " + state);
        }

        public void LateUpdate()
        {
            if (_revision != LootSelection.Revision)
            {
                // SetData rebuilds Dungeon objects even when their seeds are unchanged.
                _nextSample = 0;
                HidePanels();
                return;
            }
            var player = AvatarPlayer.LocalAvatar;
            bool current = player && player.PlayerMetaLevel.Value == _meta &&
                (_dungeon != null ? LootSelection.IsCurrent(_scanner, _dungeon, _difficulty, _scope) : _hostPreview);
            if (!current ||
                _hostPreview && (!CanPreview(_scanner) || (int)GameManager.DifficultyTier != _difficulty))
            { HidePanels(); return; }
            foreach (var panel in _panels.Values) panel.LateUpdate();
        }
        public void Reset()
        {
            foreach (var panel in _panels.Values) panel.Dispose();
            _panels.Clear(); _seen.Clear(); _removed.Clear(); _status.Clear();
            _consoles = Array.Empty<ScannerConsole>(); _scanner = null;
            _dungeon = null; _scope = default; _difficulty = -1; _meta = 0; _selectionStatus = null;
            _hostPreview = false;
            _revision = -1;
            _nextSample = _nextSearch = 0;
        }
    }
}
