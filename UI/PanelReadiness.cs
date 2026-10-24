using System;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;

namespace DoeQol.UI
{
    // Native UI can disappear or finish initialization between our samples.
    // Retry these lifecycle errors locally; invalid casts, bad formats and OOM still surface.
    internal sealed class PanelReadiness
    {
        private float _nextLog;

        internal static bool Alive(UnityEngine.Object value)
        {
            try { return value; }
            catch (ObjectCollectedException) { return false; }
        }

        public bool Retry(Exception error, string context)
        {
            if (!IsTemporary(error)) return false;
            if (Time.unscaledTime >= _nextLog)
            {
                _nextLog = Time.unscaledTime + 30;
                MelonLogger.Warning(context + " not ready; retrying: " + error.Message);
            }
            return true;
        }

        internal static bool IsTemporary(Exception error) => error is NullReferenceException || error is ObjectCollectedException ||
            error is Il2CppException && (NativeType(error.Message, "NullReferenceException") ||
                NativeType(error.Message, "MissingReferenceException"));

        private static bool NativeType(string message, string name) => message != null &&
            (message.StartsWith(name + ":", StringComparison.Ordinal) ||
             message.StartsWith("System." + name + ":", StringComparison.Ordinal) ||
             message.StartsWith("UnityEngine." + name + ":", StringComparison.Ordinal));
    }
}
