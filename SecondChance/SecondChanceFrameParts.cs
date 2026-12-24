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
        private static Action _stepFrame; // once a frame, before its first step
        // What is different in the slow frames? A second without the minimap, a
        // second with it, and so on; every frame keeps its own list of steps (v0.7.290).
        // Which part of the game itself keeps a fight under 60 fps? Each is
        // switched off for a second in turn; nothing is saved (v0.7.309).
        private static int _feetMode; // 0 as the game does it, 1 only in front of the camera, 2 never
        private static bool FeetPrefix(MonoBehaviour __instance)
        {
            if (_feetMode == 0) return true; if (_feetMode == 2) return false;
            var cam = Camera.main; return !cam || Vector3.Dot(__instance.transform.position - cam.transform.position, cam.transform.forward) > -4f;
        }
        private IEnumerator GamePairs(string label, int rounds)
        {
            var names = new[] { "as it is", "feet only in view", "no feet", "shadows to 100m", "no shadows" }; int nm = names.Length; var every = names.Select(n => new List<float>()).ToArray();
            var harmony = new Harmony("SecondChance.gamepairs"); int patched = 0;
            foreach (var name in new[] { "Generics.Dynamics.InverseKinematics", "RoR2.IKSimpleChain", "RoR2.IKTargetPassive" })
            { var method = AccessTools.Method(AccessTools.TypeByName(name), "LateUpdate"); if (method != null) { harmony.Patch(method, new HarmonyMethod(typeof(SecondChancePlugin), nameof(FeetPrefix))); patched++; } }
            float far = QualitySettings.shadowDistance; int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate;
            try
            {
                for (int r = 0; r < rounds; r++) for (int k = 0; k < nm; k++)
                {
                    int mode = (k + r) % nm; _feetMode = mode == 1 ? 1 : mode == 2 ? 2 : 0; QualitySettings.shadowDistance = mode == 3 ? Mathf.Min(far, 100f) : mode == 4 ? 0f : far; float began = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - began < 0.8f) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; yield return null; if (Time.realtimeSinceStartup - began > 0.3f) every[mode].Add(Time.unscaledDeltaTime * 1000f); }
                }
            }
            finally { _feetMode = 0; harmony.UnpatchSelf(); QualitySettings.shadowDistance = far; QualitySettings.vSyncCount = vsync; Application.targetFrameRate = cap; }
            for (int m = 0; m < nm; m++) if (every[m].Count > 0) AutoLog("game " + label + " " + names[m] + ": mean " + every[m].Average().ToString("F1") + "ms, under 60fps " + (every[m].Count(x => x > 16.9f) * 100f / every[m].Count).ToString("F1") + "%, 1 in 100 over " + Worst(every[m], 0.99f).ToString("F1") + "ms of " + every[m].Count + (m == 0 ? ", " + patched + " feet scripts, shadows to " + far + "m" : ""));
        }
        private FrameWatch StartFrameWatch() => new FrameWatch(_mapCpuPart);
        // The frame just finished, step by step (v0.7.307).
        private sealed class FrameWatch
        {
            private readonly PlayerLoopSystem old = PlayerLoop.GetCurrentPlayerLoop(); private readonly List<string> names = new List<string>(); private readonly long[] ticks, was, last;
            public FrameWatch(long[] own)
            {
                var root = StepLoop(old, names); int steps = names.Count; ticks = new long[steps]; was = new long[MapCpuNames.Length]; last = new long[steps + was.Length];
                foreach (var n in MapCpuNames) names.Add("map: " + n);
                PlayerLoop.SetPlayerLoop(root); _stepTicks = ticks; _stepNow = 0; _stepSince = Stopwatch.GetTimestamp();
                _stepFrame = () => { for (int i = 0; i < steps; i++) { last[i] = ticks[i]; ticks[i] = 0; } for (int i = 0; i < was.Length; i++) { last[steps + i] = own[i] - was[i]; was[i] = own[i]; } };
            }
            public string Last(int most) => string.Join(", ", Enumerable.Range(0, last.Length).OrderByDescending(i => last[i]).Take(most).Select(i => names[i] + " " + (last[i] * 1000.0 / Stopwatch.Frequency).ToString("F1")));
            public void Stop() { _stepFrame = null; _stepTicks = null; PlayerLoop.SetPlayerLoop(old); }
        }
        private IEnumerator SlowFrames(string label, int rounds)
        {
            var names = new List<string>(); var old = PlayerLoop.GetCurrentPlayerLoop(); var root = StepLoop(old, names); int steps = names.Count, own = MapCpuNames.Length, wide = steps + own + 1;
            var kept = new[] { new List<float[]>(), new List<float[]>() }; var spare = new Stack<float[]>(); for (int i = 0; i < 12000; i++) spare.Push(new float[wide + 1]);
            var was = new long[own]; long since = 0; int mode = -1, gc = 0; bool enabled = _minimapEnabled.Value; int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate; float ms = 1000f / Stopwatch.Frequency;
            var ticks = new long[steps];
            Action frame = () =>
            {
                long now = Stopwatch.GetTimestamp(); int gcs = GC.CollectionCount(0);
                if (mode >= 0 && since != 0 && spare.Count > 0)
                {
                    var row = spare.Pop(); for (int i = 0; i < steps; i++) row[i] = ticks[i] * ms; for (int i = 0; i < own; i++) row[steps + i] = (_mapCpuPart[i] - was[i]) * ms;
                    row[wide - 1] = gcs - gc; row[wide] = (now - since) * ms; kept[mode].Add(row);
                }
                Array.Clear(ticks, 0, steps); for (int i = 0; i < own; i++) was[i] = _mapCpuPart[i]; since = now; gc = gcs;
            };
            try
            {
                Array.Clear(_uploadWorst, 0, 10); _uploadLargest = 0; _blockProbeWorst = 0;
                PlayerLoop.SetPlayerLoop(root); yield return null; yield return null; _stepTicks = ticks; _stepFrame = frame;
                for (int r = 0; r < rounds * 2; r++)
                {
                    int turn = r % 2; mode = -1; if (_minimapEnabled.Value != (turn == 1)) { _minimapEnabled.Value = turn == 1; ApplyMinimapRuntimeState(turn == 1); }
                    float began = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - began < 1f)
                    {
                        QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; var body = LocalBody();
                        if (body && body.characterMotor) body.characterMotor.rootMotion += new Vector3(r / 2 % 2 == 0 ? 7f : -7f, 0, 0) * Time.deltaTime;
                        yield return null; if (Time.realtimeSinceStartup - began > 0.35f) mode = turn;
                    }
                }
            }
            finally { mode = -1; _stepFrame = null; _stepTicks = null; PlayerLoop.SetPlayerLoop(old); QualitySettings.vSyncCount = vsync; Application.targetFrameRate = cap; _minimapEnabled.Value = enabled; ApplyMinimapRuntimeState(enabled); }
            var labels = names.Concat(MapCpuNames.Select(n => "map: " + n)).Concat(new[] { "collections" }).ToList();
            Dictionary<string, float> Mean(IEnumerable<float[]> rows)
            { var list = rows.ToList(); var sum = new Dictionary<string, float>(); for (int i = 0; i < wide; i++) { float s = 0f; foreach (var row in list) s += row[i]; sum.TryGetValue(labels[i], out float had); sum[labels[i]] = had + s / Math.Max(1, list.Count); } return sum; }
            var means = new Dictionary<string, float>[2];
            for (int m = 0; m < 2; m++)
            {
                var all = kept[m]; all.Sort((a, b) => a[wide].CompareTo(b[wide])); int n = all.Count; if (n < 40) continue; means[m] = Mean(all);
                AutoLog("slow " + label + (m == 0 ? " no map" : " minimap") + ": frames " + n + ", mean " + all.Average(a => a[wide]).ToString("F1") + "ms, half under " + all[n / 2][wide].ToString("F1") + ", 1 in 20 over " + all[n * 95 / 100][wide].ToString("F1") + ", 1 in 100 over " + all[n * 99 / 100][wide].ToString("F1") + ", worst " + all[n - 1][wide].ToString("F1") + ", under 60fps " + (100f * all.Count(a => a[wide] > 16.9f) / n).ToString("F1") + "%");
                var usual = Mean(all.Skip(n / 4).Take(n / 2)); var slow = Mean(all.Skip(n * 95 / 100));
                AutoLog("   slowest 5% against the usual: " + string.Join(", ", slow.OrderByDescending(p => p.Value - usual[p.Key]).Take(14).Select(p => p.Key + " +" + (p.Value - usual[p.Key]).ToString("F2"))));
                foreach (var row in all.Skip(n - 5)) AutoLog("   " + row[wide].ToString("F1") + "ms: " + string.Join(", ", Enumerable.Range(0, wide).OrderByDescending(i => row[i]).Take(8).Select(i => labels[i] + " " + row[i].ToString("F1"))));
            }
            AutoLog("   uploads: worst step in ms, " + UploadSteps + " " + string.Join("/", _uploadWorst.Select(w => w.ToString("F2"))) + ", largest page " + _uploadLargest + " vertices; search for hiding ground " + _blockProbeWorst.ToString("F2") + "ms");
            if (means[0] != null && means[1] != null) AutoLog("   minimap adds: " + string.Join(", ", means[1].OrderByDescending(p => p.Value - means[0][p.Key]).Take(18).Select(p => p.Key + " +" + (p.Value - means[0][p.Key]).ToString("F2"))));
        }
        private static PlayerLoopSystem StepLoop(PlayerLoopSystem old, List<string> names)
        {
            var root = old;
            PlayerLoopSystem Mark(string name)
            {
                int id = names.Count; names.Add(name);
                return new PlayerLoopSystem { type = typeof(SecondChancePlugin), updateDelegate = () => { long now = Stopwatch.GetTimestamp(); if (_stepTicks != null) _stepTicks[_stepNow] += now - _stepSince; if (id == 0) _stepFrame?.Invoke(); _stepNow = id; _stepSince = now; } };
            }
            root.subSystemList = old.subSystemList.Select(top =>
            {
                var list = new List<PlayerLoopSystem>(); if (top.subSystemList == null) return top;
                foreach (var one in top.subSystemList) { list.Add(Mark((top.type != null ? top.type.Name : "?") + "." + (one.type != null ? one.type.Name : "?"))); list.Add(one); }
                list.Add(Mark("between")); top.subSystemList = list.ToArray(); return top;
            }).ToArray();
            return root;
        }
        private IEnumerator MeasureSteps(string label, float seconds)
        {
            var names = new List<string>(); var old = PlayerLoop.GetCurrentPlayerLoop(); var root = StepLoop(old, names);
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
