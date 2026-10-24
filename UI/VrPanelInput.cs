using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    // One native VR receiver per panel. Controls use visual rectangles instead of
    // competing physics colliders, including under rotated/nonuniform parent scales.
    internal sealed class VrPanelInput : IDisposable
    {
        internal sealed class Area : IDisposable
        {
            private readonly VrPanelInput _owner;
            private readonly GameObject _visual;
            internal readonly Action Clicked;
            public Rect Bounds;
            public bool Enabled = true;
            internal bool Available => Enabled && PanelReadiness.Alive(_visual) && _visual.activeInHierarchy;
            public bool IsHovered => Available && _owner._hovered == this &&
                _owner._hoverFrame >= Time.frameCount - 1 && _owner._root && _owner._root.activeInHierarchy;

            internal Area(VrPanelInput owner, GameObject visual, Action clicked)
            { _owner = owner; _visual = visual; Clicked = clicked; }
            public void Dispose()
            {
                Enabled = false;
                _owner._areas.Remove(this);
                if (_owner._hovered == this) _owner._hovered = null;
            }
        }

        private const float Range = 10, Thickness = 0.002f;
        private readonly Transform _frame;
        private readonly GameObject _root;
        private readonly BoxCollider _hit;
        private readonly Pointable _pointable;
        private readonly List<Area> _areas = new();
        private readonly PanelReadiness _readiness = new();
        private Vector2 _size;
        private Area _hovered;
        private int _hoverFrame = -2;
        private bool _leftReady, _rightReady;
        private VRController _controller;

        public bool IsAlive => PanelReadiness.Alive(_frame) && PanelReadiness.Alive(_root) &&
            PanelReadiness.Alive(_hit) && PanelReadiness.Alive(_pointable);

        public VrPanelInput(Transform frame, float width, float height)
        {
            _frame = frame;
            _size = new Vector2(width, height);
            _root = new GameObject("DOE-QOL Panel input");
            _root.SetActive(false);
            try
            {
                _root.layer = 0;
                _hit = _root.AddComponent<BoxCollider>();
                _hit.isTrigger = true;
                _pointable = _root.AddComponent<Pointable>();
                _pointable.mode = Pointable.Mode.AutoEnabled;
                _pointable.fallbackRigOnly = false;
                _pointable.maxTraceRange = Range;
                _pointable.disableOnTriggerDown = _pointable.disableOnTriggerUp = false;
                _pointable.colliders = new Collider[] { _hit };
                _pointable.onHover.AddListener((UnityAction<Handedness, Vector3, int>)
                    new Action<Handedness, Vector3, int>(OnHover));
                _pointable.onIndexTriggerDown.AddListener((UnityAction<Handedness, int>)
                    new Action<Handedness, int>(OnPress));
            }
            catch { Object.Destroy(_root); throw; }
        }

        public Area Add(GameObject visual, Action clicked)
        {
            var area = new Area(this, visual, clicked);
            _areas.Add(area);
            return area;
        }

        public void Resize(float width, float height) => _size = new Vector2(width, height);

        public void Refresh()
        {
            if (!IsAlive || !_frame.gameObject.activeInHierarchy) { Hide(); return; }
            var controller = BattleManager.Controller;
            if (!controller) { Hide(); return; }
            // Keep physics outside the scaled hierarchy. A BoxCollider cannot represent
            // its shear; compute a flat world-space box enclosing the rendered rectangle.
            var right = _frame.TransformVector(new Vector3(_size.x, 0, 0));
            var up = _frame.TransformVector(new Vector3(0, _size.y, 0));
            var normal = Vector3.Cross(right, up).normalized;
            if (normal.sqrMagnitude < 0.5f) { Hide(); return; }
            var y = up.normalized;
            var x = Vector3.Cross(y, normal).normalized;
            _root.transform.SetPositionAndRotation(_frame.position, Quaternion.LookRotation(normal, y));
            _hit.center = new Vector3(0, 0, Thickness / 2);
            _hit.size = new Vector3(Math.Abs(Vector3.Dot(right, x)) + Math.Abs(Vector3.Dot(up, x)),
                Math.Abs(Vector3.Dot(right, y)) + Math.Abs(Vector3.Dot(up, y)), Thickness);
            if (_controller != controller) { Hide(); _controller = controller; }
            if (!_root.activeSelf) _root.SetActive(true);
        }

        private Area Find(Handedness hand)
        {
            if (!IsAlive || !_root.activeInHierarchy || !_frame.gameObject.activeInHierarchy) return null;
            var controller = BattleManager.Controller;
            if (!controller) return null;
            var pointer = XRRig.IsFallbackRig ? controller.pointerFallback :
                hand == Handedness.Left ? controller.pointerLeft : controller.pointerRight;
            var target = pointer?.pointable;
            if (target == null || target.Pointer != _pointable.Pointer) return null;
            var ray = pointer.LastRayUsed;
            var origin = _frame.InverseTransformPoint(ray.origin);
            var direction = _frame.InverseTransformVector(ray.direction);
            if (Math.Abs(direction.z) < 0.000001f) return null;
            float distance = -origin.z / direction.z;
            if (!float.IsFinite(distance) || distance < 0 || distance > Range) return null;
            var point = origin + direction * distance;
            if (Math.Abs(point.x) > _size.x / 2 || Math.Abs(point.y) > _size.y / 2) return null;
            foreach (var area in _areas)
                if (area.Bounds.Contains(new Vector2(point.x, point.y)) && area.Available) return area;
            return null;
        }

        private void OnHover(Handedness hand, Vector3 hit, int index)
        {
            try
            {
                ref bool ready = ref (hand == Handedness.Left ? ref _leftReady : ref _rightReady);
                // Native Pointer sends index -1 on exit/disable, even while its target
                // field still names this surface. Require a released trigger on re-entry.
                if (index < 0) { ready = false; _hovered = null; return; }
                if (!ready)
                {
                    var input = XRInput.Instance;
                    ready = input && (hand == Handedness.Left ? input.leftIndexTrigger : input.rightIndexTrigger) < 0.3f;
                }
                _hovered = Find(hand);
                _hoverFrame = Time.frameCount;
            }
            catch (Exception error) when (_readiness.Retry(error, "VR panel hover")) { Hide(); }
            catch (Exception error) { Hide(); MelonLoader.MelonLogger.Error("VR panel hover failed: " + error); }
        }

        private void OnPress(Handedness hand, int index)
        {
            try
            {
                ref bool ready = ref (hand == Handedness.Left ? ref _leftReady : ref _rightReady);
                if (index < 0 || !ready) return;
                ready = false;
                Find(hand)?.Clicked();
            }
            catch (Exception error) when (_readiness.Retry(error, "VR panel click")) { Hide(); }
            catch (Exception error) { MelonLoader.MelonLogger.Error("VR panel click failed: " + error); }
        }

        public void ResetInteraction()
        {
            _hovered = null;
            _leftReady = _rightReady = false;
        }

        public void Hide()
        {
            ResetInteraction();
            if (PanelReadiness.Alive(_root)) _root.SetActive(false);
        }

        public void Dispose()
        {
            Hide();
            if (PanelReadiness.Alive(_pointable))
            {
                _pointable.onHover.RemoveAllListeners();
                _pointable.onIndexTriggerDown.RemoveAllListeners();
            }
            _areas.Clear();
            if (PanelReadiness.Alive(_root)) Object.Destroy(_root);
        }
    }
}
