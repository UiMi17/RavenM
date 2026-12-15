using Steamworks;

namespace RavenM.Arcade
{
    public static class ArcadeLobbyKeys
    {
        public const string LobbyMode = "lobbyMode";
        public const string ModeInstant = "instant";
        public const string ModeCampaign = "campaign";

        public const string CampaignGuid = "campaignGuid";
        public const string MapPool = "mapPool";
        public const string CampaignConfig = "campaignConfig";
        public const string GameConfig = "gameConfig";
        public const string SessionSeed = "arcadeSeed";
        public const string CampaignMenuPage = "campaignMenuPage";

        public static bool IsCampaignLobby()
        {
            if (LobbySystem.instance == null || !LobbySystem.instance.InLobby)
                return false;

            if (!LobbySystem.instance.LobbyDataReady)
                return LobbySystem.instance.IsLobbyOwner
                    && LobbySystem.instance.PendingLobbyMode == ModeCampaign;

            string mode = SteamMatchmaking.GetLobbyData(LobbySystem.instance.ActualLobbyID, LobbyMode);
            if (string.IsNullOrEmpty(mode) && LobbySystem.instance.IsLobbyOwner)
                return LobbySystem.instance.PendingLobbyMode == ModeCampaign;

            return mode == ModeCampaign;
        }

        public static bool IsCampaignMenuPage(int page)
        {
            return page == MainMenu.PAGE_CAMPAIGN
                || page == MainMenu.PAGE_CAMPAIGN_PICKER
                || page == MainMenu.PAGE_CAMPAIGN_MAP_PICKER;
        }

        public static int GetMenuPage()
        {
            if (MainMenu.instance == null)
                return -1;

            return (int)typeof(MainMenu)
                .GetField("page", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(MainMenu.instance);
        }
    }
}
