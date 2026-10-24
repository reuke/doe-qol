using System;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    // All buttons share their panel's VR surface; labels and hit rectangles use the same layout.
    internal sealed class PanelButton : IDisposable
    {
        private readonly VrPanelInput.Area _target;
        private readonly Image _background;
        private readonly TextMeshProUGUI _label, _value;
        private readonly GameObject _visual;
        private float _labelHeight, _valueHeight, _inset, _gap;
        public bool IsAlive => PanelReadiness.Alive(_visual) && PanelReadiness.Alive(_background) &&
            PanelReadiness.Alive(_label) && PanelReadiness.Alive(_value);

        public PanelButton(Transform parent, VrPanelInput input, TMP_FontAsset font, Action clicked)
        {
            _visual = new GameObject("Information button");
            try
            {
                _visual.transform.SetParent(parent, false);
                _background = _visual.AddComponent<Image>();
                _background.raycastTarget = false;
                _label = InfoPanel.MakeText(_visual.transform, font, "Label");
                _value = InfoPanel.MakeText(_visual.transform, font, "Value");
                _target = input.Add(_visual, clicked);
                Show(false);
            }
            catch { _target?.Dispose(); Object.Destroy(_visual); throw; }
        }

        public float Measure(string label, string value, float width, float fontSize)
        {
            _inset = 14 * fontSize / 26;
            _gap = string.IsNullOrEmpty(value) ? 0 : 4 * fontSize / 26;
            _label.fontSize = fontSize * (string.IsNullOrEmpty(value) ? 1 : 0.82f);
            _value.fontSize = fontSize * 1.15f;
            _label.text = label;
            _value.text = value ?? "";
            _labelHeight = _label.GetPreferredValues(label, width - _inset * 2, float.PositiveInfinity).y;
            _valueHeight = string.IsNullOrEmpty(value) ? 0 :
                _value.GetPreferredValues(value, width - _inset * 2, float.PositiveInfinity).y;
            return Math.Max(76 * fontSize / 26, _labelHeight + _valueHeight + _gap + 24 * fontSize / 26);
        }

        public void Place(float x, float y, float width, float height)
        {
            _background.rectTransform.sizeDelta = new Vector2(width, height);
            _background.rectTransform.anchoredPosition3D = new Vector3(x, y, -2);
            float top = (_labelHeight + _valueHeight + _gap) / 2;
            _label.rectTransform.sizeDelta = new Vector2(width - _inset * 2, _labelHeight + 2);
            _label.rectTransform.anchoredPosition3D = new Vector3(0, top - _labelHeight / 2, -1);
            _value.rectTransform.sizeDelta = new Vector2(width - _inset * 2, _valueHeight + 2);
            _value.rectTransform.anchoredPosition3D = new Vector3(0, top - _labelHeight - _gap - _valueHeight / 2, -1);
            _target.Bounds = new Rect(x - width / 2, y - height / 2, width, height);
        }

        public void Show(bool visible)
        {
            _target.Enabled = visible;
            _visual.SetActive(visible);
        }

        public void Refresh()
        {
            if (!IsAlive) return;
            _background.color = _target.IsHovered ? new Color(0.12f, 0.25f, 0.34f, 1) :
                new Color(0.055f, 0.075f, 0.10f, 1);
            _label.color = string.IsNullOrEmpty(_value.text) ? Color.white : new Color(0.72f, 0.82f, 0.9f, 1);
            _value.color = Color.white;
        }

        public void Dispose()
        {
            _target.Dispose();
            if (PanelReadiness.Alive(_visual)) { _visual.SetActive(false); Object.Destroy(_visual); }
        }
    }
}
