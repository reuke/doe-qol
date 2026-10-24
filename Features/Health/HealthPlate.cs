using System;
using System.Collections.Generic;
using Il2CppSauron;
using Il2CppTMPro;
using DoeQol.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoeQol.Features.Health
{
    internal sealed class HealthPlate : IDisposable
    {
        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly Image _background;
        private readonly Image _fill;
        private readonly TextMeshProUGUI _health;
        private readonly TextMeshProUGUI _name;
        private readonly TextMeshProUGUI _traits;
        private TMP_FontAsset _font;
        private readonly List<Image> _stages = new();
        public bool IsAlive
        {
            get
            {
                if (!PanelReadiness.Alive(_root) || !PanelReadiness.Alive(_canvas) || !PanelReadiness.Alive(_background) ||
                    !PanelReadiness.Alive(_fill) || !PanelReadiness.Alive(_health) ||
                    !PanelReadiness.Alive(_name) || !PanelReadiness.Alive(_traits)) return false;
                foreach (var marker in _stages) if (!PanelReadiness.Alive(marker)) return false;
                return true;
            }
        }
        public bool BarVisible => _root && _root.activeInHierarchy && _background && _background.gameObject.activeInHierarchy;
        public bool NameVisible => _root && _root.activeInHierarchy && _name &&
            _name.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(_name.text);

        public HealthPlate(TMP_FontAsset font, bool enemy)
        {
            _root = new GameObject("DOE-QOL Health");
            _font = font;
            try
            {
                _canvas = _root.AddComponent<Canvas>();
                _canvas.renderMode = RenderMode.WorldSpace;
                _root.transform.localScale = Vector3.one * 0.001f;
                _background = Child("Background").AddComponent<Image>();
                _background.color = new Color(0.035f, 0.04f, 0.055f, 0.95f);
                _background.raycastTarget = false;
                _fill = Child("Fill").AddComponent<Image>();
                _fill.raycastTarget = false;
                _health = Label("HP", font);
                if (enemy)
                {
                    _health.fontSizeMax = 48;
                    _health.fontSize = 48;
                }
                _name = Label("Name", font);
                _traits = Label("Traits", font);
                // Only our generated tags use markup. Player/enemy names remain literal text.
                _traits.richText = true;
                _root.SetActive(false);
            }
            catch
            {
                Object.Destroy(_root);
                throw;
            }
        }

        private GameObject Child(string name)
        {
            var child = new GameObject(name);
            child.AddComponent<RectTransform>();
            child.transform.SetParent(_root.transform, false);
            return child;
        }

        private TextMeshProUGUI Label(string name, TMP_FontAsset font)
        {
            var label = Child(name).AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = 38;
            label.alignment = TextAlignmentOptions.Center;
            label.color = Color.white;
            label.richText = false;
            label.raycastTarget = false;
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 18;
            label.fontSizeMax = 38;
            return label;
        }

        private static void Rect(RectTransform rect, float x, float top, float width, float height, float pivotX = 0.5f)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(pivotX, 1);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, top);
        }

        public void Content(string name, bool bar, float hp, float maximum, string traits,
            bool downed, float widthMeters, float heightMeters, bool nativeBar)
        {
            UiFonts.Refresh(_root, ref _font);
            float width = widthMeters * 1000, height = heightMeters * 1000;
            bool known = HealthPresentation.TryHealth(hp, maximum, out float fraction, out string value);
            _background.gameObject.SetActive(bar);
            _fill.gameObject.SetActive(bar && known && fraction > 0);
            _health.gameObject.SetActive(bar);
            _name.gameObject.SetActive(!string.IsNullOrEmpty(name));
            _traits.gameObject.SetActive(!string.IsNullOrEmpty(traits));
            _traits.enableWordWrapping = true;
            _traits.alignment = TextAlignmentOptions.Top;
            _traits.fontSizeMax = 29;
            _traits.fontSizeMin = 18;
            // Every part grows upward from the model/head anchor, including distance scaling.
            // Reserve native height when it remains visible (our HP is disabled).
            const float gap = 20;
            float bottom = (nativeBar ? height / 2 : 0) + gap;
            if (!string.IsNullOrEmpty(traits))
            {
                _traits.enableAutoSizing = false;
                _traits.fontSize = 29;
                float traitHeight = _traits.GetPreferredValues(traits, width * 1.6f, float.PositiveInfinity).y;
                traitHeight = Math.Max(34, traitHeight);
                Rect(_traits.rectTransform, 0, bottom + traitHeight, width * 1.6f, traitHeight);
                bottom += traitHeight + gap;
            }
            if (bar)
            {
                float top = bottom + height;
                Rect(_background.rectTransform, 0, top, width, height);
                Rect(_fill.rectTransform, -width / 2 + 3, top - 3, (width - 6) * fraction, height - 6, 0);
                Rect(_health.rectTransform, 0, top, width - 10, height);
                bottom = top + gap;
            }
            if (!string.IsNullOrEmpty(name)) Rect(_name.rectTransform, 0, bottom + 50, width * 1.4f, 50);
            if (_health.text != value) _health.text = value;
            if (_name.text != name) _name.text = name;
            if (_traits.text != traits) _traits.text = traits;
            _fill.color = downed ? new Color(0.7f, 0.15f, 0.15f) :
                Color.Lerp(new Color(0.85f, 0.18f, 0.12f), new Color(0.15f, 0.75f, 0.35f), fraction);
        }

        public void Stages(Specs specs, int healthPercent)
        {
            var stages = specs != null ? specs.stages : null;
            int count = stages?.Length ?? 0;
            while (_stages.Count < count)
            {
                var marker = Child("Phase").AddComponent<Image>();
                marker.raycastTarget = false;
                marker.color = new Color(0.9f, 0.9f, 0.9f, 0.85f);
                _stages.Add(marker);
                // Larger HP digits must remain readable where a phase tick crosses them.
                _health.transform.SetAsLastSibling();
            }
            for (int i = 0; i < _stages.Count; i++)
            {
                int threshold = i < count && stages[i] != null ? stages[i].health : 0;
                var marker = _stages[i];
                bool show = _background.gameObject.activeSelf && threshold > 0 && threshold < 100 && healthPercent > threshold;
                marker.gameObject.SetActive(show);
                if (!show) continue;
                var frame = _background.rectTransform;
                float width = frame.sizeDelta.x, height = frame.sizeDelta.y, tick = height * 0.2f;
                // Root siblings render after the fill; children of Background would be covered by it.
                Rect(marker.rectTransform, width * (threshold / 100f - 0.5f),
                    frame.anchoredPosition.y - height + 3 + tick, 2, tick);
            }
        }

        public void Pose(Vector3 position, Transform eyes, float distanceLimit)
        {
            if (!PanelReadiness.Alive(_root)) return;
            Vector3 direction = position - eyes.position;
            bool visible = direction.sqrMagnitude > 0.01f && direction.sqrMagnitude <= distanceLimit * distanceLimit &&
                Vector3.Dot(eyes.forward, direction) > 0;
            _root.SetActive(visible);
            if (!visible) return;
            _root.transform.position = position;
            // Head roll/pitch must not tilt a corner of the block back into the model.
            var horizontal = Vector3.ProjectOnPlane(direction, Vector3.up);
            if (horizontal.sqrMagnitude > 0.0001f)
                _root.transform.rotation = Quaternion.LookRotation(horizontal, Vector3.up);
            // Bounded distance scaling keeps far labels readable without covering the room.
            _root.transform.localScale = Vector3.one * (0.001f * Mathf.Clamp(direction.magnitude / 2, 1, 2.5f));
        }

        public void Hide()
        {
            if (PanelReadiness.Alive(_root)) _root.SetActive(false);
        }

        public void Dispose()
        {
            if (!PanelReadiness.Alive(_root)) return;
            _root.SetActive(false);
            Object.Destroy(_root);
        }
    }
}
