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
    /// Replay host drop outcomes from SaveData
    /// </summary>
    public static class ArcadeDropSync
    {
        public static bool HostDrivenBrake => ArcadeDropRuntime.HostDrivenBrake;

        public static void Reset() => ArcadeDropRuntime.Reset();

        public static void BeginHostDrivenBrake() => ArcadeDropCarousel.BeginHostDrivenBrake();
        public static void NotifyHostCarouselPick() => ArcadeDropCarousel.NotifyHostCarouselPick();
        public static void TryApplyCarouselBrakeFromSave(SaveData save) => ArcadeDropCarousel.TryApplyCarouselBrakeFromSave(save);
        public static void TickHostCarouselAuthority() => ArcadeDropCarousel.TickHostCarouselAuthority();
        public static void TryApplyCarouselLayoutFromSave(SaveData save) => ArcadeDropCarousel.TryApplyCarouselLayoutFromSave(save);
        public static void NotifyHostCarouselPlate(int plateIndex) => ArcadeDropCarousel.NotifyHostCarouselPlate(plateIndex);
        public static void TryApplyCarouselPlateFromSave(SaveData save) => ArcadeDropCarousel.TryApplyCarouselPlateFromSave(save);
        public static bool SnapCarouselToPlate(int plateIndex) => ArcadeDropCarousel.SnapCarouselToPlate(plateIndex);
        public static void HoldGuestSelectPlateUntilHost(ScriptedBehaviour carousel) => ArcadeDropCarousel.HoldGuestSelectPlateUntilHost(carousel);
        public static void TickGuestVehicleAuthority() => ArcadeDropCarousel.TickGuestVehicleAuthority();

        public static void RunHostAuthSpawnCards(ScriptedBehaviour equipmentCategory) => ArcadeDropEquipment.RunHostAuthSpawnCards(equipmentCategory);
        public static void TryPlayHostDraw(SaveData save) => ArcadeDropEquipment.TryPlayHostDraw(save);

        public static void TryApplyVehicleUnlock(SaveData save) => ArcadeDropVehicle.TryApplyVehicleUnlock(save);

        public static void TryApplyReinforcementRoll(SaveData save) => ArcadeDropReinforcements.TryApplyReinforcementRoll(save);

        public static void EnsureDropTargetsActive() => ArcadeDropTargets.EnsureDropTargetsActive();
        public static void EnsureCardRootsActive() => ArcadeDropTargets.EnsureCardRootsActive();
    }
}
