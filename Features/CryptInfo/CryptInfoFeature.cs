using System;
using System.Collections.Generic;
using System.Globalization;
using Il2Cpp;
using DoeQol.Content;
using DoeQol.Features.ItemInfo;
using DoeQol.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.Features.CryptInfo
{
    public sealed class CryptInfoFeature : IFeature
    {
        private readonly PanelReadiness _readiness = new();
        private readonly Dictionary<int, InfoPanel> _panels = new();
        private readonly HashSet<int> _seen = new();
        private readonly List<int> _removed = new();
        private CryptDialingDevice[] _devices = Array.Empty<CryptDialingDevice>();
        private float _nextSample, _nextSearch;
        public string Name => "CryptInfo";
        public bool Enabled => ModSettings.Current.CryptInfo;

        public void Update()
        {
            if (Time.unscaledTime < _nextSample) return;
            _nextSample = Time.unscaledTime + 0.2f;
            if (Time.unscaledTime >= _nextSearch)
            {
                _devices = Object.FindObjectsOfType<CryptDialingDevice>(true);
                _nextSearch = Time.unscaledTime + 2;
            }
            _seen.Clear();
            var player = AvatarPlayer.LocalAvatar;
            foreach (var device in _devices)
            {
                int id = 0;
                try
                {
                    if (!device || !player || !device.visible || !device.seedReady || device.cryptInvalid ||
                        !device.infoPanel || !device.infoPanel.ringTypeValue || !device.infoPanel.ringTypeValue.gameObject.activeInHierarchy ||
                        device.generatedDungeon == null || device.currentRunes == null || device.currentRunes.Count < 3 || device.currentRunes.Count > 7) continue;
                    if (!CryptPreview.IsCurrent(device)) continue;
                    id = device.GetInstanceID();
                    if (!_panels.TryGetValue(id, out var panel) || !panel.IsAlive)
                    {
                        panel?.Dispose();
                        panel = InfoPanel.CreateDescription();
                        if (panel == null) continue;
                        _panels[id] = panel;
                    }
                    var preview = CryptPreview.Find(device);
                    var document = new InfoDocument("crypt:" + device.generatedDungeon.seed.ToString(CultureInfo.InvariantCulture) + ":" +
                        player.PlayerMetaLevel.Value.ToString(CultureInfo.InvariantCulture), device.infoPanel.ringTypeValue.GetParsedText(),
                        TextCatalog.Ui(preview != null ? "crypt.scope" : "crypt.selectAgain"));
                    if (preview != null)
                    {
                        ItemDescriptions.AddRingPreview(document, preview.Primary);
                        if ((int)preview.Secondary > 0 && preview.Secondary != preview.Primary)
                            ItemDescriptions.AddRingPreview(document, preview.Secondary);
                    }
                    panel.SourceText = device.infoPanel.ringTypeValue;
                    int shownSeed = device.generatedDungeon.seed;
                    panel.VisibleWhen = () => ModSettings.Current.CryptInfo && device && device.visible &&
                        device.seedReady && !device.cryptInvalid && device.generatedDungeon != null &&
                        device.generatedDungeon.seed == shownSeed;
                    _seen.Add(id);
                    if (!panel.PlaceBeside(device.infoPanel.transform, null, false)) continue;
                    panel.SetDocument(document);
                }
                catch (Exception error) when (_readiness.Retry(error, "Crypt item panel"))
                {
                    if (_panels.TryGetValue(id, out var panel)) { panel.Hide(); _seen.Add(id); }
                }
            }
            _removed.Clear();
            foreach (int id in _panels.Keys) if (!_seen.Contains(id)) _removed.Add(id);
            foreach (int id in _removed) { _panels[id].Dispose(); _panels.Remove(id); }
        }
        public void LateUpdate() { foreach (var panel in _panels.Values) panel.LateUpdate(); }
        public void Reset()
        {
            foreach (var panel in _panels.Values) panel.Dispose();
            _panels.Clear(); _devices = Array.Empty<CryptDialingDevice>();
            _nextSample = _nextSearch = 0;
        }
    }
}
