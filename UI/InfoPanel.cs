using System;
using System.Collections.Generic;
using Il2CppTMPro;
using DoeQol.Content;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    internal sealed class InfoPanel : IDisposable
    {
        private const float DescriptionWidth = 900, DescriptionMinHeight = 760;
        private static readonly List<InfoPanel> Descriptions = new();
        private TMP_FontAsset _font;
        private static float _descriptionHeight = DescriptionMinHeight;
        private static int _sizeVersion;
        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly Image _background;
        private readonly TextMeshProUGUI _text, _heading, _caption;
        private readonly VrPanelInput _input;
        private readonly PanelButton _back;
        private readonly List<PanelButton> _buttons = new();
        private readonly List<float> _rowHeights = new();
        private readonly PanelReadiness _readiness = new();
        private readonly bool _description;
        private InfoDocument _document;
        private int _topic = -1, _seenSizeVersion = -1;
        private bool _layoutDirty = true, _placed, _beside;
        private float _width, _height, _fontSize, _side;
        private float _requiredHeight, _measuredWidth;
        private bool _measuredRussian;
        private Transform _anchor;
        private Vector3 _offset, _edge;
        private Quaternion _rotation;
        public TMP_Text SourceText;
        public Func<bool> VisibleWhen;

        public bool IsAlive
        {
            get
            {
                if (!PanelReadiness.Alive(_root) || !PanelReadiness.Alive(_canvas) ||
                    !PanelReadiness.Alive(_background) || !PanelReadiness.Alive(_text)) return false;
                if (!_description) return true;
                if (!PanelReadiness.Alive(_heading) || !PanelReadiness.Alive(_caption) ||
                    _input == null || !_input.IsAlive || _back == null || !_back.IsAlive) return false;
                foreach (var button in _buttons) if (!button.IsAlive) return false;
                return true;
            }
        }

        public static bool TextVisible(TMP_Text text)
        {
            if (!text || !text.isActiveAndEnabled || text.color.a <= 0 || string.IsNullOrWhiteSpace(text.text)) return false;
            var renderer = text.GetComponent<Renderer>();
            return !renderer || (renderer.enabled && !renderer.forceRenderingOff);
        }

        public static bool TryBounds(Transform frame, Transform group, out Bounds bounds, bool includeInactive = false)
        {
            bounds = default;
            if (!frame || !group || (!includeInactive && !group.gameObject.activeInHierarchy)) return false;
            bool found = false;
            var inverse = Quaternion.Inverse(frame.rotation);
            foreach (var box in group.GetComponentsInChildren<BoxCollider>(includeInactive))
                for (int i = 0; i < 8; i++)
                {
                    var local = box.center + Vector3.Scale(box.size * 0.5f,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var point = inverse * (box.transform.TransformPoint(local) - frame.position);
                    if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; }
                    else bounds.Encapsulate(point);
                }
            return found && bounds.size.x > 0.001f && bounds.size.y > 0.001f;
        }

        public bool PlaceBeside(Transform frame, Transform group, bool left, float angle = 0)
        {
            _placed = false;
            if (!frame) return false;
            var border = frame.Find("button_bg");
            if (!border) border = frame.Find("_bg_crypt");
            var basis = SourceText ? SourceText.transform : frame;
            if (!TryBounds(basis, border, out var native)) return false;
            var extents = native;
            if (group && !TryBounds(basis, group, out extents)) return false;
            _anchor = basis;
            _side = left ? -1 : 1;
            _edge = new Vector3(left ? extents.min.x - native.size.x * 0.06f : extents.max.x + native.size.x * 0.06f,
                native.center.y, native.center.z - 0.005f);
            _rotation = Quaternion.Euler(0, _side * angle, 0);
            _beside = _placed = true;
            return true;
        }

        public void Place(Transform anchor, Vector3 offset, Quaternion rotation, Vector2 size)
        {
            _anchor = anchor; _offset = offset; _rotation = rotation;
            _beside = false; _placed = true;
            Resize(size.x * 1000, size.y * 1000);
        }

        private void Resize(float width, float height)
        {
            if (Math.Abs(width - _width) < 0.5f && Math.Abs(height - _height) < 0.5f) return;
            _width = width; _height = height;
            _background.rectTransform.sizeDelta = new Vector2(width, height);
            _input?.Resize(width, height);
            _input?.ResetInteraction();
            _layoutDirty = true;
            if (!_description) _text.rectTransform.sizeDelta = new Vector2(width - 24, height - 24);
        }

        public static InfoPanel CreateDescription() => Create(DescriptionWidth, DescriptionMinHeight, null, true);

        public static InfoPanel Create(float width, float height, float? fontSize = null, bool description = false)
        {
            var font = UiFonts.Get();
            return PanelReadiness.Alive(font) ? new InfoPanel(font, width, height,
                fontSize ?? ModSettings.Current.PanelFont, description) : null;
        }

        internal static TextMeshProUGUI MakeText(Transform parent, TMP_FontAsset font, string name)
        {
            var label = new GameObject(name);
            label.transform.SetParent(parent, false);
            var text = label.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.enableAutoSizing = false;
            text.enableWordWrapping = true;
            text.richText = false;
            text.margin = Vector4.zero;
            text.raycastTarget = false;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private InfoPanel(TMP_FontAsset font, float width, float height, float fontSize, bool description)
        {
            _root = new GameObject("DOE-QOL Info");
            _font = font;
            _description = description;
            _fontSize = fontSize;
            try
            {
                _canvas = _root.AddComponent<Canvas>();
                _canvas.renderMode = RenderMode.WorldSpace;
                _root.transform.localScale = Vector3.one * 0.001f;
                _background = _root.AddComponent<Image>();
                _background.color = new Color(0.035f, 0.04f, 0.055f, 0.96f);
                _background.raycastTarget = false;
                _text = MakeText(_root.transform, font, "Text");
                _text.fontSize = fontSize;
                if (description)
                {
                    _heading = MakeText(_root.transform, font, "Heading");
                    _caption = MakeText(_root.transform, font, "Caption");
                    _input = new VrPanelInput(_root.transform, width, height);
                    _back = new PanelButton(_root.transform, _input, font, () => Open(-1));
                }
                Resize(width, height);
                _root.SetActive(false);
                if (description) Descriptions.Add(this);
            }
            catch { _back?.Dispose(); _input?.Dispose(); Object.Destroy(_root); throw; }
        }

        public void SetText(string text)
        {
            if (_text.text == text) return;
            _text.text = text;
            _layoutDirty = true;
        }

        public void SetDocument(InfoDocument document)
        {
            if (_document != null && _document.SameContent(document)) return;
            // Keep the previous document until cleanup finishes. Otherwise a retry with
            // the same new content would skip the remaining old controls.
            foreach (var button in _buttons) button.Dispose();
            _buttons.Clear();
            _rowHeights.Clear();
            _document = document;
            if (document == null)
            {
                _requiredHeight = 0;
                UpdateSharedHeight();
            }
            Open(-1);
        }

        private void Open(int topic)
        {
            _topic = topic;
            _layoutDirty = true;
            // Do not unregister the native Pointable from inside its own click event.
            _input.ResetInteraction(); // Release the trigger before clicking the new view.
        }

        private void LayoutDescription()
        {
            float scale = _fontSize / 26, padding = 20 * scale, gap = 10 * scale;
            float width = _width - padding * 2;
            _heading.fontSize = _fontSize * 1.22f;
            _caption.fontSize = _fontSize * 0.82f;
            _text.fontSize = _fontSize;
            // A temporary native failure can interrupt construction after some rows exist.
            while (_buttons.Count < _document.Topics.Count)
            {
                int index = _buttons.Count;
                _buttons.Add(new PanelButton(_root.transform, _input, _text.font, () => Open(index)));
            }
            _rowHeights.Clear();
            float summaryHeading = _heading.GetPreferredValues(_document.Title, width, float.PositiveInfinity).y;
            float summaryCaption = _caption.GetPreferredValues(_document.Caption, width, float.PositiveInfinity).y;
            float summaryRequired = padding * 2 + summaryHeading + summaryCaption + gap * 2;
            float detailRequired = 0;
            float backWidth = 150 * scale, titleInset = backWidth + 20 * scale;
            float backHeight = _back.Measure(TextCatalog.Ui("info.back"), "", backWidth, _fontSize);
            for (int i = 0; i < _buttons.Count; i++)
            {
                var topic = _document.Topics[i];
                float row = _buttons[i].Measure(topic.Title + "  >", topic.Value, width, _fontSize);
                _rowHeights.Add(row);
                summaryRequired += row + gap;
                float heading = _heading.GetPreferredValues(topic.Title, width - titleInset, float.PositiveInfinity).y;
                float value = _caption.GetPreferredValues(topic.Value, width, float.PositiveInfinity).y;
                float body = _text.GetPreferredValues(topic.Text, width, float.PositiveInfinity).y;
                detailRequired = Math.Max(detailRequired, padding * 2 + Math.Max(heading, backHeight) + value + body + gap * 4);
            }
            // All topics are measured before navigation. Longer external text enlarges the
            // common frame, never clips content or silently reduces the font.
            float required = Math.Max(summaryRequired, detailRequired);
            if (float.IsFinite(required))
            {
                _requiredHeight = required / scale + 12;
                _measuredWidth = ModSettings.Current.PanelWidth;
                _measuredRussian = _document.Russian;
                UpdateSharedHeight();
            }
            Resize(_width, Math.Max(DescriptionMinHeight * ModSettings.Current.PanelHeight, _descriptionHeight) * scale);
            _seenSizeVersion = _sizeVersion;
            float y = _height / 2 - padding;
            bool detail = _topic >= 0;
            string title = detail ? _document.Topics[_topic].Title : _document.Title;
            float headingWidth = detail ? width - titleInset : width;
            float headingHeight = _heading.GetPreferredValues(title, headingWidth, float.PositiveInfinity).y;
            if (detail) headingHeight = Math.Max(headingHeight, backHeight);
            _heading.text = title;
            _heading.rectTransform.sizeDelta = new Vector2(headingWidth, headingHeight + 2);
            _heading.rectTransform.anchoredPosition = new Vector2(detail ? titleInset / 2 : 0, y - headingHeight / 2);
            _back.Show(detail);
            _back.Place(-_width / 2 + padding + backWidth / 2, y - headingHeight / 2, backWidth, headingHeight);
            y -= headingHeight + gap;
            string caption = detail ? _document.Topics[_topic].Value : _document.Caption;
            _caption.text = caption;
            float captionHeight = _caption.GetPreferredValues(caption, width, float.PositiveInfinity).y;
            _caption.rectTransform.sizeDelta = new Vector2(width, captionHeight + 2);
            _caption.rectTransform.anchoredPosition = new Vector2(0, y - captionHeight / 2);
            _caption.color = new Color(0.74f, 0.83f, 0.90f, 1);
            y -= captionHeight + gap;
            float bodyTop = y;
            for (int i = 0; i < _buttons.Count; i++)
            {
                _buttons[i].Show(!detail);
                _buttons[i].Place(0, y - _rowHeights[i] / 2, width, _rowHeights[i]);
                y -= _rowHeights[i] + gap;
            }
            _text.gameObject.SetActive(detail);
            if (detail)
            {
                float height = _height / 2 + bodyTop - padding;
                _text.rectTransform.sizeDelta = new Vector2(width, height);
                _text.rectTransform.anchoredPosition = new Vector2(0, bodyTop - height / 2);
                _text.text = _document.Topics[_topic].Text;
                _text.ForceMeshUpdate(false, true);
            }
            _heading.ForceMeshUpdate(false, true);
            _caption.ForceMeshUpdate(false, true);
            _layoutDirty = false;
        }

        private static void UpdateSharedHeight()
        {
            float height = DescriptionMinHeight, width = ModSettings.Current.PanelWidth;
            foreach (var panel in Descriptions)
                if (panel._measuredWidth == width && panel._measuredRussian == ModSettings.Current.Russian)
                    height = Math.Max(height, panel._requiredHeight);
            if (Math.Abs(height - _descriptionHeight) < 0.5f) return;
            _descriptionHeight = height;
            _sizeVersion++;
        }

        public void LateUpdate()
        {
            if (!IsAlive) { Hide(); return; }
            try
            {
                if (UiFonts.Refresh(_root, ref _font))
                {
                    _layoutDirty = true;
                    _requiredHeight = 0;
                    UpdateSharedHeight();
                }
                bool visible = _placed && _anchor && _anchor.gameObject.activeInHierarchy &&
                    (ReferenceEquals(SourceText, null) || TextVisible(SourceText)) &&
                    (VisibleWhen == null || VisibleWhen()) &&
                    (!_description || _document != null && _document.Russian == ModSettings.Current.Russian);
                if (_root.activeSelf != visible) { _root.SetActive(visible); if (visible) _layoutDirty = true; }
                if (!visible) { _input?.Hide(); return; }
                if (_description)
                {
                    float font = ModSettings.Current.PanelFont;
                    if (_fontSize != font) { _fontSize = font; _layoutDirty = true; }
                    float scale = font / 26;
                    Resize(DescriptionWidth * ModSettings.Current.PanelWidth * scale,
                        Math.Max(DescriptionMinHeight * ModSettings.Current.PanelHeight, _descriptionHeight) * scale);
                    if (_seenSizeVersion != _sizeVersion) _layoutDirty = true;
                    if (_layoutDirty) LayoutDescription();
                }
                if (_beside) _offset = _edge + _rotation * new Vector3(_side * _width / 2000, 0, 0);
                _root.transform.SetPositionAndRotation(_anchor.position + _anchor.rotation * _offset, _anchor.rotation * _rotation);
                _input?.Refresh();
                _back?.Refresh();
                foreach (var button in _buttons) button.Refresh();
            }
            catch (Exception error) when (_readiness.Retry(error, "Information panel")) { Hide(); }
        }

        public void Hide()
        {
            _placed = false;
            _input?.Hide();
            if (PanelReadiness.Alive(_root)) _root.SetActive(false);
        }

        public void Dispose()
        {
            // A failed cleanup must leave neither visible content nor clickable controls.
            // Keep the references below until disposal can finish on a later attempt.
            Hide();
            foreach (var button in _buttons) button.Dispose();
            _back?.Dispose(); _input?.Dispose();
            if (PanelReadiness.Alive(_root)) Object.Destroy(_root);
            if (Descriptions.Remove(this)) UpdateSharedHeight();
        }
    }
}
