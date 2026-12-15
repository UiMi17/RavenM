using HarmonyLib;

namespace RavenM.Arcade
{
    /// <summary>
    /// Clients do not mutate SaveData during Arcade meta; host snapshots are applied instead
    /// </summary>
    [HarmonyPatch(typeof(SaveData))]
    public class ArcadeSaveDataAuthorityPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetInt))]
        static bool SetIntPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetFloat))]
        static bool SetFloatPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetBool))]
        static bool SetBoolPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetString))]
        static bool SetStringPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetIntArray))]
        static bool SetIntArrayPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetFloatArray))]
        static bool SetFloatArrayPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetBoolArray))]
        static bool SetBoolArrayPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetStringArray))]
        static bool SetStringArrayPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetWeaponEntry))]
        static bool SetWeaponPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetWeaponEntryArray))]
        static bool SetWeaponArrayPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetVehicleInfo))]
        static bool SetVehiclePrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetVehicleInfoArray))]
        static bool SetVehicleArrayPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetMapEntry))]
        static bool SetMapPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetMapEntryArray))]
        static bool SetMapArrayPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveData.SetMapPool))]
        static bool SetMapPoolPrefix() => !ArcadeSession.ShouldBlockClientSaveMutation();
    }
}
