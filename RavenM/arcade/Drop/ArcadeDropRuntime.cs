using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Lua;
using MoonSharp.Interpreter;
using Ravenfield.Campaign;
using Ravenfield.Trigger;
using UnityEngine;
using UnityEngine.Video;

namespace RavenM.Arcade
{
    /// <summary>
    /// Shared drop-sync runtime state and helpers
    /// </summary>
    public static class ArcadeDropRuntime
    {
        internal const string UnsavedWeaponsKey = "UnsavedWeapons";

        internal const string UnlockedVehiclesKey = "UnlockedVehicles";

        internal const string UnsavedReinforcementsKey = "UnsavedReinforcements";

        internal const string ReinforcementsKey = "Reinforcements";

        internal const string CurrentGoldKey = "CurrentGold";

        internal const int BonusGoldAmount = 3;

        internal static readonly AccessTools.FieldRef<ScriptedBehaviour, ScriptEngine> EngineRef =
            AccessTools.FieldRefAccess<ScriptedBehaviour, ScriptEngine>("engine");

        internal static readonly HashSet<char> Vowels = new HashSet<char> { 'A', 'E', 'I', 'O', 'U', 'Y' };

        internal static string lastPlayFingerprint = "";

        internal static float lastPlayDrawAt = -999f;

        internal static bool spawnCardsInFlight;

        internal static WeaponManager.WeaponEntry[] pendingUnsaved;

        internal static string lastVehicleFingerprint = "";

        internal static int lastVehicleGold = int.MinValue;

        internal static GameObject lastVehicleImposter;

        /// <summary>Ignore pre-roll UnlockedVehicles until the carousel shell is active</summary>
        internal static bool vehicleBaselineArmed;

        /// <summary>Unlocked count observed before VehicleManager/carousel was active</summary>
        internal static int preShellUnlockedCount = -1;

        /// <summary>Guest is playing the host-driven carousel brake</summary>
        public static bool HostDrivenBrake { get; internal set; }
        internal static int lastCarouselBrakeSeq = int.MinValue;
        internal static int lastCarouselPlateSeq = int.MinValue;
        /// <summary>Host SelectPlate index (1..N_PLATES), or -1 if unknown</summary>
        internal static int hostPlateIndex = -1;

        internal const string CarouselBrakeSeqKey = "RavenMCarouselBrake";
        internal const string CarouselPlateSeqKey = "RavenMCarouselPlateSeq";
        internal const string CarouselPlateIndexKey = "RavenMCarouselPlate";
        internal const string CarouselLayoutSeqKey = "RavenMCarouselLayoutSeq";
        internal const string CarouselLayoutKey = "RavenMCarouselLayout";
        internal const string CarouselAngleMilliKey = "RavenMCarouselAngleMilli";
        internal const string CarouselSpeedMilliKey = "RavenMCarouselSpeedMilli";
        internal const int NPlates = 9;
        internal const float RadiansBetweenPlates = (2f * Mathf.PI) / NPlates;
        internal const float RatchetCenter = 0.25f;
        internal const float KinematicPushInterval = 0.2f;

        internal static int lastCarouselLayoutSeq = int.MinValue;
        internal static int lastHostNotifiedPlate = -1;
        internal static string lastHostPushedLayout = "";
        internal static string lastHostLayoutPayload = "";
        internal static float lastKinematicPushTime = -999f;
        internal static int lastHostAngleMilli = int.MinValue;
        internal static int lastHostSpeedMilli = int.MinValue;
        internal static int lastGuestAppliedAngleMilli = int.MinValue;
        internal static int lastGuestAppliedSpeedMilli = int.MinValue;

        internal static int lastUnsavedReinforcements = int.MinValue;
        internal static int lastReinforcementsTotal = int.MinValue;
        internal static bool reinfButtonsShown;

        public static void Reset()
        {
            lastPlayFingerprint = "";
            lastPlayDrawAt = -999f;
            spawnCardsInFlight = false;
            pendingUnsaved = null;
            lastVehicleFingerprint = "";
            lastVehicleGold = int.MinValue;
            lastVehicleImposter = null;
            vehicleBaselineArmed = false;
            preShellUnlockedCount = -1;
            HostDrivenBrake = false;
            lastCarouselBrakeSeq = int.MinValue;
            lastCarouselPlateSeq = int.MinValue;
            lastCarouselLayoutSeq = int.MinValue;
            hostPlateIndex = -1;
            lastHostNotifiedPlate = -1;
            lastHostPushedLayout = "";
            lastHostLayoutPayload = "";
            lastKinematicPushTime = -999f;
            lastHostAngleMilli = int.MinValue;
            lastHostSpeedMilli = int.MinValue;
            lastGuestAppliedAngleMilli = int.MinValue;
            lastGuestAppliedSpeedMilli = int.MinValue;
            lastUnsavedReinforcements = int.MinValue;
            lastReinforcementsTotal = int.MinValue;
            reinfButtonsShown = false;
        }

        internal static void SendGlobalSignal(string name)
        {
            if (string.IsNullOrEmpty(name))
                return;
            try
            {
                TriggerScriptedSignal.SendGlobalNamedSignal(name);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] signal '{name}': {ex.Message}");
            }
        }

        internal static int SafeGetInt(SaveData save, string key, int fallback)
        {
            try
            {
                if (save != null && save.HasInteger(key))
                    return save.GetInteger(key);
            }
            catch { /* ignore */ }
            return fallback;
        }
    }
}
