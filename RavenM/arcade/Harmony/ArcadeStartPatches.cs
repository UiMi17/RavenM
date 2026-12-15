using HarmonyLib;
using Steamworks;

namespace RavenM.Arcade
{
    /// <summary>
    /// Host start point for CampaignMenu.StartNewCampaign
    /// </summary>
    [HarmonyPatch(typeof(CampaignMenu), nameof(CampaignMenu.StartNewCampaign))]
    public class ArcadeStartNewCampaignPatch
    {
        static bool Prefix()
        {
            if (LobbySystem.instance == null || !LobbySystem.instance.InLobby || !ArcadeLobbyKeys.IsCampaignLobby())
                return true;

            if (!LobbySystem.instance.IsLobbyOwner && !LobbySystem.instance.ReadyToPlay)
            {
                LobbySystem.instance.NotificationText = LobbySystem.instance.isChatOnlyLobby
                    ? "You are in chat only mode now, use `/chatonly` to refresh"
                    : "Please wait for host to start game...";
                return false;
            }

            LobbySystem.instance.NotificationText = "";

            if (LobbySystem.instance.LobbyDataReady && LobbySystem.instance.IsLobbyOwner)
            {
                var notLoaded = new System.Collections.Generic.List<string>();
                foreach (var memberId in LobbySystem.instance.GetLobbyMembers())
                {
                    if (SteamMatchmaking.GetLobbyMemberData(LobbySystem.instance.ActualLobbyID, memberId, "loaded") != "yes")
                    {
                        notLoaded.Add(memberId.m_SteamID.ToString());
                        if (!LobbySystem.instance.HasCommittedToStart)
                        {
                            LobbySystem.instance.IntentionToStart = true;
                            Plugin.logger.LogInfo(
                                $"[ArcadeLobby] host blocked start membersNotLoaded=[{string.Join(",", notLoaded.ToArray())}]");
                            return false;
                        }
                    }
                }
                if (notLoaded.Count > 0)
                {
                    Plugin.logger.LogInfo(
                        $"[ArcadeLobby] host force-start with membersNotLoaded=[{string.Join(",", notLoaded.ToArray())}]");
                }
                LobbySystem.instance.HasCommittedToStart = false;
            }

            if (LobbySystem.instance.IsLobbyOwner)
            {
                int seed = ArcadeSession.EnsureHostSeed();
                LobbySystem.instance.SetLobbyDataDedup(ArcadeLobbyKeys.SessionSeed, seed.ToString());
                ArcadeLobbySync.PublishFromCampaignMenu();
                if (!ArcadeSessionLifetime.HasListenSocket())
                    IngameNetManager.instance.OpenRelay();
                ArcadeSessionLifetime.ActivateHostMetaAtCampaignStart();
                LobbySystem.instance.SetLobbyDataDedup(LobbySystem.HASH_LOBBYDATA_STARTED, "yes");
                Plugin.logger.LogInfo($"[Arcade] Host StartNewCampaign seed={seed} metaActive=true");
            }
            else
            {
                ArcadeLobbySync.TryApplySessionSeedFromLobby();
                ArcadeSessionLifetime.ActivateClientMetaAtCampaignStart();
                Plugin.logger.LogInfo($"[Arcade] Client StartNewCampaign seed={ArcadeSession.SessionSeed} metaActive=true");
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(CampaignMenu), nameof(CampaignMenu.SelectCampaign))]
    public class ArcadeSelectCampaignPatch
    {
        static bool Prefix()
        {
            if (LobbySystem.instance == null || !LobbySystem.instance.InLobby || !ArcadeLobbyKeys.IsCampaignLobby())
                return true;
            if (LobbySystem.instance.IsLobbyOwner || LobbySystem.instance.isChangingList)
                return true;
            return false;
        }
    }

    [HarmonyPatch(typeof(CampaignMenu), nameof(CampaignMenu.EditSelectedMapsList))]
    public class ArcadeEditMapsPatch
    {
        static bool Prefix()
        {
            if (LobbySystem.instance == null || !LobbySystem.instance.InLobby || !ArcadeLobbyKeys.IsCampaignLobby())
                return true;
            if (LobbySystem.instance.IsLobbyOwner || LobbySystem.instance.isChangingList)
                return true;
            return false;
        }
    }

    [HarmonyPatch(typeof(CampaignMenu), nameof(CampaignMenu.OnStartNewCampaign))]
    public class ArcadeOnStartNewCampaignPatch
    {
        static bool Prefix()
        {
            if (LobbySystem.instance == null || !LobbySystem.instance.InLobby || !ArcadeLobbyKeys.IsCampaignLobby())
                return true;
            if (LobbySystem.instance.IsLobbyOwner)
                return true;
            return false;
        }
    }
}
