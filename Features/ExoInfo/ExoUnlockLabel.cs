using System;
using System.Globalization;
using Il2Cpp;
using Il2CppTMPro;
using DoeQol.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.Features.ExoInfo
{
    internal sealed class ExoUnlockLabel : IDisposable
    {
        private readonly ModuleButton _button;
        private readonly Renderer _icon;
        private readonly GameObject _root;
        private readonly TextMeshProUGUI _text;
        private readonly Material _material;
        private int _unlockLevel, _renderedLevel = -1;
        private float _glyphHeight;
        public bool IsAlive => PanelReadiness.Alive(_root) && PanelReadiness.Alive(_text) &&
            PanelReadiness.Alive(_button) && PanelReadiness.Alive(_icon) && PanelReadiness.Alive(_material);

        public static ExoUnlockLabel Create(ModuleButton button, TMP_FontAsset fallbackFont)
        {
            var icon = button.transform.Find("icon")?.GetComponent<Renderer>();
            var badge = button.transform.Find("new_icon")?.GetComponent<TMP_Text>();
            var font = badge && badge.font ? badge.font : fallbackFont;
            return icon && font ? new ExoUnlockLabel(button, icon, font) : null;
        }

        private ExoUnlockLabel(ModuleButton button, Renderer icon, TMP_FontAsset font)
        {
            _button = button;
            _icon = icon;
            _root = new GameObject("DOE-QOL EXO Unlock Level");
            try
            {
                _root.layer = button.gameObject.layer;
                _root.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                var label = new GameObject("Level");
                label.layer = _root.layer;
                label.transform.SetParent(_root.transform, false);
                _text = label.AddComponent<TextMeshProUGUI>();
                _text.font = font;
                // Private material: never recolor or change the native font's shared material.
                _material = new Material(font.material);
                _material.SetColor("_FaceColor", Color.white);
                _material.SetColor("_OutlineColor", new Color(0.02f, 0.02f, 0.02f, 1));
                _material.SetFloat("_OutlineWidth", 0.08f);
                _text.fontSharedMaterial = _material;
                _text.color = Color.yellow;
                _text.fontSize = 36;
                _text.enableAutoSizing = false;
                _text.enableWordWrapping = false;
                _text.richText = false;
                _text.raycastTarget = false;
                _text.margin = Vector4.zero;
                _text.alignment = TextAlignmentOptions.Center;
                _text.overflowMode = TextOverflowModes.Overflow;
                _text.rectTransform.sizeDelta = new Vector2(160, 80);
                _text.UpdateMeshPadding();
                // Initialize TMP while active, then attach to the native button hierarchy.
                _root.transform.SetParent(button.transform, false);
                _root.SetActive(false);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void SetUnlockLevel(int level)
        {
            _unlockLevel = level;
            if (!IsAlive || level <= 0 || level == _renderedLevel) return;
            _root.SetActive(true);
            _text.rectTransform.localPosition = Vector3.zero;
            _text.text = level.ToString(CultureInfo.InvariantCulture);
            _text.ForceMeshUpdate(true, true);
            var bounds = _text.textBounds;
            _glyphHeight = bounds.size.y;
            if (_glyphHeight <= 0) return; // Retry when this native button becomes active.
            _text.rectTransform.localPosition = -bounds.center;
            _renderedLevel = level;
        }

        public void LateUpdate(bool stationVisible, int playerLevel)
        {
            if (!IsAlive) { if (PanelReadiness.Alive(_root)) _root.SetActive(false); return; }
            bool visible = stationVisible && playerLevel >= 0 && _unlockLevel > playerLevel && _glyphHeight > 0 &&
                _button && _button.isActiveAndEnabled && _icon && _icon.enabled && !_icon.forceRenderingOff &&
                _icon.gameObject.activeInHierarchy;
            if (_root.activeSelf != visible) _root.SetActive(visible);
            if (!visible) return;
            var parent = _button.transform;
            // Native icon and NEW/DLC text share this orientation; the readable face is -Z.
            // Keep actual glyph height at 3 cm, including the station/hover scale.
            float scale = 0.03f / _glyphHeight;
            var inherited = parent.lossyScale;
            if (Math.Abs(inherited.x) < 0.0001f || Math.Abs(inherited.y) < 0.0001f || Math.Abs(inherited.z) < 0.0001f)
            {
                _root.SetActive(false);
                return;
            }
            _root.transform.localScale = new Vector3(scale / Math.Abs(inherited.x),
                scale / Math.Abs(inherited.y), scale / Math.Abs(inherited.z));
            _root.transform.SetPositionAndRotation(_icon.bounds.center - parent.forward * 0.003f, parent.rotation);
        }

        public void Dispose()
        {
            if (PanelReadiness.Alive(_root)) { _root.SetActive(false); Object.Destroy(_root); }
            if (PanelReadiness.Alive(_material)) Object.Destroy(_material);
        }
    }
}
