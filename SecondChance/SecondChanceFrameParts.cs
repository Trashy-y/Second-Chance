using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.LowLevel;

namespace SecondChance
{
    // Auto-check only, nothing of it runs in play: where does a frame go? First
    // the engine's own steps, then every script of the game and the other mods
    // (v0.7.287).
    public sealed partial class SecondChancePlugin
    {
        private static long[] _stepTicks; private static int _stepNow; private static long _stepSince;
        private IEnumerator MeasureSteps(string label, float seconds)
        {
            var names = new List<string>(); var old = PlayerLoop.GetCurrentPlayerLoop(); var root = old;
            PlayerLoopSystem Mark(string name)
            {
                int id = names.Count; names.Add(name);
                return new PlayerLoopSystem { type = typeof(SecondChancePlugin), updateDelegate = () => { long now = Stopwatch.GetTimestamp(); if (_stepTicks != null) _stepTicks[_stepNow] += now - _stepSince; _stepNow = id; _stepSince = now; } };
            }
            root.subSystemList = old.subSystemList.Select(top =>
            {
                var list = new List<PlayerLoopSystem>(); if (top.subSystemList == null) return top;
                foreach (var one in top.subSystemList) { list.Add(Mark((top.type != null ? top.type.Name : "?") + "." + (one.type != null ? one.type.Name : "?"))); list.Add(one); }
                list.Add(Mark("between")); top.subSystemList = list.ToArray(); return top;
            }).ToArray();
            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate, frames = 0, fixedAt = 0; float began = 0f, sum = 0f, fixedBegan = 0f;
            try
            {
                PlayerLoop.SetPlayerLoop(root); QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; yield return null; yield return null;
                _stepTicks = new long[names.Count]; began = Time.realtimeSinceStartup; fixedBegan = Time.fixedTime;
                while (Time.realtimeSinceStartup - began < seconds) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; yield return null; frames++; sum += Time.unscaledDeltaTime * 1000f; }
                fixedAt = Mathf.RoundToInt((Time.fixedTime - fixedBegan) / Time.fixedDeltaTime);
            }
            finally { PlayerLoop.SetPlayerLoop(old); QualitySettings.vSyncCount = vsync; Application.targetFrameRate = cap; }
            var ticks = _stepTicks; _stepTicks = null; var all = new Dictionary<string, double>();
            for (int i = 0; i < ticks.Length; i++) { all.TryGetValue(names[i], out double was); all[names[i]] = was + ticks[i] * 1000.0 / Stopwatch.Frequency / Math.Max(1, frames); }
            AutoLog("steps " + label + ": " + (sum / Math.Max(1, frames)).ToString("F1") + "ms a frame over " + frames + ", physics steps a frame " + (fixedAt / (float)Math.Max(1, frames)).ToString("F2") + " of " + (Time.fixedDeltaTime * 1000f).ToString("F1") + "ms, spawned " + _fightSpawned + ", screen " + Screen.width + "x" + Screen.height + ", quality " + QualitySettings.GetQualityLevel() + " shadows " + QualitySettings.shadows + " " + QualitySettings.shadowDistance + "m x" + QualitySettings.shadowCascades + " " + QualitySettings.shadowResolution + ", lights " + QualitySettings.pixelLightCount + ", AA " + QualitySettings.antiAliasing);
            foreach (var pair in all.OrderByDescending(p => p.Value).Take(16)) AutoLog("   " + pair.Value.ToString("F2") + "ms " + pair.Key);
        }

        private static readonly Dictionary<MethodBase, long[]> _scriptTicks = new Dictionary<MethodBase, long[]>(); private static bool _scriptCount;
        private static void ScriptBegin(out long __state) => __state = _scriptCount ? Stopwatch.GetTimestamp() : 0;
        private static void ScriptEnd(MethodBase __originalMethod, long __state)
        {
            if (__state == 0) return; long took = Stopwatch.GetTimestamp() - __state;
            if (!_scriptTicks.TryGetValue(__originalMethod, out var t)) _scriptTicks.Add(__originalMethod, t = new long[2]); t[0] += took; t[1]++;
        }
        private IEnumerator MeasureScripts(string label, float seconds)
        {
            var harmony = new Harmony("SecondChance.FrameParts"); var pre = new HarmonyMethod(typeof(SecondChancePlugin).GetMethod(nameof(ScriptBegin), BindingFlags.Static | BindingFlags.NonPublic)); var post = new HarmonyMethod(typeof(SecondChancePlugin).GetMethod(nameof(ScriptEnd), BindingFlags.Static | BindingFlags.NonPublic));
            // Only what is really in the scene, so a second is enough to hook them.
            var live = new HashSet<Type>(FindObjectsOfType<MonoBehaviour>().Select(m => m.GetType())); var hooks = new HashSet<MethodBase>(); int failed = 0;
            foreach (var type in live)
                for (var t = type; t != null && t != typeof(MonoBehaviour) && t != typeof(object); t = t.BaseType)
                    foreach (string name in new[] { "Update", "LateUpdate", "FixedUpdate" })
                    { var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null); if (m != null && !m.IsAbstract && !m.ContainsGenericParameters) hooks.Add(m); }
            foreach (var m in hooks) { try { harmony.Patch(m, pre, post); } catch (Exception) { failed++; } if (Time.realtimeSinceStartup % 0.1f < 0.02f) yield return null; }
            yield return new WaitForSecondsRealtime(1f);
            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate, frames = 0; float sum = 0f, began = Time.realtimeSinceStartup; _scriptTicks.Clear(); _scriptCount = true;
            try { while (Time.realtimeSinceStartup - began < seconds) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; yield return null; frames++; sum += Time.unscaledDeltaTime * 1000f; } }
            finally { _scriptCount = false; QualitySettings.vSyncCount = vsync; Application.targetFrameRate = cap; }
            AutoLog("scripts " + label + ": " + (sum / Math.Max(1, frames)).ToString("F1") + "ms a frame over " + frames + ", " + hooks.Count + " watched, " + failed + " not");
            foreach (var pair in _scriptTicks.OrderByDescending(p => p.Value[0]).Take(24)) AutoLog("   " + (pair.Value[0] * 1000.0 / Stopwatch.Frequency / frames).ToString("F2") + "ms " + (pair.Value[1] / (float)frames).ToString("F1") + " calls " + pair.Key.DeclaringType.FullName + "." + pair.Key.Name + " (" + pair.Key.DeclaringType.Assembly.GetName().Name + ")");
            foreach (var m in hooks) try { harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id); } catch (Exception) { }
        }
    }
}
