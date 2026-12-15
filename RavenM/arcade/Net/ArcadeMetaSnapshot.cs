using System;
using System.IO;
using System.Text;
using System.Xml.Serialization;
using Ravenfield.Campaign;

namespace RavenM.Arcade
{
    /// <summary>
    /// Compact host-to-client Arcade meta payload
    /// </summary>
    public sealed class ArcadeMetaSnapshot
    {
        public int Version = ArcadeSession.SnapshotVersion;
        public int Seed;
        public bool MissionStart;
        public bool ReturnToLobby;
        public string MapSceneName = "";
        public ulong MapWorkshopId;
        public string SaveDataXml = "";
        /// <summary>v3+: CategoryPicker / equipment / vehicle / reinforcements / shop / map</summary>
        public byte LobbyUiPhase;

        public bool HasCombatResult;
        public int WinningTeam;
        public int BlueRemainingArmies;
        public int RedRemainingArmies;
        public int BlueArmiesChange;
        public int RedArmiesChange;
        public string[] ResultDetailKeys = Array.Empty<string>();
        public int[] ResultDetailValues = Array.Empty<int>();

        public bool HasGameMode;
        public int GameModeType;
        public bool NightMode;
        public bool PlayerHasAllWeapons;
        public int TeamCountBlue;
        public int TeamCountRed;
        public int ConquestArmiesBlue;
        public int ConquestArmiesRed;
        public int GameLength;

        public static ulong GetWorkshopId(MapEntryData entry)
        {
            if (entry == null || entry.sourceMod == null || entry.sourceMod.isOfficialContent)
                return 0;
            return entry.sourceMod.workshopItemId.m_PublishedFileId;
        }

        public static ArcadeMetaSnapshot CaptureFromHost(bool missionStart, MapEntryData missionMap, bool returnToLobby = false)
        {
            var snap = new ArcadeMetaSnapshot
            {
                Version = ArcadeSession.SnapshotVersion,
                Seed = ArcadeSession.EnsureHostSeed(),
                MissionStart = missionStart,
                ReturnToLobby = returnToLobby,
            };

            if (missionMap != null)
            {
                snap.MapSceneName = missionMap.sceneName ?? "";
                snap.MapWorkshopId = GetWorkshopId(missionMap);
            }

            SaveData save = null;
            if (CampaignState.HasActiveCampaign())
            {
                save = CampaignState.GetSaveData();
                if (save != null)
                    snap.SaveDataXml = SerializeSaveData(save);
            }

            snap.LobbyUiPhase = ArcadeLobbyPhaseApply.CaptureHostPhase(save);
            if (returnToLobby)
                snap.LobbyUiPhase = ArcadeSession.LobbyPhasePicker;

            if (ArcadeSession.LobbyCategoryPicked
                && ArcadeSession.LastLobbyUiPhase >= ArcadeSession.LobbyPhaseEquipment
                && ArcadeSession.LastLobbyUiPhase <= ArcadeSession.LobbyPhaseReinforcements
                && snap.LobbyUiPhase == ArcadeSession.LobbyPhasePicker)
            {
                snap.LobbyUiPhase = ArcadeSession.LastLobbyUiPhase;
            }
            else
            {
                ArcadeSession.LastLobbyUiPhase = snap.LobbyUiPhase;
            }

            return snap;
        }

        public string Fingerprint()
        {
            return $"{Seed}|{MissionStart}|{ReturnToLobby}|{MapSceneName}|{MapWorkshopId}|{LobbyUiPhase}|" +
                   $"{HasCombatResult}|{WinningTeam}|{HasGameMode}|{GameModeType}|{NightMode}|" +
                   $"{SaveDataXml?.Length ?? 0}|{SaveDataXml?.GetHashCode() ?? 0}";
        }

        public static string SerializeSaveData(SaveData save)
        {
            if (save == null)
                return "";
            try
            {
                var serializer = new XmlSerializer(typeof(SaveData));
                using (var sw = new StringWriter())
                {
                    serializer.Serialize(sw, save);
                    return sw.ToString();
                }
            }
            catch (Exception ex)
            {
                ArcadeFlowLog.LogException("SerializeSaveData", ex);
                return "";
            }
        }

        public static SaveData DeserializeSaveData(string xml)
        {
            if (string.IsNullOrEmpty(xml))
                return null;
            try
            {
                var serializer = new XmlSerializer(typeof(SaveData));
                using (var sr = new StringReader(xml))
                    return (SaveData)serializer.Deserialize(sr);
            }
            catch (Exception ex)
            {
                ArcadeFlowLog.LogException("DeserializeSaveData", ex);
                return null;
            }
        }

        public static void ApplySaveData(SaveData live, SaveData incoming)
        {
            if (live == null || incoming == null)
                return;

            live.integers.Clear();
            foreach (var kv in incoming.integers)
                live.integers[kv.Key] = kv.Value;

            live.floats.Clear();
            foreach (var kv in incoming.floats)
                live.floats[kv.Key] = kv.Value;

            live.bools.Clear();
            foreach (var kv in incoming.bools)
                live.bools[kv.Key] = kv.Value;

            live.strings.Clear();
            foreach (var kv in incoming.strings)
                live.strings[kv.Key] = kv.Value;

            live.weapons.Clear();
            foreach (var kv in incoming.weapons)
                live.weapons[kv.Key] = kv.Value;

            live.vehicles.Clear();
            foreach (var kv in incoming.vehicles)
                live.vehicles[kv.Key] = kv.Value;

            live.maps.Clear();
            foreach (var kv in incoming.maps)
                live.maps[kv.Key] = kv.Value;

            live.mapPool = incoming.mapPool;
            live.gameConfigPath = incoming.gameConfigPath;
            live.isDirty = true;
        }

        public byte[] ToBytes()
        {
            using (var ms = new MemoryStream())
            using (var writer = new ProtocolWriter(ms))
            {
                Write(writer);
                return ms.ToArray();
            }
        }

        public void Write(ProtocolWriter writer)
        {
            writer.Write(Version);
            writer.Write(Seed);
            writer.Write(MissionStart);
            writer.Write(MapSceneName ?? "");
            writer.Write(MapWorkshopId);
            var xmlBytes = Encoding.UTF8.GetBytes(SaveDataXml ?? "");
            writer.Write(xmlBytes.Length);
            writer.Write(xmlBytes);
            // v2+
            writer.Write(ReturnToLobby);
            // v3+
            writer.Write(LobbyUiPhase);
            // v4+
            if (Version >= 4)
            {
                ArcadeGameResultSync.Write(writer, this);
                ArcadeGameModeStamp.Write(writer, this);
            }
        }

        public static ArcadeMetaSnapshot Read(ProtocolReader reader)
        {
            var snap = new ArcadeMetaSnapshot
            {
                Version = reader.ReadInt32(),
                Seed = reader.ReadInt32(),
                MissionStart = reader.ReadBoolean(),
                MapSceneName = reader.ReadString(),
                MapWorkshopId = reader.ReadUInt64(),
            };
            int xmlLen = reader.ReadInt32();
            if (xmlLen > 0)
            {
                var xmlBytes = reader.ReadBytes(xmlLen);
                snap.SaveDataXml = Encoding.UTF8.GetString(xmlBytes);
            }
            if (snap.Version >= 2)
                snap.ReturnToLobby = reader.ReadBoolean();
            if (snap.Version >= 3)
                snap.LobbyUiPhase = reader.ReadByte();
            if (snap.Version >= 4)
            {
                ArcadeGameResultSync.Read(reader, snap);
                ArcadeGameModeStamp.Read(reader, snap);
            }
            return snap;
        }
    }
}
