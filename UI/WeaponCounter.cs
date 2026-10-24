using System;
using Il2CppTMPro;
using Il2Cpp;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    internal sealed class WeaponCounter : IDisposable
    {
        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly Image _background;
        private readonly TextMeshProUGUI _text;
        private TMP_FontAsset _font;
        private bool _hasText;
        public bool IsAlive => PanelReadiness.Alive(_root) && PanelReadiness.Alive(_canvas) &&
            PanelReadiness.Alive(_background) && PanelReadiness.Alive(_text);
        public Prop Weapon;
        public PropRoot Holder;

        public WeaponCounter(TMP_FontAsset font)
        {
            _root = new GameObject("DOE-QOL Weapon Counter");
            _font = font;
            try
            {
                _canvas = _root.AddComponent<Canvas>();
                _canvas.renderMode = RenderMode.WorldSpace;
                _root.transform.localScale = Vector3.one * 0.001f;
                _background = _root.AddComponent<Image>();
                _background.rectTransform.sizeDelta = new Vector2(72, 26);
                _background.color = new Color(0.035f, 0.04f, 0.055f, 0.9f);
                _background.raycastTarget = false;
                var label = new GameObject("Count");
                label.transform.SetParent(_root.transform, false);
                _text = label.AddComponent<TextMeshProUGUI>();
                _text.font = font;
                _text.fontSize = 20;
                _text.alignment = TextAlignmentOptions.Center;
                _text.enableWordWrapping = false;
                _text.richText = false;
                _text.raycastTarget = false;
                _text.rectTransform.sizeDelta = new Vector2(68, 24);
                _root.SetActive(false);
            }
            catch
            {
                Object.Destroy(_root);
                throw;
            }
        }

        public void SetText(string text)
        {
            UiFonts.Refresh(_root, ref _font);
            if (_text.text != text) _text.text = text;
            _hasText = true;
        }

        public void LateUpdate()
        {
            if (!IsAlive) { Hide(); return; }
            var avatar = AvatarPlayer.LocalAvatar;
            var eye = avatar ? avatar.Eye : null;
            bool held = Weapon && Weapon.isActiveAndEnabled && Holder && Holder.prop == Weapon && Weapon.owner == Holder;
            var pose = held ? Holder.currentPose : null;
            // PropRoot.PickUp stores the actual weapon pose; its pivot follows grip adjustment.
            // No finger bones, watch text pivots or handedness guesses participate in placement.
            var grip = pose ? (pose.pivot ? pose.pivot : pose.transform) : null;
            bool visible = _hasText && held && grip && eye;
            _root.SetActive(visible);
            if (!visible) return;
            var position = grip.position + Vector3.up * 0.10f;
            var towardEye = eye.position - position;
            if (towardEye.sqrMagnitude < 0.0025f) { _root.SetActive(false); return; }
            position += towardEye.normalized * 0.02f;
            var forward = (position - eye.position).normalized;
            var up = Vector3.ProjectOnPlane(Vector3.up, forward);
            if (up.sqrMagnitude < 0.001f) up = Vector3.ProjectOnPlane(eye.up, forward);
            _root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, up.normalized));
        }

        public void Dispose()
        {
            if (!PanelReadiness.Alive(_root)) return;
            _root.SetActive(false);
            Object.Destroy(_root);
        }

        public void Hide()
        {
            _hasText = false;
            if (PanelReadiness.Alive(_root)) _root.SetActive(false);
        }
    }
}
