using System.Collections.Generic;
using Il2CppSauron;
using UnityEngine;
using DoeQol.UI;

namespace DoeQol.Features.Health
{
    internal sealed class NativeBarVisibility
    {
        private HealthBar _bar;
        private readonly Dictionary<Renderer, bool> _original = new();
        private float _nextScan, _nextApply;

        public void Sync(HealthBar bar, bool replace)
        {
            if (!PanelReadiness.Alive(_bar) || _bar != bar) { Restore(); _bar = bar; }
            if (!PanelReadiness.Alive(_bar) || !replace) { Restore(); return; }
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1;
                foreach (var renderer in _bar.GetComponentsInChildren<Renderer>(true))
                    if (renderer && !_original.ContainsKey(renderer))
                        _original.Add(renderer, renderer.forceRenderingOff);
                _nextApply = 0;
            }
            if (Time.unscaledTime < _nextApply) return;
            _nextApply = Time.unscaledTime + 0.1f;
            foreach (var renderer in _original.Keys)
                if (PanelReadiness.Alive(renderer) && !renderer.forceRenderingOff) renderer.forceRenderingOff = true;
        }

        public void Restore()
        {
            // Preserve native active/enabled state, stage updates and health callbacks.
            foreach (var entry in _original)
                if (PanelReadiness.Alive(entry.Key)) entry.Key.forceRenderingOff = entry.Value;
            _original.Clear();
            _nextScan = _nextApply = 0;
        }
    }
}
