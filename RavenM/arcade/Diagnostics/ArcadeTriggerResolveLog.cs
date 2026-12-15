using System.Collections.Generic;

namespace RavenM.Arcade
{
    /// <summary>
    /// Deduped Info logs for campaign Trigger hash misses (prove fix in co-op runs)
    /// </summary>
    public static class ArcadeTriggerResolveLog
    {
        static readonly HashSet<int> SourceMisses = new HashSet<int>();
        static readonly HashSet<int> TargetMisses = new HashSet<int>();

        public static void LogSourceMiss(int packetId, int sourceId)
        {
            if (!SourceMisses.Add(sourceId))
                return;
            Plugin.logger.LogInfo($"[ArcadeTrigger] source miss packetID={packetId} sourceId={sourceId} (continuing FixedUpdate; applying target if found)");
        }

        public static void LogTargetMiss(int packetId)
        {
            if (!TargetMisses.Add(packetId))
                return;
            Plugin.logger.LogInfo($"[ArcadeTrigger] target miss packetID={packetId} (break, not abort FixedUpdate)");
        }

        public static void Reset()
        {
            SourceMisses.Clear();
            TargetMisses.Clear();
        }
    }
}
