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
    /// Activate equipment drop preview targets
    /// </summary>
    public static class ArcadeDropTargets
    {
        /// <summary>
        /// Activate EquipmentCategory drop preview targets
        /// </summary>
        public static void EnsureDropTargetsActive()
        {
            var eq = ArcadeLuaFind.FindByBehaviour("EquipmentCategory")
                ?? ArcadeLuaFind.FindWithMethod("SpawnCards");
            if (eq != null)
            {
                ArcadeLuaFind.ActivateHierarchy(eq.gameObject);
                foreach (var target in new[] { "PreviewScene", "BoxDropPreview", "UnlockCardSequence" })
                {
                    var go = ArcadeLuaFind.ResolveNamedTarget(eq, target);
                    if (go != null)
                        ArcadeLuaFind.ActivateHierarchy(go);
                }
            }

            var cards = ArcadeLuaFind.FindByBehaviour("UnlockCardSequence")
                ?? ArcadeLuaFind.FindWithMethod("PlayDraw");
            if (cards != null)
                ArcadeLuaFind.ActivateHierarchy(cards.gameObject);
        }

        /// <summary>Alias for EnsureDropTargetsActive</summary>
        public static void EnsureCardRootsActive() => EnsureDropTargetsActive();
    }
}
