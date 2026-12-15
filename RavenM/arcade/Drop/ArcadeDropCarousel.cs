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
    /// Host-driven vehicle carousel brake, layout, and plate sync
    /// </summary>
    public static class ArcadeDropCarousel
    {
        /// <summary>
        /// Start guest carousel brake from host carousel_pick
        /// </summary>
        public static void BeginHostDrivenBrake()
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;

            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("SelectPlate")
                ?? ArcadeLuaFind.FindWithMethod("PrintPlateText");
            if (carousel == null)
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] host-driven brake: carousel not ready");
                return;
            }

            try
            {
                if (carousel.gameObject == null || !carousel.gameObject.activeInHierarchy)
                {
                    Plugin.logger.LogInfo("[ArcadeDropSync] host-driven brake: carousel inactive");
                    return;
                }
            }
            catch
            {
                return;
            }

            ArcadeDropRuntime.HostDrivenBrake = true;
            if (!string.IsNullOrEmpty(ArcadeDropRuntime.lastHostLayoutPayload))
                ApplyHostPlateLayout(ArcadeDropRuntime.lastHostLayoutPayload);

            ArcadeLuaFind.SetSelfBool(carousel, "applyBrakes", true);
            ArcadeLuaFind.SetSelfBool(carousel, "allowApplyBrakes", false);
            ArcadeLuaFind.SetSelfBool(carousel, "hasSelection", false);
            ArcadeLuaFind.SetSelfBool(carousel, "flyIn", false);

            if (ArcadeDropRuntime.lastHostAngleMilli != int.MinValue || ArcadeDropRuntime.lastHostSpeedMilli != int.MinValue)
                ApplyHostKinematicsToCarousel(carousel, ArcadeDropRuntime.lastHostAngleMilli, ArcadeDropRuntime.lastHostSpeedMilli, force: true);

            Plugin.logger.LogInfo("[ArcadeDropSync] host-driven brake started");
        }

        /// <summary>
        /// Stamp host carousel brake seq into SaveData for Meta
        /// </summary>
        public static void NotifyHostCarouselPick()
        {
            if (!ArcadeSession.MetaSyncActive)
                return;
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return;
            try
            {
                if (!CampaignState.HasActiveCampaign())
                    return;
                var save = CampaignState.GetSaveData();
                if (save == null)
                    return;

                var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                    ?? ArcadeLuaFind.FindWithMethod("SelectPlate");
                int angleMilli = 0;
                int speedMilli = 0;
                if (carousel != null)
                    TryReadCarouselKinematics(carousel, out angleMilli, out speedMilli);

                int next = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselBrakeSeqKey, 0) + 1;
                bool prev = ArcadeSession.AllowLocalSaveMutations;
                ArcadeSession.AllowLocalSaveMutations = true;
                try
                {
                    save.StoreInteger(ArcadeDropRuntime.CarouselBrakeSeqKey, next);
                    save.StoreInteger(ArcadeDropRuntime.CarouselAngleMilliKey, angleMilli);
                    save.StoreInteger(ArcadeDropRuntime.CarouselSpeedMilliKey, speedMilli);
                }
                finally
                {
                    ArcadeSession.AllowLocalSaveMutations = prev;
                }
                ArcadeDropRuntime.lastKinematicPushTime = Time.unscaledTime;
                ArcadeMetaNet.PushFullSnapshotNow();
                Plugin.logger.LogInfo(
                    $"[ArcadeDropSync] host carousel_pick seq={next} angleMilli={angleMilli} speedMilli={speedMilli}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] NotifyHostCarouselPick: {ex.Message}");
            }
        }

        /// <summary>Apply host carousel brake seq from Meta SaveData</summary>
        public static void TryApplyCarouselBrakeFromSave(SaveData save)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;

            TryApplyCarouselLayoutFromSave(save);

            int seq = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselBrakeSeqKey, 0);
            if (seq > 0 && seq != ArcadeDropRuntime.lastCarouselBrakeSeq)
            {
                ArcadeDropRuntime.lastCarouselBrakeSeq = seq;
                ArcadeDropRuntime.hostPlateIndex = -1;
                CacheHostKinematicsFromSave(save);
                BeginHostDrivenBrake();
            }
            else if (ArcadeDropRuntime.HostDrivenBrake)
            {
                CacheHostKinematicsFromSave(save);
                ApplyHostKinematicsFromCache();
            }

            TryApplyCarouselPlateFromSave(save);
        }

        /// <summary>
        /// Poll host carousel selection and push plate layout over Meta
        /// </summary>
        public static void TickHostCarouselAuthority()
        {
            if (!ArcadeSession.MetaSyncActive)
                return;
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;

            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("SelectPlate");
            if (carousel == null)
                return;
            try
            {
                if (carousel.gameObject == null || !carousel.gameObject.activeInHierarchy)
                    return;
            }
            catch
            {
                return;
            }

            string layout = EncodePlateLayout(carousel);
            if (!string.IsNullOrEmpty(layout) && layout != ArcadeDropRuntime.lastHostPushedLayout)
            {
                NotifyHostCarouselLayout(layout);
                ArcadeDropRuntime.lastHostPushedLayout = layout;
                ArcadeDropRuntime.lastHostNotifiedPlate = -1;
            }

            DynValue hasSel = ArcadeLuaFind.GetSelfField(carousel, "hasSelection");
            bool selected = hasSel != null && hasSel.Type == DataType.Boolean && hasSel.Boolean;

            DynValue brakes = ArcadeLuaFind.GetSelfField(carousel, "applyBrakes");
            bool braking = brakes != null && brakes.Type == DataType.Boolean && brakes.Boolean;
            if (braking && !selected && Time.unscaledTime - ArcadeDropRuntime.lastKinematicPushTime >= ArcadeDropRuntime.KinematicPushInterval)
            {
                StampHostCarouselKinematics(carousel);
                ArcadeDropRuntime.lastKinematicPushTime = Time.unscaledTime;
            }

            if (!selected)
                return;

            DynValue idx = ArcadeLuaFind.GetSelfField(carousel, "currentPlateIndex");
            if (idx == null || idx.Type != DataType.Number)
                return;
            int plateIndex = (int)idx.Number;
            if (plateIndex < 1 || plateIndex > ArcadeDropRuntime.NPlates)
                return;
            if (plateIndex == ArcadeDropRuntime.lastHostNotifiedPlate)
                return;

            ArcadeDropRuntime.lastHostNotifiedPlate = plateIndex;
            NotifyHostCarouselPlate(plateIndex);
        }

        internal static void StampHostCarouselKinematics(ScriptedBehaviour carousel)
        {
            try
            {
                if (!CampaignState.HasActiveCampaign())
                    return;
                var save = CampaignState.GetSaveData();
                if (save == null)
                    return;
                if (!TryReadCarouselKinematics(carousel, out int angleMilli, out int speedMilli))
                    return;

                bool prev = ArcadeSession.AllowLocalSaveMutations;
                ArcadeSession.AllowLocalSaveMutations = true;
                try
                {
                    save.StoreInteger(ArcadeDropRuntime.CarouselAngleMilliKey, angleMilli);
                    save.StoreInteger(ArcadeDropRuntime.CarouselSpeedMilliKey, speedMilli);
                }
                finally
                {
                    ArcadeSession.AllowLocalSaveMutations = prev;
                }
                ArcadeMetaNet.PushFullSnapshotNow();
                Plugin.logger.LogInfo(
                    $"[ArcadeDropSync] host kinematics angleMilli={angleMilli} speedMilli={speedMilli}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] StampHostCarouselKinematics: {ex.Message}");
            }
        }

        internal static bool TryReadCarouselKinematics(ScriptedBehaviour carousel, out int angleMilli, out int speedMilli)
        {
            angleMilli = 0;
            speedMilli = 0;
            DynValue angle = ArcadeLuaFind.GetSelfField(carousel, "currentAngle");
            DynValue speed = ArcadeLuaFind.GetSelfField(carousel, "turnSpeed");
            if (angle == null || angle.Type != DataType.Number)
                return false;
            if (speed == null || speed.Type != DataType.Number)
                return false;
            angleMilli = (int)Math.Round(angle.Number * 1000.0);
            speedMilli = (int)Math.Round(speed.Number * 1000.0);
            return true;
        }

        internal static void CacheHostKinematicsFromSave(SaveData save)
        {
            if (save == null)
                return;
            if (save.HasInteger(ArcadeDropRuntime.CarouselAngleMilliKey))
                ArcadeDropRuntime.lastHostAngleMilli = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselAngleMilliKey, ArcadeDropRuntime.lastHostAngleMilli);
            if (save.HasInteger(ArcadeDropRuntime.CarouselSpeedMilliKey))
                ArcadeDropRuntime.lastHostSpeedMilli = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselSpeedMilliKey, ArcadeDropRuntime.lastHostSpeedMilli);
        }

        internal static void ApplyHostKinematicsFromCache()
        {
            if (ArcadeDropRuntime.lastHostAngleMilli == int.MinValue && ArcadeDropRuntime.lastHostSpeedMilli == int.MinValue)
                return;
            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("SelectPlate");
            if (carousel == null)
                return;
            ApplyHostKinematicsToCarousel(carousel, ArcadeDropRuntime.lastHostAngleMilli, ArcadeDropRuntime.lastHostSpeedMilli, force: false);
        }

        internal static void ApplyHostKinematicsToCarousel(
            ScriptedBehaviour carousel, int angleMilli, int speedMilli, bool force)
        {
            if (!force
                && angleMilli == ArcadeDropRuntime.lastGuestAppliedAngleMilli
                && speedMilli == ArcadeDropRuntime.lastGuestAppliedSpeedMilli)
                return;

            float angle = angleMilli == int.MinValue ? 0f : angleMilli / 1000f;
            float speed = speedMilli == int.MinValue ? 0f : speedMilli / 1000f;

            int ratchetIndex = Mathf.FloorToInt(angle / ArcadeDropRuntime.RadiansBetweenPlates);
            float ratchet = ratchetIndex * ArcadeDropRuntime.RadiansBetweenPlates;
            int plateIndex = ((ratchetIndex % ArcadeDropRuntime.NPlates) + ArcadeDropRuntime.NPlates) % ArcadeDropRuntime.NPlates + 1;

            ArcadeLuaFind.SetSelfNumber(carousel, "currentAngle", angle);
            ArcadeLuaFind.SetSelfNumber(carousel, "turnSpeed", speed);
            ArcadeLuaFind.SetSelfNumber(carousel, "currentRatchet", ratchet);
            ArcadeLuaFind.SetSelfNumber(carousel, "currentPlateIndex", plateIndex);

            if (TryGetUnityTransform(ArcadeLuaFind.GetSelfField(carousel, "carousel"), out Transform carTr)
                || TryGetNamedCarouselTransform(carousel, out carTr))
            {
                try
                {
                    carTr.localEulerAngles = new Vector3(angle * Mathf.Rad2Deg, 0f, 0f);
                }
                catch { /* ignore */ }
            }

            ArcadeDropRuntime.lastGuestAppliedAngleMilli = angleMilli;
            ArcadeDropRuntime.lastGuestAppliedSpeedMilli = speedMilli;
            Plugin.logger.LogInfo(
                $"[ArcadeDropSync] guest kinematics angle={angle:F3} speed={speed:F3} plate={plateIndex}");
        }

        internal static void NotifyHostCarouselLayout(string layout)
        {
            try
            {
                if (!CampaignState.HasActiveCampaign())
                    return;
                var save = CampaignState.GetSaveData();
                if (save == null)
                    return;
                int next = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselLayoutSeqKey, 0) + 1;
                bool prev = ArcadeSession.AllowLocalSaveMutations;
                ArcadeSession.AllowLocalSaveMutations = true;
                try
                {
                    save.StoreInteger(ArcadeDropRuntime.CarouselLayoutSeqKey, next);
                    save.StoreString(ArcadeDropRuntime.CarouselLayoutKey, layout);
                }
                finally
                {
                    ArcadeSession.AllowLocalSaveMutations = prev;
                }
                ArcadeMetaNet.PushFullSnapshotNow();
                Plugin.logger.LogInfo($"[ArcadeDropSync] host plate layout seq={next} len={layout.Length}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] NotifyHostCarouselLayout: {ex.Message}");
            }
        }

        public static void TryApplyCarouselLayoutFromSave(SaveData save)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            int seq = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselLayoutSeqKey, 0);
            if (seq <= 0 || seq == ArcadeDropRuntime.lastCarouselLayoutSeq)
                return;

            string layout = null;
            try
            {
                if (save != null && save.HasString(ArcadeDropRuntime.CarouselLayoutKey))
                    layout = save.GetString(ArcadeDropRuntime.CarouselLayoutKey);
            }
            catch { /* ignore */ }

            if (string.IsNullOrEmpty(layout))
                return;

            ArcadeDropRuntime.hostPlateIndex = -1;

            if (!ApplyHostPlateLayout(layout))
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] host plate layout pending (carousel not ready)");
                return;
            }

            ArcadeDropRuntime.lastCarouselLayoutSeq = seq;
            Plugin.logger.LogInfo($"[ArcadeDropSync] guest applied host plate layout seq={seq}");
        }

        /// <summary>
        /// Encode host plates as category,tierOrdinal,bonus|
        /// </summary>
        internal static string EncodePlateLayout(ScriptedBehaviour carousel)
        {
            try
            {
                DynValue plates = ArcadeLuaFind.GetSelfField(carousel, "plates");
                if (plates == null || plates.Type != DataType.Table)
                    return null;

                var sb = new StringBuilder(ArcadeDropRuntime.NPlates * 16);
                for (int i = 1; i <= ArcadeDropRuntime.NPlates; i++)
                {
                    DynValue plate = plates.Table.Get(i);
                    if (plate == null || plate.Type == DataType.Nil)
                        return null;

                    if (!TryReadPlateCategory(plate, out string cat, out int tierOrd, out bool bonus))
                        return null;

                    if (i > 1)
                        sb.Append('|');
                    sb.Append(cat).Append(',').Append(tierOrd).Append(',').Append(bonus ? '1' : '0');
                }

                return sb.ToString();
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] EncodePlateLayout: {ex.Message}");
                return null;
            }
        }

        internal static bool TryReadPlateCategory(DynValue plate, out string category, out int tierOrdinal, out bool bonus)
        {
            category = null;
            tierOrdinal = 0;
            bonus = false;

            Table plateTable = null;
            if (plate.Type == DataType.Table)
                plateTable = plate.Table;
            else if (plate.Type == DataType.UserData && plate.UserData?.Object is Table t)
                plateTable = t;
            if (plateTable == null)
                return false;

            DynValue bonusDv = plateTable.Get("hasBonusGold");
            if (bonusDv != null && bonusDv.Type == DataType.Boolean)
                bonus = bonusDv.Boolean;

            DynValue catDv = plateTable.Get("category");
            if (catDv == null)
                return false;

            Table catTable = null;
            if (catDv.Type == DataType.Table)
                catTable = catDv.Table;
            else if (catDv.Type == DataType.UserData && catDv.UserData?.Object is Table ct)
                catTable = ct;
            if (catTable == null)
                return false;

            DynValue nameDv = catTable.Get("category");
            if (nameDv == null || nameDv.Type != DataType.String)
                return false;
            category = nameDv.String;

            DynValue tierDv = catTable.Get("tier");
            if (tierDv == null)
                return false;
            if (tierDv.Type == DataType.UserData && tierDv.UserData?.Object is RarityTier rt)
                tierOrdinal = (int)rt;
            else if (tierDv.Type == DataType.Number)
                tierOrdinal = (int)tierDv.Number;
            else if (tierDv.UserData?.Object != null && tierDv.UserData.Object.GetType().IsEnum)
                tierOrdinal = Convert.ToInt32(tierDv.UserData.Object);
            else
                return false;

            return !string.IsNullOrEmpty(category);
        }

        internal static bool ApplyHostPlateLayout(string layout)
        {
            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("SpawnPlate")
                ?? ArcadeLuaFind.FindWithMethod("SelectPlate");
            if (carousel == null)
                return false;
            try
            {
                if (carousel.gameObject == null || !carousel.gameObject.activeInHierarchy)
                    return false;
            }
            catch
            {
                return false;
            }

            string[] parts = layout.Split('|');
            if (parts.Length != ArcadeDropRuntime.NPlates)
                return false;

            var engine = ArcadeDropRuntime.EngineRef(carousel);
            if (engine == null)
                return false;

            bool prevRebuild = ArcadeSession.AllowHostUiRebuild;
            ArcadeSession.AllowHostUiRebuild = true;
            try
            {
                try
                {
                    carousel.Call("RemoveExistingPlates", Array.Empty<object>());
                }
                catch (Exception ex)
                {
                    Plugin.logger.LogWarning($"[ArcadeDropSync] RemoveExistingPlates: {ex.Message}");
                    return false;
                }

                DynValue plates = ArcadeLuaFind.GetSelfField(carousel, "plates");
                if (plates == null || plates.Type != DataType.Table)
                {
                    plates = engine.CreateTable(Array.Empty<DynValue>());
                    if (plates == null || plates.Type != DataType.Table)
                        return false;
                    ArcadeLuaFind.SetSelfField(carousel, "plates", plates);
                }

                if (TryGetUnityTransform(ArcadeLuaFind.GetSelfField(carousel, "carousel"), out Transform carTr)
                    || TryGetNamedCarouselTransform(carousel, out carTr))
                {
                    try { carTr.gameObject.SetActive(true); }
                    catch { /* ignore */ }
                }

                int spawned = 0;
                for (int i = 0; i < ArcadeDropRuntime.NPlates; i++)
                {
                    string[] fields = parts[i].Split(',');
                    if (fields.Length < 3)
                        return false;
                    string catName = fields[0];
                    if (!int.TryParse(fields[1], out int tierOrd))
                        return false;
                    bool bonus = fields[2] == "1";
                    var tier = (RarityTier)Mathf.Clamp(tierOrd, 0, 2);

                    DynValue catDyn = BuildCategoryDyn(engine, catName, tier);
                    if (catDyn == null)
                    {
                        Plugin.logger.LogWarning($"[ArcadeDropSync] SpawnPlate build category failed i={i + 1}");
                        return false;
                    }

                    object catArg = catDyn.Type == DataType.Table ? (object)catDyn.Table : catDyn;
                    float angleRad = i * ArcadeDropRuntime.RadiansBetweenPlates;
                    DynValue plate;
                    try
                    {
                        plate = carousel.Call("SpawnPlate", new object[] { angleRad, catArg, bonus });
                    }
                    catch (Exception ex)
                    {
                        Plugin.logger.LogWarning($"[ArcadeDropSync] SpawnPlate {i + 1}: {ex.Message}");
                        return false;
                    }

                    if (plate == null || plate.IsNil() || plate.Type != DataType.Table)
                    {
                        Plugin.logger.LogWarning($"[ArcadeDropSync] SpawnPlate {i + 1} returned nil");
                        return false;
                    }

                    plates.Table.Set(i + 1, plate);
                    spawned++;
                }

                if (!ArcadeDropRuntime.HostDrivenBrake)
                {
                    ArcadeLuaFind.SetSelfBool(carousel, "applyBrakes", false);
                    ArcadeLuaFind.SetSelfNumber(carousel, "stopAngle", 0);
                    ArcadeLuaFind.SetSelfNumber(carousel, "turnSpeed", 0);
                    ArcadeLuaFind.SetSelfNumber(carousel, "currentAngle", 0);
                    ArcadeLuaFind.SetSelfNumber(carousel, "currentRatchet", 0);
                    ArcadeLuaFind.SetSelfNumber(carousel, "currentPlateIndex", 1);
                    ArcadeLuaFind.SetSelfBool(carousel, "hasSelection", false);
                    ArcadeLuaFind.SetSelfBool(carousel, "isMoving", false);
                    ArcadeLuaFind.SetSelfBool(carousel, "allowApplyBrakes", false);
                    ArcadeLuaFind.SetSelfBool(carousel, "flyOut", false);
                    ArcadeLuaFind.SetSelfBool(carousel, "spinVehicle", false);
                }

                ArcadeDropRuntime.lastHostLayoutPayload = layout;
                string encoded = EncodePlateLayout(carousel);
                if (string.Equals(encoded, layout, StringComparison.Ordinal))
                    Plugin.logger.LogInfo($"[ArcadeDropSync] rebuilt plates={spawned} layout verify OK");
                else
                    Plugin.logger.LogWarning(
                        $"[ArcadeDropSync] rebuilt plates={spawned} layout verify MISMATCH got='{encoded}' want='{layout}'");
                return spawned == ArcadeDropRuntime.NPlates;
            }
            finally
            {
                ArcadeSession.AllowHostUiRebuild = prevRebuild;
            }
        }

        internal static DynValue BuildCategoryDyn(ScriptEngine engine, string category, RarityTier tier)
        {
            try
            {
                DynValue tableDv = engine.CreateTable(Array.Empty<DynValue>());
                if (tableDv == null || tableDv.Type != DataType.Table)
                    return null;
                tableDv.Table.Set("category", DynValue.NewString(category));
                tableDv.Table.Set("tier", engine.CreateDynValue(tier));
                return tableDv;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] BuildCategoryDyn: {ex.Message}");
                return null;
            }
        }

        internal static void ApplyPlateMaterials(DynValue plate, DynValue mats, bool bonus)
        {
            if (plate.Type != DataType.Table || mats == null)
                return;

            try
            {
                object front = null;
                object back = null;
                if (mats.Type == DataType.Table)
                {
                    var f = mats.Table.Get("front");
                    var b = mats.Table.Get("back");
                    if (f != null && f.Type == DataType.UserData)
                        front = f.UserData.Object;
                    if (b != null && b.Type == DataType.UserData)
                        back = b.UserData.Object;
                }

                DynValue renderer = plate.Table.Get("renderer");
                DynValue backRenderer = plate.Table.Get("backRenderer");
                if (front is Material fm && renderer != null && renderer.Type == DataType.UserData
                    && renderer.UserData.Object is MeshRenderer mr && mr != null)
                    mr.material = fm;
                if (back is Material bm && backRenderer != null && backRenderer.Type == DataType.UserData
                    && backRenderer.UserData.Object is MeshRenderer bmr && bmr != null)
                    bmr.material = bm;

                DynValue goDv = plate.Table.Get("gameObject");
                if (goDv != null && goDv.Type == DataType.UserData && goDv.UserData.Object is GameObject plateGo
                    && plateGo != null)
                {
                    var ps = plateGo.GetComponentInChildren<ParticleSystem>(true);
                    if (ps != null)
                        ps.gameObject.SetActive(bonus);
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] ApplyPlateMaterials: {ex.Message}");
            }
        }

        /// <summary>
        /// Stamp host SelectPlate index into SaveData for Meta
        /// </summary>
        public static void NotifyHostCarouselPlate(int plateIndex)
        {
            if (!ArcadeSession.MetaSyncActive)
                return;
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return;
            if (plateIndex < 1 || plateIndex > ArcadeDropRuntime.NPlates)
                return;
            try
            {
                if (!CampaignState.HasActiveCampaign())
                    return;
                var save = CampaignState.GetSaveData();
                if (save == null)
                    return;
                int next = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselPlateSeqKey, 0) + 1;
                bool prev = ArcadeSession.AllowLocalSaveMutations;
                ArcadeSession.AllowLocalSaveMutations = true;
                try
                {
                    save.StoreInteger(ArcadeDropRuntime.CarouselPlateSeqKey, next);
                    save.StoreInteger(ArcadeDropRuntime.CarouselPlateIndexKey, plateIndex);
                }
                finally
                {
                    ArcadeSession.AllowLocalSaveMutations = prev;
                }
                ArcadeMetaNet.PushFullSnapshotNow();
                Plugin.logger.LogInfo($"[ArcadeDropSync] host SelectPlate index={plateIndex} seq={next}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] NotifyHostCarouselPlate: {ex.Message}");
            }
        }

        /// <summary>Snap guest carousel to host plate index from Meta</summary>
        public static void TryApplyCarouselPlateFromSave(SaveData save)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            int seq = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselPlateSeqKey, 0);
            if (seq <= 0 || seq == ArcadeDropRuntime.lastCarouselPlateSeq)
                return;
            int index = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CarouselPlateIndexKey, 0);
            if (index < 1 || index > ArcadeDropRuntime.NPlates)
                return;

            ArcadeDropRuntime.lastCarouselPlateSeq = seq;
            ArcadeDropRuntime.hostPlateIndex = index;
            if (!SnapCarouselToPlate(index))
            {
                Plugin.logger.LogInfo($"[ArcadeDropSync] host plate={index} queued (carousel not ready)");
                return;
            }

            Plugin.logger.LogInfo($"[ArcadeDropSync] guest snapped to host plate={index}");
        }

        /// <summary>
        /// Snap guest carousel angle and selectedPlate to a plate index
        /// </summary>
        public static bool SnapCarouselToPlate(int plateIndex)
        {
            if (plateIndex < 1 || plateIndex > ArcadeDropRuntime.NPlates)
                return false;

            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("SelectPlate")
                ?? ArcadeLuaFind.FindWithMethod("PrintPlateText");
            if (carousel == null)
                return false;
            try
            {
                if (carousel.gameObject == null || !carousel.gameObject.activeInHierarchy)
                    return false;
            }
            catch
            {
                return false;
            }

            ArcadeDropRuntime.HostDrivenBrake = true;
            ArcadeLuaFind.SetSelfBool(carousel, "applyBrakes", true);
            ArcadeLuaFind.SetSelfBool(carousel, "allowApplyBrakes", false);
            ArcadeLuaFind.SetSelfBool(carousel, "flyIn", false);

            DynValue idx = ArcadeLuaFind.GetSelfField(carousel, "currentPlateIndex");
            int localIdx = idx != null && idx.Type == DataType.Number ? (int)idx.Number : -1;

            if (localIdx == plateIndex)
            {
                DynValue platesMatch = ArcadeLuaFind.GetSelfField(carousel, "plates");
                if (platesMatch != null && platesMatch.Type == DataType.Table)
                {
                    DynValue pick = platesMatch.Table.Get(plateIndex);
                    if (pick != null && pick.Type != DataType.Nil)
                        ArcadeLuaFind.SetSelfField(carousel, "selectedPlate", pick);
                }
                ArcadeLuaFind.SetSelfNumber(carousel, "turnSpeed", 0);
                ArcadeLuaFind.SetSelfBool(carousel, "hasSelection", true);
                return true;
            }

            float angle;
            float ratchet;
            if (ArcadeDropRuntime.lastHostAngleMilli != int.MinValue)
            {
                angle = ArcadeDropRuntime.lastHostAngleMilli / 1000f;
                int ratchetIndex = Mathf.FloorToInt(angle / ArcadeDropRuntime.RadiansBetweenPlates);
                ratchet = ratchetIndex * ArcadeDropRuntime.RadiansBetweenPlates;
            }
            else
            {
                float revolutions = 0f;
                DynValue curAngle = ArcadeLuaFind.GetSelfField(carousel, "currentAngle");
                if (curAngle != null && curAngle.Type == DataType.Number)
                    revolutions = Mathf.Floor((float)curAngle.Number / (2f * Mathf.PI));

                ratchet = (plateIndex - 1) * ArcadeDropRuntime.RadiansBetweenPlates + revolutions * (2f * Mathf.PI);
                angle = ratchet + ArcadeDropRuntime.RatchetCenter * ArcadeDropRuntime.RadiansBetweenPlates;
            }

            ArcadeLuaFind.SetSelfNumber(carousel, "currentPlateIndex", plateIndex);
            ArcadeLuaFind.SetSelfNumber(carousel, "currentRatchet", ratchet);
            ArcadeLuaFind.SetSelfNumber(carousel, "currentAngle", angle);
            ArcadeLuaFind.SetSelfNumber(carousel, "turnSpeed", 0);

            DynValue plates = ArcadeLuaFind.GetSelfField(carousel, "plates");
            if (plates != null && plates.Type == DataType.Table)
            {
                DynValue pick = plates.Table.Get(plateIndex);
                if (pick != null && pick.Type != DataType.Nil)
                    ArcadeLuaFind.SetSelfField(carousel, "selectedPlate", pick);
            }

            ArcadeLuaFind.SetSelfBool(carousel, "hasSelection", true);

            if (TryGetUnityTransform(ArcadeLuaFind.GetSelfField(carousel, "carousel"), out Transform carTr)
                || TryGetNamedCarouselTransform(carousel, out carTr))
            {
                try
                {
                    carTr.localEulerAngles = new Vector3(angle * Mathf.Rad2Deg, 0f, 0f);
                }
                catch { /* ignore */ }
            }

            return true;
        }

        /// <summary>
        /// Hold guest SelectPlate until the host plate index arrives
        /// </summary>
        public static void HoldGuestSelectPlateUntilHost(ScriptedBehaviour carousel)
        {
            if (carousel == null || !ArcadeDropRuntime.HostDrivenBrake || ArcadeDropRuntime.hostPlateIndex >= 1)
                return;

            DynValue speed = ArcadeLuaFind.GetSelfField(carousel, "turnSpeed");
            if (speed == null || speed.Type != DataType.Number)
                return;

            if (speed.Number < 0.1)
            {
                ArcadeLuaFind.SetSelfBool(carousel, "hasSelection", true);
                if (speed.Number < 0)
                    ArcadeLuaFind.SetSelfNumber(carousel, "turnSpeed", 0);
            }
        }

        internal static bool TryGetNamedCarouselTransform(ScriptedBehaviour carousel, out Transform transform)
        {
            transform = null;
            var go = ArcadeLuaFind.ResolveNamedTarget(carousel, "Carousel");
            if (go == null)
                return false;
            transform = go.transform;
            return transform != null;
        }

        internal static void StopCarouselMotor(ScriptedBehaviour carousel)
        {
            if (carousel == null)
                return;
            try
            {
                ArcadeLuaFind.SetSelfNumber(carousel, "turnSpeed", 0);
                ArcadeLuaFind.SetSelfBool(carousel, "applyBrakes", false);
                ArcadeLuaFind.SetSelfBool(carousel, "allowApplyBrakes", false);
                ArcadeLuaFind.SetSelfBool(carousel, "hasSelection", true);
                ArcadeLuaFind.SetSelfBool(carousel, "flyIn", false);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] StopCarouselMotor: {ex.Message}");
            }
        }

        /// <summary>
        /// Block guest Jump/Fire from stopping the vehicle roulette
        /// </summary>
        public static void TickGuestVehicleAuthority()
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.AllowHostUiRebuild)
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;

            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("PrintPlateText")
                ?? ArcadeLuaFind.FindWithMethod("MoveAlongPath");
            if (carousel == null)
                return;
            try
            {
                if (carousel.gameObject == null || !carousel.gameObject.activeInHierarchy)
                    return;
            }
            catch
            {
                return;
            }

            ArcadeLuaFind.SetSelfBool(carousel, "allowApplyBrakes", false);

            if (ArcadeDropRuntime.HostDrivenBrake)
            {
                ArcadeLuaFind.SetSelfBool(carousel, "applyBrakes", true);
                if (ArcadeDropRuntime.hostPlateIndex >= 1)
                {
                    DynValue hasSel = ArcadeLuaFind.GetSelfField(carousel, "hasSelection");
                    bool alreadySelected = hasSel != null && hasSel.Type == DataType.Boolean && hasSel.Boolean;
                    DynValue idx = ArcadeLuaFind.GetSelfField(carousel, "currentPlateIndex");
                    int localIdx = idx != null && idx.Type == DataType.Number ? (int)idx.Number : -1;
                    if (!alreadySelected || localIdx != ArcadeDropRuntime.hostPlateIndex)
                        SnapCarouselToPlate(ArcadeDropRuntime.hostPlateIndex);
                }
                else
                {
                    HoldGuestSelectPlateUntilHost(carousel);
                }
                return;
            }

            DynValue brakes = ArcadeLuaFind.GetSelfField(carousel, "applyBrakes");
            if (brakes != null && brakes.Type == DataType.Boolean && brakes.Boolean)
            {
                ArcadeLuaFind.SetSelfBool(carousel, "applyBrakes", false);
                Plugin.logger.LogInfo("[ArcadeDropSync] cleared guest applyBrakes (host-authoritative wheel)");
            }
        }

        internal static void EnsureCarouselTransforms(ScriptedBehaviour carousel)
        {
            if (carousel == null)
                return;
            try
            {
                var vt = ArcadeLuaFind.ResolveNamedTarget(carousel, "VehicleTransform");
                if (vt != null)
                {
                    var engine = ArcadeDropRuntime.EngineRef(carousel);
                    if (engine != null)
                        ArcadeLuaFind.SetSelfField(carousel, "vehicleTransform", engine.CreateDynValue(vt.transform));
                }

                var unlocked = ArcadeLuaFind.ResolveNamedTarget(carousel, "UnlockedVehicleContainer");
                if (unlocked != null)
                {
                    var engine = ArcadeDropRuntime.EngineRef(carousel);
                    if (engine != null)
                        ArcadeLuaFind.SetSelfField(carousel, "unlockedVehicleContainer", engine.CreateDynValue(unlocked));
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] EnsureCarouselTransforms: {ex.Message}");
            }
        }

        internal static bool TryGetUnityTransform(DynValue dyn, out Transform transform)
        {
            transform = null;
            if (dyn == null || dyn.Type != DataType.UserData || dyn.UserData == null)
                return false;
            try
            {
                object obj = dyn.UserData.Object;
                if (obj is Transform t)
                {
                    if (t == null)
                        return false;
                    transform = t;
                    return true;
                }
                if (obj is GameObject go)
                {
                    if (go == null)
                        return false;
                    transform = go.transform;
                    return transform != null;
                }
                if (obj is Component c)
                {
                    if (c == null)
                        return false;
                    transform = c.transform;
                    return transform != null;
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        internal static bool TryGetSelectedPlateTransform(ScriptedBehaviour carousel, out Transform plateTransform)
        {
            plateTransform = null;
            DynValue plate = ArcadeLuaFind.GetSelfField(carousel, "selectedPlate");
            if (plate == null)
                return false;
            try
            {
                if (plate.Type == DataType.Table)
                {
                    DynValue tr = plate.Table.Get("transform");
                    return TryGetUnityTransform(tr, out plateTransform);
                }
                if (plate.Type == DataType.UserData && plate.UserData != null)
                {
                    object obj = plate.UserData.Object;
                    var trProp = obj?.GetType().GetProperty("transform");
                    if (trProp != null)
                    {
                        var val = trProp.GetValue(obj, null);
                        if (val is Transform t && t != null)
                        {
                            plateTransform = t;
                            return true;
                        }
                        if (val is GameObject go && go != null)
                        {
                            plateTransform = go.transform;
                            return true;
                        }
                    }
                    if (obj is Table table)
                    {
                        DynValue tr = table.Get("transform");
                        return TryGetUnityTransform(tr, out plateTransform);
                    }
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        internal static void ReparentSelectedPlateToCarousel(ScriptedBehaviour carousel)
        {
            if (!TryGetSelectedPlateTransform(carousel, out Transform plateTransform))
                return;
            try
            {
                plateTransform.SetParent(carousel.transform, true);
                if (!plateTransform.gameObject.activeSelf)
                    plateTransform.gameObject.SetActive(true);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] reparent plate: {ex.Message}");
            }
        }

        internal static void DestroyLuaSpawnedVehicle(ScriptedBehaviour carousel)
        {
            try
            {
                DynValue sv = ArcadeLuaFind.GetSelfField(carousel, "spawnedVehicle");
                if (TryGetUnityTransform(sv, out Transform t) && t != null)
                {
                    UnityEngine.Object.Destroy(t.gameObject);
                }
                else if (sv != null && sv.Type == DataType.UserData && sv.UserData?.Object is GameObject go && go != null)
                {
                    UnityEngine.Object.Destroy(go);
                }
                ArcadeLuaFind.SetSelfField(carousel, "spawnedVehicle", DynValue.Nil);
            }
            catch { /* ignore */ }
        }

        internal static void TryEnsureSelectedPlate(ScriptedBehaviour carousel)
        {
            try
            {
                DynValue plates = ArcadeLuaFind.GetSelfField(carousel, "plates");
                if (plates == null || plates.Type != DataType.Table)
                    return;

                int index = ArcadeDropRuntime.hostPlateIndex >= 1 ? ArcadeDropRuntime.hostPlateIndex : 1;
                if (ArcadeDropRuntime.hostPlateIndex < 1)
                {
                    DynValue idx = ArcadeLuaFind.GetSelfField(carousel, "currentPlateIndex");
                    if (idx != null && idx.Type == DataType.Number && idx.Number >= 1)
                        index = (int)idx.Number;
                }

                DynValue pick = plates.Table.Get(index);
                if (pick == null || pick.Type == DataType.Nil)
                    pick = plates.Table.Get(1);
                if (pick == null || pick.Type == DataType.Nil)
                    return;

                ArcadeLuaFind.SetSelfField(carousel, "selectedPlate", pick);
                ArcadeLuaFind.SetSelfNumber(carousel, "currentPlateIndex", index);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] selectedPlate: {ex.Message}");
            }
        }
    }
}
