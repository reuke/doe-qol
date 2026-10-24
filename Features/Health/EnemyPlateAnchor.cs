using System;
using System.Collections.Generic;
using Il2CppSauron;
using Il2CppTMPro;
using DoeQol.UI;
using UnityEngine;

namespace DoeQol.Features.Health
{
    // Borrow native model bounds; never change meshes, renderers or animation settings.
    internal sealed class EnemyPlateAnchor
    {
        private sealed class Part
        {
            public Renderer Renderer;
            public Transform Transform;
            public SkinnedMeshRenderer Skin;
            public MeshFilter Filter;
        }

        private AI _owner;
        private List<Part> _parts = new();
        private float _nextScan;
        private bool _discoveryReady;

        public bool TryGetPosition(AI enemy, out Vector3 position)
        {
            position = default;
            if (!PanelReadiness.Alive(enemy)) return false;
            if (!PanelReadiness.Alive(_owner) || _owner.Pointer != enemy.Pointer)
            {
                Clear();
                _owner = enemy;
            }
            var root = enemy.transform;
            if (!PanelReadiness.Alive(root)) return false;
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1;
                _discoveryReady = false;
                var parts = new List<Part>();
                var branches = new Dictionary<IntPtr, bool>();
                foreach (var renderer in enemy.GetComponentsInChildren<Renderer>(true))
                {
                    if (!PanelReadiness.Alive(renderer)) continue;
                    var skin = renderer.TryCast<SkinnedMeshRenderer>();
                    if (!skin && !renderer.TryCast<MeshRenderer>()) continue;
                    if (!ModelBranch(renderer.transform, root, branches)) continue;
                    var filter = skin ? null : renderer.GetComponent<MeshFilter>();
                    if (!skin && !PanelReadiness.Alive(filter)) continue;
                    parts.Add(new Part { Renderer = renderer, Transform = renderer.transform, Skin = skin, Filter = filter });
                }
                // A failed discovery must not publish a partially collected model.
                _parts = parts;
                _discoveryReady = true;
            }
            if (!_discoveryReady) return false;

            float top = float.NegativeInfinity;
            foreach (var part in _parts)
            {
                if (!PanelReadiness.Alive(part.Renderer) || !PanelReadiness.Alive(part.Transform) ||
                    !part.Transform.IsChildOf(root) || !part.Renderer.enabled ||
                    !part.Renderer.gameObject.activeInHierarchy) continue;
                if (!part.Skin && !PanelReadiness.Alive(part.Filter)) continue;
                var mesh = part.Skin ? part.Skin.sharedMesh : part.Filter.sharedMesh;
                if (!PanelReadiness.Alive(mesh)) continue;
                var bounds = part.Renderer.bounds;
                if (!ValidBounds(bounds)) return false;
                if (bounds.extents.sqrMagnitude == 0) continue;
                float upper = bounds.max.y;
                if (part.Skin)
                {
                    // Some saved skin bounds are smaller than the part's bind-pose mesh
                    // (for example the Slime Cube's helmet). Include that geometry too.
                    var bind = mesh.bounds;
                    if (!ValidBounds(bind)) return false;
                    if (bind.extents.sqrMagnitude > 0)
                    {
                        var matrix = part.Transform.localToWorldMatrix;
                        var extents = bind.extents;
                        float bindTop = matrix.MultiplyPoint3x4(bind.center).y +
                            Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y +
                            Mathf.Abs(matrix.m12) * extents.z;
                        if (!float.IsFinite(bindTop)) return false;
                        upper = Mathf.Max(upper, bindTop);
                    }
                }
                if (!float.IsFinite(upper)) return false;
                top = Mathf.Max(top, upper);
            }
            // Do not place a guessed block inside an unfinished/replaced model.
            if (!float.IsFinite(top)) return false;

            var refs = enemy.references;
            float height = refs != null ? refs.healthBarHeight : 0.28f;
            if (!float.IsFinite(height) || height <= 0) height = 0.28f;
            position = enemy.HeadPos + Vector3.up * height;
            var bar = refs != null ? refs.healthBar : null;
            if (PanelReadiness.Alive(bar) && PanelReadiness.Alive(bar.followTarget))
            {
                var native = bar.followTarget.position + Vector3.up * bar.height;
                if (Finite(native)) position = native;
            }
            if (!Finite(position)) return false;
            // Bounds are already in world space, including model and Specs scale.
            position.y = Mathf.Max(position.y, top) + 0.08f;
            return float.IsFinite(position.y);
        }

        private static bool ModelBranch(Transform node, Transform root, Dictionary<IntPtr, bool> branches)
        {
            if (!PanelReadiness.Alive(node)) return false;
            if (node.Pointer == root.Pointer) return true;
            if (branches.TryGetValue(node.Pointer, out bool model)) return model;
            model = !ServiceName(node.name) && !node.GetComponent<Canvas>() && !node.GetComponent<HealthBar>() &&
                !node.GetComponent<TMP_Text>() && !node.GetComponent<ParticleSystem>() &&
                !node.GetComponent<Il2Cpp.Prop>() && !node.GetComponent<AI>() &&
                ModelBranch(node.parent, root, branches);
            branches[node.Pointer] = model;
            return model;
        }

        private static bool ServiceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.Equals("FX", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("VFX", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Effects", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Particles", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("fx_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("vfx_", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("_fx", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Shadow", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Collider", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Collision", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Debug", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Helper", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Gizmo", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("_Skeleton_Pose", StringComparison.OrdinalIgnoreCase);
        }

        private static bool Finite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool ValidBounds(Bounds value) => Finite(value.center) && Finite(value.extents) &&
            value.extents.x >= 0 && value.extents.y >= 0 && value.extents.z >= 0;

        public void Clear()
        {
            _owner = null;
            _parts.Clear();
            _nextScan = 0;
            _discoveryReady = false;
        }
    }
}
