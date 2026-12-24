using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SecondChance
{
    // The game bends every monster's legs to the ground each frame, also behind
    // the camera: the dearest single script of a big fight. A monster nobody
    // sees, and whose shadow nobody sees, does without (v0.7.288).
    internal static class HiddenFeet
    {
        public static bool On; public static int Skipped, Solved;
        private static readonly Dictionary<int, Renderer[]> bodies = new Dictionary<int, Renderer[]>();
        private static bool hooked;
        public static bool Hook()
        {
            if (hooked) return true;
            var solve = AccessTools.TypeByName("Generics.Dynamics.InverseKinematics")?.GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (solve == null) return false;
            new Harmony("SecondChance.HiddenFeet").Patch(solve, new HarmonyMethod(typeof(HiddenFeet).GetMethod(nameof(Seen), BindingFlags.Static | BindingFlags.NonPublic)));
            return hooked = true;
        }
        public static void Forget() => bodies.Clear(); // with the stage
        private static bool Seen(MonoBehaviour __instance)
        {
            if (!On) return true;
            int id = __instance.GetInstanceID();
            if (!bodies.TryGetValue(id, out var parts)) bodies.Add(id, parts = __instance.GetComponentsInChildren<SkinnedMeshRenderer>());
            bool any = parts.Length == 0; for (int i = 0; i < parts.Length && !any; i++) any = parts[i] && parts[i].isVisible;
            if (any) Solved++; else Skipped++;
            return any;
        }
    }
}
