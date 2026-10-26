using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppSauron;
using Il2CppTMPro;
using DoeQol.Content;
using DoeQol.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.Features.Health
{
    public sealed class HealthFeature : IFeature
    {
        private sealed class TrackedPlate
        {
            public AvatarPlayer Player;
            public AI Enemy;
            public HealthPlate Plate;
            public AvatarNickname Nickname;
            public bool Suppressed, WasHidden, Ready;
            public readonly NativeBarVisibility NativeBar = new();

            public void RestoreName()
            {
                if (Suppressed && PanelReadiness.Alive(Nickname)) Nickname.ForceHidden = WasHidden;
                Suppressed = false;
            }
            public void SyncName()
            {
                bool hide = Player && Plate.NameVisible && ModSettings.Current.Allies && ModSettings.Current.AllyNames;
                if (!hide) { RestoreName(); return; }
                if (!Nickname) return;
                if (!Suppressed) { WasHidden = Nickname.ForceHidden; Suppressed = true; }
                Nickname.ForceHidden = true;
            }
            public void Dispose()
            {
                Plate.Hide();
                try { NativeBar.Restore(); }
                finally { try { RestoreName(); } finally { Plate.Dispose(); } }
            }
        }

        private readonly Dictionary<int, TrackedPlate> _plates = new();
        private readonly HashSet<int> _seen = new();
        private readonly List<int> _removed = new();
        private ModSettings _settings;
        private TMP_FontAsset _font;
        private float _nextSample;
        private float _nextFontSearch, _nextNicknameSearch;
        private AvatarNickname[] _nicknames = System.Array.Empty<AvatarNickname>();
        private int _switches = -1;
        private readonly PanelReadiness _readiness = new();

        public string Name => "Health";
        public bool Enabled => ModSettings.Current.Allies || ModSettings.Current.AnyEnemy;

        public void Start()
        {
            _settings = ModSettings.Current;
            _switches = -1;
        }

        public void Update()
        {
            if (_switches != _settings.Switches)
            {
                // Hide and dispose immediately; a fresh sample below rebuilds only enabled parts.
                Clear();
                _switches = _settings.Switches;
            }
            var eyes = Eyes();
            if (!eyes) { Clear(); return; }
            if (!UiFonts.Owns(_font) && Time.unscaledTime >= _nextFontSearch)
            {
                _nextFontSearch = Time.unscaledTime + 1;
                _font = DoeQol.UI.UiFonts.Get();
                if (!_font)
                    foreach (var label in Object.FindObjectsOfType<TMP_Text>())
                        if (label.font) { _font = label.font; break; }
            }
            if (!PanelReadiness.Alive(_font)) return;
            if (Time.unscaledTime < _nextSample) return;
            _nextSample = Time.unscaledTime + 0.1f;
            if (_settings.Allies && Time.unscaledTime >= _nextNicknameSearch)
            {
                _nextNicknameSearch = Time.unscaledTime + 1;
                _nicknames = Object.FindObjectsOfType<AvatarNickname>(true);
            }
            Sample(eyes);
        }

        private static Transform Eyes()
        {
            var local = AvatarPlayer.LocalAvatar;
            if (!local) return null;
            return local.Eye ? local.Eye : local.Head;
        }

        private void Sample(Transform eyes)
        {
            _seen.Clear();
            if (_settings.Allies)
            {
                var players = AvatarPlayer.RemotePlayers;
                if (players != null)
                    for (int i = 0; i < players.Count; i++)
                    {
                        int id = 0;
                        try
                        {
                            var player = players[i];
                            if (player) id = player.GetInstanceID();
                            if (!player || !player.isActiveAndEnabled || player.IsLocalSafe || player.health == null) continue;
                            var head = player.IKTargetHead ? player.IKTargetHead : player.Head;
                            if (!head || !InRange(head.position, eyes)) continue;
                            var health = player.health;
                            bool downed = health.waitingForRescue || health.lastChance ||
                                player.playerStateType == PlayerState.Type.LastChance;
                            string name = _settings.AllyNames ? player.PlayerName : "";
                            var tracked = Track(id, player, null);
                            tracked.Plate.Content(name, true, health.HP.Value, health.GetMaxHP(), downed ? TextCatalog.Ui("health.downed") : "",
                                downed, _settings.Width, _settings.Height, false);
                            tracked.Ready = true;
                        }
                        catch (Exception error) when (_readiness.Retry(error, "Ally health plate"))
                        { if (_plates.TryGetValue(id, out var tracked)) { _seen.Add(id); Suspend(tracked); } }
                    }
            }
            if (_settings.AnyEnemy && Il2CppSauron.Sauron.hasInstance)
            {
                var enemies = Il2CppSauron.Sauron.ActiveAIList;
                if (enemies != null)
                    for (int i = 0; i < enemies.Count; i++)
                    {
                        int id = 0;
                        try
                        {
                            var enemy = enemies[i];
                            if (enemy) id = enemy.GetInstanceID();
                            if (!EnemyVisible(enemy) || !InRange(enemy.HeadPos, eyes)) continue;
                            var refs = enemy.references;
                            if (refs == null) continue;
                            var state = enemy.sharedInfo;
                            float now = PhysX.time;
                            bool protectedHP = enemy.health.HP.Value > 0 &&
                                ((int)enemy.health.mortality == 2 || (int)enemy.health.mortality == 3 ||
                                (state.isBeingNecromanced && now < state.lastNecroStartTime + 6) || now < state.necroProtectedUntil);
                            string tags = _settings.EnemyTraits ? HealthPresentation.EnemyTags((int)refs.family,
                                (int)enemy.type, (int)refs.spawnedAsClass, EnemyControls.Read(enemy),
                                state.isSpawning, state.isPatrolling, state.isStunned, state.isBurning, (int)state.lastKineticsType,
                                state.isBeingNecromanced, !refs.enableNecromancing, protectedHP,
                                EnemyControls.Remaining(enemy, now)) : "";
                            var tracked = Track(id, null, enemy);
                            tracked.Plate.Content(_settings.EnemyNames ? refs.ID : "", _settings.Enemies,
                                enemy.health.HP.Value, enemy.health.maxHP, tags, false,
                                _settings.Width, _settings.Height, !_settings.Enemies && refs.healthBar && refs.healthBar.gameObject.activeInHierarchy);
                            tracked.Plate.Stages(_settings.Enemies && (refs.healthBar || refs.healthBarPrefab) ? enemy.specs : null,
                                enemy.health.pct);
                            tracked.Ready = true;
                        }
                        catch (Exception error) when (_readiness.Retry(error, "Enemy health plate"))
                        { if (_plates.TryGetValue(id, out var tracked)) { _seen.Add(id); Suspend(tracked); } }
                    }
            }
            _removed.Clear();
            foreach (var pair in _plates)
                if (!_seen.Contains(pair.Key)) _removed.Add(pair.Key);
            foreach (int id in _removed)
            {
                try { _plates[id].Dispose(); _plates.Remove(id); }
                catch (Exception error) when (_readiness.Retry(error, "Health plate cleanup")) { Suspend(_plates[id]); }
            }
        }

        private bool InRange(Vector3 position, Transform eyes) =>
            (position - eyes.position).sqrMagnitude <= _settings.Distance * _settings.Distance;

        private static bool EnemyVisible(AI enemy) => enemy && enemy.isActiveAndEnabled && enemy.initiated &&
            enemy.faction == FactionID.BadGuys && enemy.health != null && enemy.health.isAlive && !enemy.sharedInfo.isHidden;

        private TrackedPlate Track(int id, AvatarPlayer player, AI enemy)
        {
            _seen.Add(id);
            if (!_plates.TryGetValue(id, out var tracked))
            {
                tracked = new TrackedPlate { Plate = new HealthPlate(_font, enemy != null) };
                _plates.Add(id, tracked);
            }
            else if (!tracked.Plate.IsAlive)
            {
                tracked.Dispose();
                tracked.Plate = new HealthPlate(_font, enemy != null);
            }
            tracked.Ready = false;
            if (player)
            {
                AvatarNickname nickname = null;
                foreach (var candidate in _nicknames)
                    if (candidate && candidate.avatar == player) { nickname = candidate; break; }
                if (!PanelReadiness.Alive(tracked.Nickname) || tracked.Nickname != nickname)
                {
                    tracked.RestoreName();
                    tracked.Nickname = nickname;
                }
            }
            tracked.Player = player;
            tracked.Enemy = enemy;
            return tracked;
        }

        public void LateUpdate()
        {
            var eyes = Eyes();
            foreach (var tracked in _plates.Values)
            {
                try
                {
                    if (!eyes || !tracked.Ready) { Suspend(tracked); continue; }
                    if (tracked.Player && tracked.Player.isActiveAndEnabled)
                    {
                        var head = tracked.Player.IKTargetHead ? tracked.Player.IKTargetHead : tracked.Player.Head;
                        if (head)
                        {
                            float floor = 0.28f;
                            // If the native nickname remains in use, reserve its own head offset too.
                            if ((!_settings.AllyNames || string.IsNullOrWhiteSpace(tracked.Player.PlayerName)) && tracked.Nickname)
                                floor = Mathf.Max(floor, tracked.Nickname.offsetFromHead.y + 0.08f);
                            tracked.Plate.Pose(head.position + Vector3.up * floor, eyes, _settings.Distance);
                        }
                        else tracked.Plate.Hide();
                    }
                    else if (EnemyVisible(tracked.Enemy))
                    {
                        var refs = tracked.Enemy.references;
                        if (refs == null)
                        { Suspend(tracked); continue; }
                        var bar = refs.healthBar;
                        Vector3 position;
                        if (PanelReadiness.Alive(bar))
                        {
                            var target = bar.followTarget;
                            if (!PanelReadiness.Alive(target))
                            { Suspend(tracked); continue; }
                            // Follow native data even while the bar's own LateUpdate is inactive.
                            position = target.position + Vector3.up * bar.height;
                        }
                        else
                        {
                            float height = 0.28f;
                            // Blind has no native bar, but its head anchor needs the configured offset.
                            // Other enemies retain the usual clearance, regardless of unused bar settings.
                            if (refs.ID == "Beholder Blind")
                            {
                                height = refs.healthBarHeight;
                                if (!float.IsFinite(height) || height <= 0)
                                { Suspend(tracked); continue; }
                            }
                            position = tracked.Enemy.HeadPos + Vector3.up * height;
                        }
                        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z))
                        { Suspend(tracked); continue; }
                        tracked.Plate.Pose(position, eyes, _settings.Distance);
                    }
                    else tracked.Plate.Hide();
                    tracked.SyncName();
                    var native = tracked.Enemy && tracked.Enemy.references != null ? tracked.Enemy.references.healthBar : null;
                    tracked.NativeBar.Sync(native, _settings.Enemies && tracked.Plate.BarVisible);
                }
                catch (Exception error) when (_readiness.Retry(error, "Health plate placement")) { Suspend(tracked); }
            }
        }

        private void Suspend(TrackedPlate tracked)
        {
            tracked.Ready = false;
            tracked.Plate.Hide();
            try { tracked.NativeBar.Restore(); }
            catch (Exception error) when (_readiness.Retry(error, "Native health bar restoration")) { }
            try { tracked.RestoreName(); }
            catch (Exception error) when (_readiness.Retry(error, "Native nickname restoration")) { }
        }

        private void Clear()
        {
            Exception pending = null;
            _removed.Clear();
            foreach (var pair in _plates)
            {
                try { pair.Value.Dispose(); _removed.Add(pair.Key); }
                catch (Exception error) when (_readiness.Retry(error, "Health cleanup")) { pending ??= error; }
            }
            foreach (int id in _removed) _plates.Remove(id);
            _seen.Clear();
            _removed.Clear();
            _nextSample = 0;
            // MainMod retries Stop before restarting or leaving the feature disabled.
            if (pending != null) throw pending;
        }

        public void Reset() { Clear(); _font = null; _nextFontSearch = _nextNicknameSearch = 0; _nicknames = System.Array.Empty<AvatarNickname>(); }
    }
}
