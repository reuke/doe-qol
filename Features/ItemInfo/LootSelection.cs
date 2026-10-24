using System;
using HarmonyLib;
using Il2Cpp;
using Il2CppPhoton.Pun;
using DoeQol.UI;

namespace DoeQol.Features.ItemInfo
{
    // Observe accepted native difficulty updates even while LootInfo is off.
    // A UI repaint alone is not evidence: it can reuse the previous mission's value.
    internal static class LootSelection
    {
        internal readonly record struct Scope(IntPtr Scanner, IntPtr Room, int Host, int Seed);
        private static Scope _confirmedScope;
        private static int _confirmedDifficulty = -1;
        private static string _source;
        private static HarmonyLib.Harmony _patches;
        private static readonly PanelReadiness Readiness = new();
        public static int Revision { get; private set; }

        public static void Initialize()
        {
            _patches = new HarmonyLib.Harmony("DOE-QOL.LootSelection");
            _patches.Patch(AccessTools.Method(typeof(DungeonScanner), nameof(DungeonScanner.RPC_SetDifficulty)),
                postfix: new HarmonyMethod(typeof(LootSelection), nameof(Confirm)));
            _patches.Patch(AccessTools.Method(typeof(DungeonScanner), nameof(DungeonScanner.UpdateConsolesForDifficulty)),
                postfix: new HarmonyMethod(typeof(LootSelection), nameof(Reconcile)));
            _patches.Patch(AccessTools.Method(typeof(DungeonScanner), nameof(DungeonScanner.UpdateConsoleState)),
                prefix: new HarmonyMethod(typeof(LootSelection), nameof(BeforeConsoleState)),
                postfix: new HarmonyMethod(typeof(LootSelection), nameof(AfterConsoleState)));
            foreach (string method in new[] { nameof(DungeonScanner.SyncInitialState),
                nameof(DungeonScanner.SetData), nameof(DungeonScanner.InitMissionData) })
                _patches.Patch(AccessTools.Method(typeof(DungeonScanner), method),
                    prefix: new HarmonyMethod(typeof(LootSelection), nameof(DataChanging)),
                    postfix: new HarmonyMethod(typeof(LootSelection), nameof(Reconcile)));
            _patches.Patch(AccessTools.Method(typeof(DungeonScanner), nameof(DungeonScanner.RPC_MissionLaunch)),
                prefix: new HarmonyMethod(typeof(LootSelection), nameof(BeforeLaunch)),
                postfix: new HarmonyMethod(typeof(LootSelection), nameof(Reconcile)));
            _patches.Patch(AccessTools.Method(typeof(DungeonScanner), nameof(DungeonScanner.RPC_SyncSelectedMission)),
                prefix: new HarmonyMethod(typeof(LootSelection), nameof(BeforeSelection)));
            _patches.Patch(AccessTools.Method(typeof(DungeonScanner), nameof(DungeonScanner.OnMasterClientSwitched)),
                prefix: new HarmonyMethod(typeof(LootSelection), nameof(Invalidate)));
        }

        private static bool SameSession(Scope a, Scope b) =>
            a.Scanner == b.Scanner && a.Room == b.Room && a.Host == b.Host;

        // Capture identity before activation, mission data and console objects finish
        // loading. Seed -1 is pending, never a renderable mission or a wildcard.
        private static bool TryScope(DungeonScanner scanner, out Scope scope, out string reason, bool ready = true)
        {
            scope = default;
            reason = "scanner or room not ready";
            var room = PhotonNetwork.CurrentRoom;
            if (!scanner || scanner != DungeonScanner.Instance || room == null || room.MasterClientId <= 0) return false;
            scope = new Scope(scanner.Pointer, room.Pointer, room.MasterClientId, -1);
            if (ready)
            {
                reason = "scanner not activated or rebuilding";
                if (!scanner.isActiveAndEnabled || !scanner.IsActivated || scanner.regeneratingDungeonSeeds ||
                    scanner.masterClientIsSwitching) return false;
            }

            int seed = -1;
            reason = "host mission not ready";
            try
            {
                if (scanner.launchState == DungeonScanner.LaunchState.Undefined)
                {
                    // GetMissionDungeonSeed cleans the game's selectedList; read it instead.
                    var selections = scanner.selectedList;
                    if (selections == null) return !ready;
                    for (int i = 0; i < selections.Count; i++)
                    {
                        var entry = selections[i];
                        if (!entry.Item2 || !entry.Item2.IsMasterClient) continue;
                        if (seed != -1 && seed != entry.Item1) return !ready;
                        seed = entry.Item1;
                    }
                }
                else if (scanner.launchState is DungeonScanner.LaunchState.Waiting or
                    DungeonScanner.LaunchState.CountdownStarted or DungeonScanner.LaunchState.Teleporting)
                {
                    // Launch freezes the mission independently of hover/selection UI.
                    var launched = scanner.selectedDungeon;
                    if (launched == null) return !ready;
                    seed = launched.seed;
                }
                else return false;
            }
            catch (Exception error) when (Readiness.Retry(error, "Dungeon mission observation"))
            {
                // Keep the accepted event pending; never render this partial identity.
                return !ready;
            }
            if (seed == -1 && ready) return false;
            scope = scope with { Seed = seed };
            reason = null;
            return true;
        }

        public static bool TryRead(DungeonScanner scanner, out DungeonScanner.Dungeon dungeon, out int difficulty, out Scope scope,
            out string reason)
        {
            dungeon = null;
            difficulty = (int)GameManager.DifficultyTier;
            bool ready = TryScope(scanner, out scope, out reason);
            if (_confirmedDifficulty >= 0 && (difficulty != _confirmedDifficulty ||
                scope.Scanner == IntPtr.Zero || !SameSession(scope, _confirmedScope))) Reset();
            if (!ready) return false;
            if (scanner.launchState != DungeonScanner.LaunchState.Undefined) dungeon = scanner.selectedDungeon;
            else
            {
                var missions = scanner.dungeonData;
                reason = "mission details not ready";
                if (missions == null) return false;
                for (int i = 0; i < missions.Count; i++)
                {
                    var mission = missions[i];
                    if (mission != null && mission.seed == scope.Seed) { dungeon = mission; break; }
                }
            }
            reason = dungeon == null ? "mission details not ready" : "mission does not use ordinary loot";
            if (!Supported(dungeon)) return false;
            // The event can precede activation or arrival of the selected mission.
            // Bind a pending observation once, in the same room/scanner/host session.
            if (_confirmedDifficulty == difficulty && _confirmedScope.Seed == -1 && SameSession(_confirmedScope, scope))
                SetConfirmed(scope, difficulty, _source);
            reason = IsConfirmed(scope, dungeon, difficulty) ? null : "current difficulty not confirmed";
            return reason == null;
        }

        private static bool IsConfirmed(Scope scope, DungeonScanner.Dungeon dungeon, int difficulty)
        {
            if (difficulty < 0 || difficulty > 6) return false;
            int fixedTier = (int)dungeon.difficultyTier;
            if (fixedTier != -1) return fixedTier == difficulty;
            return PhotonNetwork.IsMasterClient ||
                (_confirmedDifficulty == difficulty && _confirmedScope == scope);
        }

        private static bool Supported(DungeonScanner.Dungeon dungeon) => dungeon != null &&
            dungeon.realm is not (DungeonScanner.ScannerRealm.Tutorial or DungeonScanner.ScannerRealm.Crypts) &&
            dungeon.gameMode != GameMode.Sandbox;

        // Recheck identity once before rendering, without searching scene objects or dungeonData.
        public static bool IsCurrent(DungeonScanner scanner, DungeonScanner.Dungeon dungeon, int difficulty, Scope expected) =>
            Supported(dungeon) && TryScope(scanner, out var scope, out _) && scope == expected && scope.Seed == dungeon.seed &&
            (scanner.launchState == DungeonScanner.LaunchState.Undefined ||
                scanner.selectedDungeon != null && scanner.selectedDungeon.Pointer == dungeon.Pointer) &&
            (int)GameManager.DifficultyTier == difficulty && IsConfirmed(scope, dungeon, difficulty);

        private static void Confirm(DungeonScanner __instance)
        {
            Observe(__instance, "RPC");
        }

        private static void Observe(DungeonScanner scanner, string source)
        {
            try
            {
                // Read the accepted value: native code can replace the RPC argument
                // with a mission's fixed tier before updating all consoles.
                int difficulty = (int)GameManager.DifficultyTier;
                if (!scanner || scanner != DungeonScanner.Instance) return;
                if (difficulty < 0 || difficulty > 6 || !TryScope(scanner, out var scope, out _, ready: false))
                { Reset(); return; }
                SetConfirmed(scope, difficulty, source);
            }
            catch (Exception error) { ObserveFailure(error); }
        }

        private static void BeforeConsoleState(DungeonScanner __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance && __instance == DungeonScanner.Instance) __state = __instance.calculateDefaultDifficulty;
            }
            catch (Exception error) { ObserveFailure(error); }
        }

        private static void AfterConsoleState(DungeonScanner __instance, bool __state)
        {
            try
            {
                if (!__instance || __instance != DungeonScanner.Instance) return;
                // Native code clears this flag only after applying a newly calculated
                // default (or the mission's fixed tier), not when merely repainting UI.
                if (__state && !__instance.calculateDefaultDifficulty) Observe(__instance, "native default");
                else Reconcile(__instance);
            }
            catch (Exception error) { ObserveFailure(error); }
        }

        private static void Reconcile(DungeonScanner __instance)
        {
            try
            {
                if (_confirmedDifficulty < 0 || !__instance || __instance != DungeonScanner.Instance) return;
                if ((int)GameManager.DifficultyTier != _confirmedDifficulty) { Reset(); return; }
                if (!TryScope(__instance, out var scope, out string reason, ready: false)) return;
                if (!SameSession(scope, _confirmedScope)) { Reset(); return; }
                // Losing a known selection is a real boundary, unlike missing
                // activation/catalogue/UI data. The next selection recalculates its default.
                if (scope.Seed == -1)
                {
                    if (reason == null && __instance.launchState == DungeonScanner.LaunchState.Undefined &&
                        __instance.calculateDefaultDifficulty && _confirmedScope.Seed != -1)
                        Reset();
                    return;
                }
                // A native console update may deliberately carry the accepted global
                // difficulty to another mission. Do not do this from the polling reader.
                SetConfirmed(scope, _confirmedDifficulty, _source);
            }
            catch (Exception error) { ObserveFailure(error); }
        }

        private static void ObserveFailure(Exception error)
        {
            Reset();
            if (!Readiness.Retry(error, "Dungeon difficulty observation"))
                MelonLoader.MelonLogger.Error("Dungeon difficulty observation failed: " + error);
        }

        private static void SetConfirmed(Scope scope, int difficulty, string source)
        {
            if (_confirmedScope != scope || _confirmedDifficulty != difficulty) Revision++;
            _confirmedScope = scope;
            _confirmedDifficulty = difficulty;
            _source = source;
        }

        private static void DataChanging(DungeonScanner __instance)
        {
            // SetData replaces Dungeon instances, but its packet has no difficulty.
            // Invalidate rendered objects without throwing away an RPC that arrived first.
            try { if (__instance && __instance == DungeonScanner.Instance) Revision++; }
            catch (Exception error) { ObserveFailure(error); }
        }

        private static void BeforeLaunch(DungeonScanner __instance, bool __1, bool __2)
        {
            DataChanging(__instance);
            if (!__1 && __2) Invalidate(__instance);
        }

        private static void BeforeSelection(DungeonScanner __instance, int __0, int __1, bool __2)
        {
            try
            {
                if (__2 || !__instance || __instance != DungeonScanner.Instance ||
                    __instance.launchState != DungeonScanner.LaunchState.Undefined) return;
                var player = AvatarPlayer.Find(__0);
                if (!player || !player.IsMasterClient) return;
                // A delayed unvote for another seed does not remove the current choice.
                if (TryScope(__instance, out var scope, out _, ready: false) && scope.Seed != -1 && scope.Seed != __1) return;
                Invalidate(__instance);
            }
            catch (Exception error) { ObserveFailure(error); }
        }

        public static string Evidence => _source ?? "none";
        public static void Reset()
        {
            if (_confirmedDifficulty >= 0) Revision++;
            _confirmedScope = default; _confirmedDifficulty = -1; _source = null;
        }
        private static void Invalidate(DungeonScanner __instance)
        {
            try
            {
                if (!__instance || __instance != DungeonScanner.Instance) return;
                Revision++;
                Reset();
            }
            catch (Exception error) { ObserveFailure(error); }
        }
        public static void Stop() { _patches?.UnpatchSelf(); Reset(); }
    }
}
