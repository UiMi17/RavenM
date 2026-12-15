namespace RavenM
{
    /// <summary>
    /// EA39 helpers. Game modes are <see cref="GameModeInfo"/> assets with <see cref="GameModeInfo.legacyType"/>.
    /// </summary>
    public static class GameModeCompat
    {
        public static GameModeInfo ResolveGameModeInfo(GameModeType type)
        {
            if (GameManager.instance != null)
            {
                foreach (var info in GameManager.AvailableGameModes())
                {
                    if (info != null && info.legacyType == type)
                        return info;
                }
            }

            switch (type)
            {
                case GameModeType.Battle:
                    return GameModeInfo.officialBattle ?? GameManager.GetBuiltInGameModeByName("Battle");
                case GameModeType.Domination:
                    return GameModeInfo.officialDomination ?? GameManager.GetBuiltInGameModeByName("Domination");
                case GameModeType.Haunted:
                    return GameModeInfo.officialHaunted ?? GameManager.GetBuiltInGameModeByName("Haunted");
                case GameModeType.PointMatch:
                    return GameModeInfo.officialPointMatch ?? GameManager.GetBuiltInGameModeByName("Point Match");
                case GameModeType.Skirmish:
                    return GameModeInfo.officialSkirmish ?? GameManager.GetBuiltInGameModeByName("Skirmish");
                case GameModeType.SpecOps:
                    return GameModeInfo.officialSpecOps ?? GameManager.GetBuiltInGameModeByName("Spec Ops");
                default:
                    return GameManager.GetDefaultGameMode();
            }
        }
    }
}
