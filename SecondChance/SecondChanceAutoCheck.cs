using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RoR2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Networking;
using Path = System.IO.Path;

namespace SecondChance
{
    // Unattended live check (v0.7.87). Live checks used to be driven by
    // screenshots and clicks, which was slow and needed the game in front.
    // When BepInEx/sc_autocheck.txt exists at startup, its lines run as a
    // script: start a solo run, move, switch map views, save the map camera's
    // own RenderTexture as PNGs and log the timings, then quit. Nothing needs
    // focus, so the game can run in a small window beside other apps.
    // The file is renamed when read, so a normal launch afterwards is unaffected.
    //
    // Commands, one per line (# comments):
    //   out <dir>              where results.txt and captures go
    //   window <w> <h>         windowed at this size (not saved to settings)
    //   mute                   master volume RTPC to 0 for this session only
    //   start                  solo Classic run from the title screen
    //   stage <scene>          sc_test_stage and wait for the new stage
    //   god                    sc_test_god 1
    //   tp <x> <y> <z>         sc_test_position
    //   walk <dx> <dz> <secs>  walk in that direction (about 7 m/s)
    //   flat 0|1  expanded 0|1 map view
    //   wait <secs>            real seconds
    //   capture <name>         map camera image to <out>/<name>.png
    //   console <command...>   any console command
    //   quit
    internal static class AutoCheckScript
    {
        public static List<string[]> Parse(IEnumerable<string> lines)
        {
            var steps = new List<string[]>();
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                steps.Add(line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
            }
            return steps;
        }
    }

    public sealed partial class SecondChancePlugin
    {
        private string _autoCheckOut;
        private StreamWriter _autoCheckLog;
        // 10 minutes unless the script says "timeout <minutes>" (survey-all needs more).
        private float AutoCheckTimeout = 600f;

        private void StartAutoCheck()
        {
            string file = Path.Combine(BepInEx.Paths.BepInExRootPath, "sc_autocheck.txt");
            if (!File.Exists(file)) return;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(file);
                File.Copy(file, file + ".last", true);
                File.Delete(file);
            }
            catch (Exception e) { Logger.LogWarning("[AUTOCHECK] cannot read script: " + e.Message); return; }
            Application.runInBackground = true;
            StartCoroutine(RunAutoCheck(AutoCheckScript.Parse(lines)));
        }

        private void AutoLog(string text)
        {
            string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + text;
            Logger.LogInfo("[AUTOCHECK] " + text);
            try { _autoCheckLog?.WriteLine(line); _autoCheckLog?.Flush(); } catch { }
        }

        // Nobody signed in: say which profiles the game loaded and which files
        // it could not read, so a failed start can be diagnosed from results.txt.
        private void LogProfileLoadState()
        {
            try
            {
                var save = PlatformSystems.saveSystem;
                if (save == null) { AutoLog("save system missing"); return; }
                AutoLog("save system " + save.GetType().Name + " initial load " + save.isInitialLoadFinished
                    + ", " + (save.loadedUserProfiles?.Count ?? -1) + " profiles, " + (save.badFileResults?.Count ?? -1) + " bad files");
                if (save.loadedUserProfiles != null)
                    foreach (var pair in save.loadedUserProfiles)
                        AutoLog("  profile " + pair.Key + " " + pair.Value?.name + (pair.Value != null && pair.Value.isClaimed ? " (claimed)" : ""));
                if (save.badFileResults != null)
                    foreach (var bad in save.badFileResults)
                        AutoLog("  bad " + bad.fileName + " " + bad.fileLength + " bytes: " + bad.exception?.GetType().Name + " " + bad.exception?.Message);
            }
            catch (Exception e) { AutoLog("profile state unreadable: " + e.GetType().Name + " " + e.Message); }
            // What Steam's own storage reports (Facepunch, read by reflection).
            try
            {
                Type clientType = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    clientType = clientType ?? asm.GetType("Facepunch.Steamworks.Client");
                object Prop(object o, string name)
                {
                    if (o == null) return "null";
                    try { return (o as Type ?? o.GetType()).GetProperty(name)?.GetValue(o is Type ? null : o) ?? "null"; }
                    catch (Exception e) { return e.InnerException?.GetType().Name ?? e.GetType().Name; }
                }
                object client = Prop(clientType, "Instance");
                object remote = Prop(client, "RemoteStorage");
                AutoLog("steam client valid " + Prop(client, "IsValid") + ", logged on " + Prop(client, "IsLoggedOn") + ", app " + Prop(client, "AppId") + ", user " + Prop(client, "SteamId"));
                AutoLog("steam storage files " + Prop(remote, "FileCount") + ", cloud account " + Prop(remote, "IsCloudEnabledForAccount") + ", cloud app " + Prop(remote, "IsCloudEnabledForApp") + ", quota used " + Prop(remote, "QuotaUsed"));
                if (Prop(remote, "Files") is System.Collections.IEnumerable files)
                    foreach (var file in files) AutoLog("  steam file " + file);
                var cloud = typeof(RoR2Application).GetField("cloudStorage", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null);
                AutoLog("cloud storage " + (cloud?.GetType().FullName ?? "null"));
            }
            catch (Exception e) { AutoLog("steam state unreadable: " + e.GetType().Name + " " + e.Message); }
        }

        private void OnAutoCheckLogMessage(string message, string stack, LogType type)
        {
            if (message == null || _autoCheckLog == null) return;
            if (message.StartsWith("[MINIMAP]") || type == LogType.Exception)
                try { _autoCheckLog.WriteLine(message); _autoCheckLog.Flush(); } catch { }
        }

        private IEnumerator RunAutoCheck(List<string[]> steps)
        {
            float started = Time.realtimeSinceStartup;
            // The title screen must be up before console commands do anything.
            while (SceneCatalog.mostRecentSceneDef == null || SceneCatalog.mostRecentSceneDef.cachedName != "title")
            {
                Application.runInBackground = true;
                // Test launches skip the splash, intro cutscene and early-access
                // message (v0.7.128); the old values are put back before quitting.
                SkipIntroForSession();
                yield return null;
                if (Time.realtimeSinceStartup - started > 180f) { Logger.LogWarning("[AUTOCHECK] title screen never loaded"); RestoreIntroSettings(); yield break; }
            }
            AutoLog("title screen after " + Time.realtimeSinceStartup.ToString("F1", CultureInfo.InvariantCulture) + "s since launch");
            yield return new WaitForSecondsRealtime(1f);
            Application.logMessageReceived += OnAutoCheckLogMessage;
            bool failed = false;
            foreach (var step in steps)
            {
                // Unity pauses an unfocused game unless this stays on.
                Application.runInBackground = true;
                if (Time.realtimeSinceStartup - started > AutoCheckTimeout) { AutoLog("TIMEOUT"); failed = true; break; }
                AutoLog("> " + string.Join(" ", step));
                // Nested waits are stepped here, not handed to Unity, so their
                // exceptions (timeouts) reach this loop instead of stalling it.
                var stack = new Stack<IEnumerator>();
                stack.Push(AutoCheckStep(step));
                while (stack.Count > 0)
                {
                    bool more;
                    try { more = stack.Peek().MoveNext(); }
                    catch (Exception e) { AutoLog("FAILED " + e.GetType().Name + ": " + e.Message); failed = true; break; }
                    if (!more) { stack.Pop(); continue; }
                    if (stack.Peek().Current is IEnumerator nested) { stack.Push(nested); continue; }
                    yield return stack.Peek().Current;
                    HoldGod();
                    if (Time.realtimeSinceStartup - started > AutoCheckTimeout) { AutoLog("TIMEOUT"); failed = true; break; }
                }
                if (failed) break;
            }
            AutoLog(failed ? "RESULT failed" : "RESULT done");
            Application.logMessageReceived -= OnAutoCheckLogMessage;
            try { _autoCheckLog?.Dispose(); } catch { }
            _autoCheckLog = null;
            // A failed script still quits, so an unattended launch never lingers.
            RestoreIntroSettings();
            yield return new WaitForSecondsRealtime(0.5f);
            Application.Quit();
        }

        private static readonly string[] IntroSkipVars = { "splash_skip", "intro_skip", "ea_message_skip" };
        private Dictionary<string, string> _introSettingsBefore;
        private void SkipIntroForSession()
        {
            try
            {
                var console = RoR2.Console.instance;
                if (!console) return;
                foreach (string name in IntroSkipVars)
                {
                    var cv = console.FindConVar(name);
                    if (cv == null) continue;
                    if (_introSettingsBefore == null) _introSettingsBefore = new Dictionary<string, string>();
                    if (!_introSettingsBefore.ContainsKey(name)) _introSettingsBefore[name] = cv.GetString();
                    if (cv.GetString() != "1") cv.SetString("1");
                }
            }
            catch (Exception e) { Logger.LogWarning("[AUTOCHECK] intro skip: " + e.Message); }
        }
        private void RestoreIntroSettings()
        {
            if (_introSettingsBefore == null) return;
            try
            {
                var console = RoR2.Console.instance;
                if (console) foreach (var pair in _introSettingsBefore) console.FindConVar(pair.Key)?.SetString(pair.Value);
                AutoLog("intro settings restored");
            }
            catch (Exception e) { Logger.LogWarning("[AUTOCHECK] intro restore: " + e.Message); }
        }

        private IEnumerator AutoCheckStep(string[] step)
        {
            var inv = CultureInfo.InvariantCulture;
            float F(int i) => float.Parse(step[i], NumberStyles.Float, inv);
            switch (step[0].ToLowerInvariant())
            {
                case "out":
                    _autoCheckOut = string.Join(" ", step, 1, step.Length - 1);
                    Directory.CreateDirectory(_autoCheckOut);
                    _autoCheckLog = new StreamWriter(Path.Combine(_autoCheckOut, "results.txt"), false);
                    AutoLog("version " + Info.Metadata.Version);
                    break;
                case "timeout":
                    AutoCheckTimeout = F(1) * 60f;
                    break;
                case "window":
                    Screen.SetResolution((int)F(1), (int)F(2), FullScreenMode.Windowed);
                    break;
                case "mute":
                    MuteForSession();
                    break;
                case "wait":
                    yield return new WaitForSecondsRealtime(F(1));
                    break;
                case "start":
                {
                    // Never play a check on the user's own profile (2026-12-02). The
                    // profile signs in a moment after the title screen appears.
                    float signIn = Time.realtimeSinceStartup + 30f;
                    while (LocalUserManager.GetFirstLocalUser()?.userProfile == null && Time.realtimeSinceStartup < signIn) yield return null;
                    string profile = LocalUserManager.GetFirstLocalUser()?.userProfile?.name;
                    AutoLog("profile " + (profile ?? "-"));
                    if (profile == null) LogProfileLoadState();
                    if (profile != "SecondChanceContourTest") throw new InvalidOperationException("not the test profile (" + profile + "); refusing to start a run");
                }
                    Submit("transition_command \"gamemode ClassicRun; host 0;\"");
                    yield return Until(() => PreGameController.instance, 60f, "pregame");
                    yield return new WaitForSecondsRealtime(1f);
                    Submit("pregame_start_run");
                    yield return Until(() => Run.instance && LocalBody(), 120f, "run start");
                    yield return LeavePod();
                    break;
                case "trystage":
                {
                    // Like stage, but a stage that is missing, not owned, or never
                    // loads is logged and skipped, and so is the next survey (v0.7.140).
                    _autoStageSkipped = true;
                    var def = SceneCatalog.GetSceneDefFromSceneName(step[1]);
                    if (!def) { AutoLog("stage " + step[1] + " not found, skipped"); break; }
                    if (def.requiredExpansion && Run.instance && !Run.instance.IsExpansionEnabled(def.requiredExpansion)) { AutoLog("stage " + step[1] + " needs " + def.requiredExpansion.name + ", skipped"); break; }
                    Submit("sc_test_stage " + step[1]);
                    float limit = Time.realtimeSinceStartup + 90f;
                    while (Time.realtimeSinceStartup < limit && !(SceneCatalog.mostRecentSceneDef && SceneCatalog.mostRecentSceneDef.cachedName == step[1] && LocalBody())) yield return null;
                    if (Time.realtimeSinceStartup >= limit) { AutoLog("stage " + step[1] + " did not load, skipped"); break; }
                    yield return LeavePod();
                    _autoStageSkipped = false;
                    break;
                }
                case "modelscan":
                {
                    // High quality stage model (v0.7.149): modelscan [spacing m = 0.5] [obj]
                    if (_autoStageSkipped) break;
                    float spacing = step.Length > 1 && step[1] != "obj" ? F(1) : 0.5f;
                    bool obj = Array.IndexOf(step, "obj") > 0;
                    yield return ScanStageModel(spacing, obj);
                    AutoLog(_modelScanReport);
                    break;
                }
                case "modelscanall":
                {
                    // Every stage except developer test scenes: modelscanall [spacing] [obj]
                    var devScenes = new HashSet<string> { "artreview", "soul_perftest", "testotherbrother" };
                    var names = new List<string>();
                    foreach (var def in SceneCatalog.allSceneDefs)
                        if (def && (def.sceneType == SceneType.Stage || def.sceneType == SceneType.Intermission) && !devScenes.Contains(def.cachedName)) names.Add(def.cachedName);
                    names.Sort();
                    AutoLog("model scan of " + names.Count + " stages");
                    var args = new List<string> { "modelscan" }; for (int i = 1; i < step.Length; i++) args.Add(step[i]);
                    foreach (var name in names)
                    {
                        AutoLog("> trystage " + name);
                        yield return AutoCheckStep(new[] { "trystage", name });
                        yield return AutoCheckStep(args.ToArray());
                    }
                    break;
                }
                case "colliders":
                {
                    // What the stage's solid colliders are made of (v0.7.146): per
                    // layer and type, readable or not, with the footprint each covers,
                    // to find ground the mesh scan cannot read.
                    if (_autoStageSkipped) break;
                    var tally = new Dictionary<string, (int n, double area)>();
                    var big = new List<(double area, string text)>();
                    foreach (var c in UnityEngine.Object.FindObjectsOfType<Collider>())
                    {
                        if (!c || !c.enabled || c.isTrigger) continue;
                        string kind = c.GetType().Name;
                        if (c is MeshCollider mc) kind += !mc.sharedMesh ? "(none)" : mc.sharedMesh.isReadable ? "(readable)" : "(UNREADABLE)";
                        if (c is MeshCollider mc2 && mc2.convex) kind += "convex";
                        string key = LayerMask.LayerToName(c.gameObject.layer) + " " + kind;
                        double area = (double)c.bounds.size.x * c.bounds.size.z;
                        tally.TryGetValue(key, out var t); tally[key] = (t.n + 1, t.area + area);
                        if (!(c is MeshCollider m3 && m3.sharedMesh && m3.sharedMesh.isReadable && !m3.convex)) big.Add((area, key + " " + c.name + " " + c.bounds.size.ToString("F0")));
                    }
                    var keys = new List<string>(tally.Keys); keys.Sort((a, b) => tally[b].area.CompareTo(tally[a].area));
                    foreach (var k in keys) AutoLog("colliders " + SceneCatalog.mostRecentSceneDef?.cachedName + ": " + k + " x" + tally[k].n + " area " + (tally[k].area / 1000).ToString("F0", inv) + "k m2");
                    big.Sort((a, b) => b.area.CompareTo(a.area));
                    for (int i = 0; i < big.Count && i < 8; i++) AutoLog("  big unscanned: " + big[i].text);
                    break;
                }
                case "surveymissing":
                {
                    // Every stage and intermission in the game's own scene list that
                    // has no map cache file yet: trystage + survey each (v0.7.145), so
                    // new DLC stages need no hand-written names. "surveymissing all"
                    // resurveys every stage except the developer test scenes (v0.7.148).
                    bool all = step.Length > 1 && step[1] == "all";
                    var devScenes = new HashSet<string> { "artreview", "soul_perftest", "testotherbrother" };
                    var todo = new List<string>(); var have = new List<string>();
                    foreach (var def in SceneCatalog.allSceneDefs)
                    {
                        if (!def || (def.sceneType != SceneType.Stage && def.sceneType != SceneType.Intermission)) continue;
                        if (devScenes.Contains(def.cachedName)) continue;
                        if (!all && File.Exists(Path.Combine(MapCacheFolder, MapCellStore.FileName(def.cachedName)))) have.Add(def.cachedName);
                        else todo.Add(def.cachedName);
                    }
                    AutoLog("cached already (" + have.Count + "): " + string.Join(" ", have));
                    AutoLog("to survey (" + todo.Count + "): " + string.Join(" ", todo));
                    foreach (var name in todo)
                    {
                        AutoLog("> trystage " + name);
                        yield return AutoCheckStep(new[] { "trystage", name });
                        yield return AutoCheckStep(new[] { "survey" });
                    }
                    break;
                }
                case "stage":
                    Submit("sc_test_stage " + step[1]);
                    yield return Until(() => SceneCatalog.mostRecentSceneDef && SceneCatalog.mostRecentSceneDef.cachedName == step[1] && LocalBody(), 120f, "stage " + step[1]);
                    yield return LeavePod();
                    break;
                case "god":
                    // Held every frame from here on (the v0.7.86 manual check saw
                    // sc_test_god report False and the survivor died twice).
                    _autoCheckGod = true;
                    HoldGod();
                    break;
                case "tp":
                    Submit("sc_test_position " + step[1] + " " + step[2] + " " + step[3]);
                    yield return null;
                    break;
                case "groundnode":
                {
                    // Stand on the stage's own walkable ground (v0.7.179): on
                    // the Simulacrum stages the tour spawned over the void and
                    // fell before its capture. Picks the ground node nearest
                    // the middle of them all.
                    var nodes = SceneInfo.instance ? SceneInfo.instance.groundNodes : null;
                    int count = nodes ? nodes.GetNodeCount() : 0;
                    var all = new List<Vector3>();
                    for (int i = 0; i < count; i++)
                        if (nodes.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex { nodeIndex = i }, out Vector3 p)) all.Add(p);
                    if (all.Count == 0) { AutoLog("groundnode: no ground nodes"); break; }
                    Vector3 mid = Vector3.zero; foreach (var p in all) mid += p; mid /= all.Count;
                    Vector3 pick = all[0];
                    foreach (var p in all) if ((p - mid).sqrMagnitude < (pick - mid).sqrMagnitude) pick = p;
                    pick += Vector3.up;
                    AutoLog("groundnode: " + pick.ToString("F1") + " of " + all.Count);
                    Submit("sc_test_position " + pick.x.ToString("F2", inv) + " " + pick.y.ToString("F2", inv) + " " + pick.z.ToString("F2", inv));
                    yield return null;
                    break;
                }
                case "walk":
                {
                    float dx = F(1), dz = F(2), seconds = F(3);
                    float length = Mathf.Sqrt(dx * dx + dz * dz);
                    var direction = length > 0 ? new Vector3(dx / length, 0, dz / length) : Vector3.zero;
                    // What could make the map jump while walking (v0.7.198):
                    // height steps, page rebuilds and slow frames.
                    float until = Time.realtimeSinceStartup + seconds, level = _modelLevel, top = _modelTop, worst = 0, colour = _modelColourY, jump = 0, lowY = float.MaxValue, highY = float.MinValue; int levels = 0, tops = 0, built = _modelPagesBuilt, slow = 0, frames = 0;
                    while (Time.realtimeSinceStartup < until)
                    {
                        var body = LocalBody();
                        if (body && body.characterMotor) body.characterMotor.rootMotion += direction * 7f * Time.deltaTime;
                        yield return null;
                        float ms = Time.unscaledDeltaTime * 1000f; frames++; worst = Mathf.Max(worst, ms); if (ms > 33.3f) slow++;
                        if (body) { lowY = Mathf.Min(lowY, body.footPosition.y); highY = Mathf.Max(highY, body.footPosition.y); }
                        if (_modelLevel != level) { level = _modelLevel; levels++; }
                        if (_modelTop != top) { top = _modelTop; tops++; }
                        jump = Mathf.Max(jump, Mathf.Abs(_modelColourY - colour)); colour = _modelColourY;
                    }
                    AutoLog("colour moved at most " + jump.ToString("F2") + "m in a frame; walked " + seconds + "s, height range " + (highY - lowY).ToString("F1") + "m: colour steps " + levels + ", overhead steps " + tops + ", pages built " + (_modelPagesBuilt - built) + ", worst frame " + worst.ToString("F1") + "ms, over33ms " + slow + " of " + frames);
                    break;
                }
                case "enemies":
                {
                    // enemies <count>: a crowd around the survivor for lag tests.
                    var body = LocalBody(); int made = 0; var kinds = new[] { "LemurianMaster", "BeetleMaster", "WispMaster", "GolemMaster" };
                    for (int i = 0; body && i < (int)F(1); i++)
                    {
                        var prefab = MasterCatalog.FindMasterPrefab(kinds[i % kinds.Length]); if (!prefab) continue;
                        float a = i * 2.4f, r = 12f + i % 5 * 5f;
                        if (new MasterSummon { masterPrefab = prefab, position = body.footPosition + new Vector3(Mathf.Cos(a) * r, 6f, Mathf.Sin(a) * r), rotation = Quaternion.identity, teamIndexOverride = TeamIndex.Monster, ignoreTeamMemberLimit = true }.Perform()) made++;
                    }
                    AutoLog("enemies made " + made + ", alive " + TeamComponent.GetTeamMembers(TeamIndex.Monster).Count);
                    break;
                }
                case "fight":
                {
                    // fight <count>: that many attacking monsters kept alive, three killed a second; a second word adds on-kill explosions (v0.7.283); 0 ends it.
                    bool going = _fightSize > 0; _fightSize = (int)F(1); _fightKills = 0;
                    if (_fightSize > 0 && !going) { if (step.Length > 2) GiveFightItems(); StartCoroutine(Fight()); }
                    if (_fightSize == 0) { yield return null; foreach (var m in new List<TeamComponent>(TeamComponent.GetTeamMembers(TeamIndex.Monster))) if (m && m.body && m.body.healthComponent) m.body.healthComponent.Suicide(); }
                    break;
                }
                case "fightreport":
                    AutoLog("fight " + step[1] + ": alive " + TeamComponent.GetTeamMembers(TeamIndex.Monster).Count + ", kills " + _fightKills + ", projectiles " + InstanceTracker.GetInstancesList<RoR2.Projectile.ProjectileController>().Count + ", spawned " + _fightSpawned + ", longest look for hiding ground " + _blockProbeWorst.ToString("F1") + "ms"); _blockProbeWorst = 0; break;
                case "markercheck":
                {
                    // Goes to every purchasable thing (chests, shrines, drones...)
                    // and compares its icon with the object and the ground (v0.7.199).
                    int seen = 0, shown = 0, off = 0; float worstPx = 0, worstSide = 0, worstGround = 0;
                    foreach (var thing in FindObjectsOfType<PurchaseInteraction>())
                    {
                        if (!thing || seen >= (step.Length > 2 ? (int)F(2) : 30) || !thing.ShouldShowOnScanner()) continue;
                        Vector3 at = thing.transform.position; seen++;
                        Submit(FormattableString.Invariant($"sc_test_position {at.x + 3f} {at.y + 2f} {at.z}"));
                        // Icons light up as the radar beam passes: wait a full sweep.
                        yield return new WaitForSecondsRealtime(0.4f);
                        bool found = false; float giveUp = Time.realtimeSinceStartup + (float)RadarSweep.Period + 0.5f;
                        while (thing && !found && Time.realtimeSinceStartup < giveUp)
                        {
                        yield return null;
                        foreach (var m in _minimapInteractables.Diagnostics(_minimapRawImage, _minimapCamera, _minimapPointsHolder, ScaleMarkerPoint))
                        {
                            if (!m.visible || (m.objectOrigin - thing.transform.position).sqrMagnitude > 0.01f) continue;
                            found = true; shown++;
                            float side = new Vector2(m.worldAnchor.x - at.x, m.worldAnchor.z - at.z).magnitude;
                            float ground = Physics.Raycast(m.worldAnchor + Vector3.up * 1.5f, Vector3.down, out var hit, 30f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore) ? Mathf.Abs(hit.point.y - m.worldAnchor.y) : 99f;
                            worstPx = Mathf.Max(worstPx, m.errorPixels); worstSide = Mathf.Max(worstSide, side); worstGround = Mathf.Max(worstGround, ground);
                            if (side > 2f || ground > 1f || m.errorPixels > 1f) { off++; AutoLog("markeroff " + m.name + " side " + side.ToString("F1") + "m ground " + ground.ToString("F1") + "m px " + m.errorPixels.ToString("F2") + " at " + at.ToString("F1")); }
                            break;
                        }
                        }
                        if (thing && !found) AutoLog("markermissing " + thing.name + " available " + thing.available + " at " + at.ToString("F1"));
                    }
                    AutoLog("markercheck " + step[1] + ": things " + seen + " shown " + shown + " off " + off + " worst side " + worstSide.ToString("F2") + "m ground " + worstGround.ToString("F2") + "m px " + worstPx.ToString("F2"));
                    break;
                }
                case "light":
                    // light <0|1>: colour-neutral map light off/on.
                    LightProbeWanted = step[1] == "1"; _minimapLightBoost = 0f; _minimapFillLight.color = Color.white; _nextMinimapLightCheck = 0f; StartLightProbe();
                    yield return new WaitForSecondsRealtime(3f); AutoLog(LightProbeReport());
                    break;
                case "ramp":
                    // ramp <0|1> [glow]: smooth height colours off/on.
                    ModelRampWanted = step[1] == "1"; if (step.Length > 2) ModelRampGlow = F(2);
                    _modelMaterialSets.Clear(); _modelMaterialsSynced = -1f; foreach (var page in _modelPages.Values) page.AppliedY = float.NaN;
                    yield return null; yield return null; _minimapSceneVersion++; AutoLog(RampReport());
                    break;
                case "workers":
                    ModelWorkerCount = Mathf.Clamp((int)F(1), 1, _modelWorkers.Length);
                    break;
                case "fill":
                {
                    // Time from now (right after a tp) until the picture, and
                    // then everything around it, is built (v0.7.198).
                    float begin = Time.realtimeSinceStartup, picture = 0, all = 0, worst = 0; int built = _modelPagesBuilt;
                    yield return null;
                    while (Time.realtimeSinceStartup - begin < 15f && Time.realtimeSinceStartup - begin - all < 0.6f)
                    {
                        yield return null;
                        float now = Time.realtimeSinceStartup - begin; worst = Mathf.Max(worst, Time.unscaledDeltaTime * 1000f);
                        if (_modelWanted.Count > 0 || ModelJobs() > 0) all = now;
                        if (_modelWanted.Count > 0 && _modelWanted[0].Order < OutOfPicture) picture = now;
                    }
                    AutoLog("fill " + step[1] + ": workers " + ModelWorkerCount + " picture " + picture.ToString("F2") + "s all " + all.ToString("F2") + "s pages " + (_modelPagesBuilt - built) + " worst frame " + worst.ToString("F1") + "ms");
                    break;
                }
                case "wholeframes": // off, normal map, normal map + whole-stage view
                    _framesWhole = true;
                    yield return MeasureFrames(step[1], 3, 4f);
                    _framesWhole = false;
                    break;
                case "steps": yield return MeasureSteps(step[1], step.Length > 2 ? F(2) : 8f); break;
                case "scripts": yield return MeasureScripts(step[1], step.Length > 2 ? F(2) : 8f); break;
                case "onscreen": // onscreen <label>: is the minimap really on the screen? With it, without it, compared
                    yield return OnScreen(step[1]); break;
                case "lines": // lines <label> [spots] [x0 x1 z0 z1]: long thin lines in the minimap, which layer draws them, and the model under them
                    yield return ThinLines(step[1], step.Length > 2 ? (int)F(2) : 30, step.Length > 6 ? new Rect(F(3), F(5), F(4) - F(3), F(6) - F(5)) : (Rect?)null); break;
                case "cracks": // cracks <label> [spots]: see-through hairlines in the minimap's ground, for several places of the lower copy
                    yield return Cracks(step[1], step.Length > 2 ? (int)F(2) : 12); break;
                case "parts": // parts <label>: the same picture with one layer left out at a time
                    foreach (string part in new[] { "none", "fill", "lines", "pits", "ground", "glow", "glass", "deep", "skirt" })
                    {
                        _mapWithout = part;
                        foreach (var page in _modelPages.Values) { ShowPage(page, true); if (part == "fill") page.Fill.enabled = false; if (part == "lines" && page.LineRenderer) page.LineRenderer.enabled = false; if (part == "pits" && page.PitRenderer) page.PitRenderer.enabled = false; if (part == "ground") page.Renderer.enabled = false; }
                        _minimapSceneVersion++; yield return null; yield return null; yield return null; yield return new WaitForEndOfFrame();
                        CaptureMinimap(Path.Combine(_autoCheckOut ?? BepInEx.Paths.BepInExRootPath, step[1] + "-" + part + ".png"));
                    }
                    _mapWithout = ""; foreach (var page in _modelPages.Values) ShowPage(page, true); _minimapSceneVersion++;
                    AutoLog("parts " + step[1] + ": foot " + LocalBody().footPosition.ToString("F2") + ", pages " + string.Join(" ", System.Linq.Enumerable.Select(_modelPages, p => p.Key.Item1 + "," + p.Key.Item2 + ":" + p.Value.BuiltTop)));
                    break;
                case "uploads": // uploads <label>: longest step of loading a map piece since the last time asked
                    AutoLog("uploads " + step[1] + ": worst step in ms, " + UploadSteps + " " + string.Join("/", System.Linq.Enumerable.Select(_uploadWorst, w => w.ToString("F2"))) + ", largest page " + _uploadLargest + " vertices, longest look for hiding ground " + _blockProbeWorst.ToString("F2") + "ms");
                    Array.Clear(_uploadWorst, 0, 10); _uploadLargest = 0; _blockProbeWorst = 0; break;
                case "slowframes": // slowframes <label> [rounds]: which step makes the slow frames
                    yield return SlowFrames(step[1], step.Length > 2 ? (int)F(2) : 25); break;
                case "pairs": // pairs <label> [rounds] [map]: the settings swap every second, so a fight's own ups and downs cancel out
                    yield return PairFrames(step[1], step.Length > 2 ? (int)F(2) : 20, step.Length > 3); break;
                case "frames":
                    yield return MeasureFrames(step[1], step.Length > 2 ? (int)F(2) : 3, step.Length > 3 ? F(3) : 5f);
                    break;
                case "pieces": // every piece a random layout may use, into the stage's model
                    if (!_autoStageSkipped) yield return ScanMissingPieces(0.5f);
                    break;
                case "groundcheck":
                {
                    // Every walkable spot: is the ground the game has there in the
                    // map's model too? By object, with a sample place (v0.7.230).
                    var nodes = SceneInfo.instance ? SceneInfo.instance.groundNodes : null; int count = nodes ? nodes.GetNodeCount() : 0, looked = 0, miss = 0;
                    if (_modelMap == null || count == 0) { AutoLog("groundcheck " + step[1] + ": no " + (count == 0 ? "ground nodes" : "model")); break; }
                    var lost = new Dictionary<string, (int n, Vector3 at)>(); int every = Mathf.Max(1, count / 4000);
                    for (int i = 0; i < count; i += every)
                    {
                        if (!nodes.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex { nodeIndex = i }, out Vector3 p)) continue;
                        if (!Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 4f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) continue;
                        looked++; if (looked % 200 == 0) yield return null;
                        if (_modelMap.GapAt(hit.point.x, hit.point.y, hit.point.z) < 2f) continue;
                        miss++; string key = hit.collider.name; for (var up = hit.collider.transform.parent; up && key.Length < 90; up = up.parent) key = up.name + "/" + key;
                        lost.TryGetValue(key, out var was); lost[key] = (was.n + 1, was.n == 0 ? hit.point : was.at);
                    }
                    AutoLog("groundcheck " + step[1] + ": spots " + looked + " not in the model " + miss + " (" + (100f * miss / Mathf.Max(1, looked)).ToString("F2") + "%)");
                    var order = new List<string>(lost.Keys); order.Sort((x, y) => lost[y].n.CompareTo(lost[x].n));
                    for (int i = 0; i < order.Count && i < 5; i++) AutoLog("  lost " + lost[order[i]].n + " at " + lost[order[i]].at.ToString("F1") + " " + order[i]);
                    break;
                }
                case "underfoot":
                {
                    // What the survivor stands on, and what the map has there.
                    var who = LocalBody(); if (!who) { AutoLog("underfoot: nobody"); break; } var foot = who.footPosition;
                    string on = Physics.Raycast(foot + Vector3.up, Vector3.down, out var under, 300f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore) ? LayoutKey(under.collider) + " " + under.distance.ToString("F1") + "m down, model gap " + (_modelMap != null ? _modelMap.GapAt(under.point.x, under.point.y, under.point.z).ToString("F1") : "none") + ", whole scan gap " + (_layoutBase != null ? _layoutBase.GapAt(under.point.x, under.point.y, under.point.z).ToString("F1") : "none") + ", roof from " + (_modelMap != null ? _modelMap.RoofBase(under.point.x, under.point.z).ToString("F1") : "") : "nothing";
                    AutoLog("underfoot " + foot.ToString("F1") + " grounded " + (who.characterMotor && who.characterMotor.isGrounded) + " on " + on + " | pages waiting " + _modelWanted.Count + " colour height " + _modelColourY.ToString("F1") + " top " + _modelTop.ToString("F1"));
                    break;
                }
                case "blockcheck":
                {
                    // Is ground drawn under the survivor on the floating model, at walkable spots all over the stage?
                    var spots = new List<Vector3>(); var nodes = SceneInfo.instance.groundNodes; foreach (var node in nodes.GetActiveNodesForHullMask(HullMask.Human)) if (nodes.GetNodePosition(node, out var spot)) spots.Add(spot);
                    int bad = 0, most = step.Length > 2 ? (int)F(2) : 12, n = Mathf.Min(most, spots.Count);
                    for (int i = 0; i < n; i++)
                    {
                        Vector3 at = spots[i * spots.Count / n]; Submit(FormattableString.Invariant($"sc_test_position {at.x} {at.y + 1f} {at.z}"));
                        yield return new WaitForSecondsRealtime(2.5f); yield return new WaitForEndOfFrame();
                        if (!_blockOn) { AutoLog("blockcheck: the floating model is off"); break; }
                        Vector3 v = _minimapCamera.WorldToViewportPoint(_blockAt); var old = RenderTexture.active; RenderTexture.active = _minimapTexture;
                        var shot = new Texture2D(_minimapTexture.width, _minimapTexture.height, TextureFormat.RGBA32, false); shot.ReadPixels(new Rect(0, 0, shot.width, shot.height), 0, 0); shot.Apply(); RenderTexture.active = old;
                        int here = 0, all = 0, cx = (int)(v.x * shot.width), cy = (int)(v.y * shot.height); var px = shot.GetPixels32(); Destroy(shot);
                        for (int k = 0; k < px.Length; k++) if (px[k].a > 128) { all++; if (Mathf.Abs(k % _minimapTexture.width - cx) <= 4 && Mathf.Abs(k / _minimapTexture.width - cy) <= 4) here++; }
                        if (PortholeOpen)
                        {
                            // Something hides that spot: the round window over it must show it.
                            here = 0; RenderTexture.active = _portTexture; var hole = new Texture2D(256, 256, TextureFormat.RGBA32, false); hole.ReadPixels(new Rect(0, 0, 256, 256), 0, 0); hole.Apply(); RenderTexture.active = old;
                            for (int k = 0; k < 81; k++) if (hole.GetPixel(120 + k % 9 * 2, 120 + k / 9 * 2).a > 0.5f) here++;
                            Destroy(hole);
                        }
                        // On a narrow ridge only part of it is ground in the stage itself.
                        int real = 0; for (int k = 0; k < 25; k++) if (!float.IsNaN(BlockGround(_blockFoot.x + k % 5 * 2 - 4, _blockFoot.z + k / 5 * 2 - 4))) real++;
                        bool ok = here >= 40 * real / 25; if (!ok) bad++;
                        AutoLog("blockcheck " + step[1] + " " + i + (ok ? " ok" : " MISSING") + (PortholeOpen ? " window" : "") + " under " + here + "/81 (ground " + real + "/25) all " + (100f * all / px.Length).ToString("F0") + "% foot " + _blockFoot.ToString("F1") + " ground " + BlockGround(_blockFoot.x, _blockFoot.z).ToString("F2") + " front " + (_blockFront / _blockHalf).ToString("F2") + " down " + (_blockDown / _blockHalf).ToString("F2") + " waiting " + _modelWanted.Count);
                        if (!ok) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_autoCheckOut, "missing-" + step[1] + "-" + i + ".png"));
                    }
                    AutoLog("blockcheck " + step[1] + ": spots " + n + " missing " + bad);
                    break;
                }
                case "floatframes":
                    _framesFloat = true; yield return MeasureFrames(step[1], 2, 5f); _framesFloat = false; _floatingMap.Value = true;
                    break;
                case "layout": AutoLog("layout " + _layoutStatus + " | roofs made " + (_layoutTask == null)); if (step.Length > 1) LayoutStrangers(); break;
                case "holo": _holoLook.Value = step[1] == "1"; break;
                case "slice": _blockSlice.Value = F(1); break; // metres from the survivor to the minimap's edge
                case "floating":
                    _floatingMap.Value = step[1] == "1";
                    break;
                case "flat":
                    _minimapFlatView.Value = step[1] == "1";
                    RefreshMinimapView();
                    break;
                case "expanded":
                {
                    var body = LocalBody();
                    if (body) SetMinimapView(step[1] == "1", body.footPosition);
                    break;
                }
                case "whole":
                {
                    // whole 0|1: the whole-stage view, waiting until it is built.
                    _holoForever = step[1] == "1";
                    if (WholeStageOpen != (step[1] == "1")) ToggleWholeStage();
                    float until = Time.realtimeSinceStartup + 30f;
                    float worst = 0f; int slow = 0;
                    while (WholeStageOpen && !WholeReady && Time.realtimeSinceStartup < until) { yield return null; float ms = Time.unscaledDeltaTime * 1000f; worst = Mathf.Max(worst, ms); if (ms > 33.3f) slow++; }
                    yield return new WaitForSecondsRealtime(1.5f);
                    if (WholeStageOpen) AutoLog("hologram at " + _holoCentre.ToString("F1") + " on " + _holoLand.ToString("F1") + " state " + _holoState);
                    if (WholeStageOpen) AutoLog(WholeStageReport() + " | worst frame meanwhile " + worst.ToString("F0") + "ms, " + slow + " over 33ms");
                    if (WholeStageOpen) { yield return new WaitForEndOfFrame(); float share = WholeDrawnShare(); AutoLog("whole stage on the M map: " + (share < 0.02f ? "MISSING, " : "drawn, ") + (share * 100f).ToString("F0") + "% of its picture"); }
                    break;
                }
                case "shaders":
                {
                    // What the game's shaders offer for cutting (v0.7.205).
                    void Tell(Shader q) { var ps = new System.Text.StringBuilder(); for (int i = 0; i < q.GetPropertyCount(); i++) ps.Append(q.GetPropertyName(i)).Append(' ');
                        AutoLog("shader " + q.name + " queue " + q.renderQueue + " passes " + q.passCount + " keywords [" + string.Join(" ", q.keywordSpace.keywordNames) + "] props " + ps); }
                    if (_modelRampMaterial) { Tell(_modelRampMaterial.shader); AutoLog("shader on: " + string.Join(" ", _modelRampMaterial.shaderKeywords)); for (int i = 0; i < _modelRampMaterial.passCount; i++) AutoLog("pass " + i + " " + _modelRampMaterial.GetPassName(i) + " mode " + _modelRampMaterial.shader.FindPassTagValue(i, new ShaderTagId("LightMode")).name); }
                    if (_wholeMaterial) AutoLog("whole on: " + string.Join(" ", _wholeMaterial.shaderKeywords) + " cutoff " + (_wholeMaterial.HasProperty("_Cutoff") ? _wholeMaterial.GetFloat("_Cutoff").ToString() : "none"));
                    foreach (var q in Resources.FindObjectsOfTypeAll<Shader>())
                    {
                        string all = string.Join(" ", q.keywordSpace.keywordNames).ToUpperInvariant() + " " + q.name.ToUpperInvariant();
                        if (q != _modelRampMaterial?.shader && (all.Contains("CUTOUT") || all.Contains("ALPHATEST") || q.FindPropertyIndex("_Cutoff") >= 0)) Tell(q);
                    }
                    break;
                }
                case "aim":
                {
                    // aim <yaw> [pitch]: turn the player's own camera.
                    AimCamera(Quaternion.Euler(step.Length > 2 ? F(2) : 0f, F(1), 0f) * Vector3.forward);
                    yield return new WaitForSecondsRealtime(0.4f);
                    break;
                }
                case "holotimed":
                    // Throw one that runs out by itself, and log when it does.
                    _holoForever = false; ToggleWholeStage(); StartCoroutine(LogHologramLife());
                    break;
                case "holoaround":
                {
                    // holoaround <degrees>: stand on that side of the table, facing it.
                    var from = Quaternion.Euler(0f, F(1), 0f) * Vector3.forward * (_holoWide + 5f); var at = _holoLand + from + Vector3.up * 1.5f;
                    if (Physics.Raycast(at + Vector3.up * 6f, Vector3.down, out var hit, 30f, LayerIndex.world.mask)) at = hit.point + Vector3.up * 0.5f;
                    TeleportHelper.TeleportBody(LocalBody(), at);
                    yield return new WaitForSecondsRealtime(0.3f);
                    AimCamera(_holoCentre - Vector3.up - LocalBody().corePosition);
                    yield return new WaitForSecondsRealtime(0.8f);
                    break;
                }
                case "holowhere":
                    AutoLog("holowhere " + step[1] + ": " + _holoState + " centre " + _holoCentre.ToString("F1") + " half " + _holoWide.ToString("F1") + ", hidden " + TableHidden(ViewCamera().transform.position, _holoCentre, _holoWide) + " of 8, survivor " + LocalBody().footPosition.ToString("F1") + " camera " + ViewCamera().transform.position.ToString("F1"));
                    break;
                case "holoitems":
                    AutoLog(step[1] + " " + HoloItemReport() + " squeeze " + _holoSqueeze.ToString("F2"));
                    break;
                case "tofit": // where a wall hid the map most before
                {
                    var iv = System.Globalization.CultureInfo.InvariantCulture; Submit("sc_test_position " + _fitAt.x.ToString("F1", iv) + " " + (_fitAt.y + 0.5f).ToString("F1", iv) + " " + _fitAt.z.ToString("F1", iv));
                    yield return new WaitForSecondsRealtime(1f); AimCamera(Quaternion.Euler(10f, _fitYaw, 0f) * Vector3.forward); yield return new WaitForSecondsRealtime(0.6f);
                    AutoLog("camera " + ViewCamera().transform.position.ToString("F1") + " forward " + ViewCamera().transform.forward.ToString("F2")); AutoLog("tofit " + _fitAt.ToString("F1") + " yaw " + _fitYaw + ", hidden before " + _fitCover + " of 8, stands at " + LocalBody().footPosition.ToString("F1")); break;
                }
                case "minimap": // minimap 0|1: all of it, before the next stage loads
                    _minimapEnabled.Value = step[1] == "1"; ApplyMinimapRuntimeState(step[1] == "1"); break;
                case "arrive":
                {
                    // arrive <stage> <label> [seconds]: every frame from standing on the stage on; slow ones, collections and what the map was doing.
                    Submit("sc_test_stage " + step[1]); float limit = Time.realtimeSinceStartup + 90f;
                    while (Time.realtimeSinceStartup < limit && !(SceneCatalog.mostRecentSceneDef && SceneCatalog.mostRecentSceneDef.cachedName == step[1] && LocalBody())) yield return null;
                    int sync = QualitySettings.vSyncCount, capped = Application.targetFrameRate; float t0 = Time.realtimeSinceStartup, length = step.Length > 3 ? F(3) : 12f; int gcAll = 0, over33 = 0, over50 = 0, frames = 0, gcBefore = GC.CollectionCount(0); float worst = 0f, lost = 0f; long made = 0, had = GC.GetTotalMemory(false), peak = had; var lines = new List<string>(); string lastDoing = "";
                    var pod = StartCoroutine(LeavePod());
                    while (Time.realtimeSinceStartup - t0 < length)
                    {
                        QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; yield return null;
                        float ms = Time.unscaledDeltaTime * 1000f, at = Time.realtimeSinceStartup - t0; long now = GC.GetTotalMemory(false); int gc = GC.CollectionCount(0) - gcBefore; gcBefore += gc; gcAll += gc; if (now > had) made += now - had; had = now; peak = Math.Max(peak, now);
                        string doing = (_modelMapLoad != null ? "load " : "") + (_layoutTask != null ? "layout " : "") + (_wholeTask != null ? "bigmap " : "") + (_wholeModel != null && !WholeReady ? "upload " : "");
                        if (doing != lastDoing) { lines.Add(at.ToString("F2") + "s now: " + (doing == "" ? "nothing" : doing) + ", made " + made / 1048576 + "MB"); lastDoing = doing; }
                        if (at < 0.5f) continue; frames++; worst = Mathf.Max(worst, ms); if (ms > 33.3f) { over33++; lost += ms; } if (ms > 50f) over50++;
                        if (ms > 33.3f || gc > 0) lines.Add(at.ToString("F2") + "s " + ms.ToString("F0") + "ms" + (gc > 0 ? " GC" : "") + " heap " + now / 1048576 + "MB " + doing);
                    }
                    QualitySettings.vSyncCount = sync; Application.targetFrameRate = capped;
                    AutoLog("arrive " + step[2] + ": worst " + worst.ToString("F0") + "ms, over 33ms " + over33 + ", over 50ms " + over50 + " of " + frames + ", in slow frames " + lost.ToString("F0") + "ms, collections " + gcAll + ", made " + made / 1048576 + "MB, peak heap " + peak / 1048576 + "MB, incremental " + UnityEngine.Scripting.GarbageCollector.isIncremental + " slice " + UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds / 1000 + "us");
                    for (int n = 0; n < lines.Count && n < 40; n++) AutoLog("   " + lines[n]);
                    break;
                }
                case "openframes":
                {
                    // openframes <label> [times]: the frames for 1.5 s after pressing M, against as long without it.
                    int presses = step.Length > 2 ? (int)F(2) : 6, sync = QualitySettings.vSyncCount, capped = Application.targetFrameRate; if (WholeStageOpen) ToggleWholeStage();
                    var calm = new List<float>(); var opening = new List<float>(); var firsts = new List<string>(); _holoForever = true; int gcCalm = 0, gcOpen = 0;
                    for (int n = 0; n < presses; n++)
                        foreach (bool press in new[] { false, true })
                        {
                            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; for (int skip = 0; skip < 20; skip++) yield return null;
                            _openTimes = new Dictionary<string, double>(); int gcs = GC.CollectionCount(0); float most = 0f, at = 0f; if (press) ToggleWholeStage();
                            float t0 = Time.realtimeSinceStartup; yield return null;
                            while (Time.realtimeSinceStartup - t0 < 1.5f) { float ms = Time.unscaledDeltaTime * 1000f; (press ? opening : calm).Add(ms); if (ms > most) { most = ms; at = Time.realtimeSinceStartup - t0; } yield return null; }
                            gcs = GC.CollectionCount(0) - gcs; if (press) gcOpen += gcs; else gcCalm += gcs;
                            if (press) { var parts = new List<string>(); foreach (var pair in _openTimes) parts.Add(pair.Key + " " + pair.Value.ToString("F1")); firsts.Add("press " + (n + 1) + ": worst " + most.ToString("F1") + "ms at " + at.ToString("F2") + "s, gc " + gcs + " | " + string.Join(", ", parts)); ToggleWholeStage(); DropHologram(); }
                            _openTimes = null;
                        }
                    QualitySettings.vSyncCount = sync; Application.targetFrameRate = capped; _holoForever = false;
                    foreach (var (name, list, gc) in new[] { ("calm", calm, gcCalm), ("open", opening, gcOpen) })
                    {
                        list.Sort(); float total = 0f; int over16 = 0, over33 = 0; foreach (float x in list) { total += x; if (x > 16.7f) over16++; if (x > 33.3f) over33++; }
                        AutoLog("openframes " + step[1] + " " + name + ": mean " + (total / list.Count).ToString("F1") + " p99 " + list[(int)(list.Count * 0.99f)].ToString("F1") + " worst " + list[list.Count - 1].ToString("F1") + "ms, over 16ms " + over16 + ", over 33ms " + over33 + " of " + list.Count + ", gc " + gc + ", map work " + (_layoutTask != null || _wholeTask != null ? "running" : "done"));
                    }
                    foreach (string line in firsts) AutoLog("   " + line);
                    break;
                }
                case "holofit":
                {
                    // Where the map would land at many places beside walls, looking eight ways: off the screen, hidden, how large.
                    // With the screen left out of it, as before v0.7.270, and with it.
                    var spots = new List<Vector3>(); var fitNodes = SceneInfo.instance.groundNodes; var fitRandom = new System.Random(7); int fitWorld = LayerIndex.world.mask;
                    bool Hit(Vector3 from, Vector3 to_, out RaycastHit hit) => Physics.Linecast(from, to_, out hit, fitWorld, QueryTriggerInteraction.Ignore);
                    for (int t = 0; t < 4000 && spots.Count < 60; t++)
                    {
                        if (!fitNodes.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex(fitRandom.Next(fitNodes.GetNodeCount())), out var p)) continue;
                        for (int k = 0; k < 8; k++) if (Hit(p + Vector3.up * 2f, p + Vector3.up * 2f + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * 4f, out _)) { spots.Add(p); break; }
                    }
                    var fitBy = new Dictionary<string, int>(); string fitWhere = ""; var fitCam = ViewCamera(); float fitLow = fitCam.fieldOfView * 0.5f + 8f; float fitTan = Mathf.Tan(fitCam.fieldOfView * 0.5f * Mathf.Deg2Rad) * fitCam.aspect;
                    foreach (float weight in new[] { 0f, 40f })
                    {
                        int over10 = 0, part = 0, inRock = 0, cut = 0; if (weight == 0f) _fitCover = 0; string again = ""; int all = 0, off = 0, far = 0, hidden = 0, small = 0; float worst = 0f, sizes = 0f; string worstAt = ""; _holoFitWeight = weight; var fitClock = System.Diagnostics.Stopwatch.StartNew(); double slowest = 0;
                        foreach (var p in spots) for (int k = 0; k < 8; k++)
                        {
                            // The game's camera: 9 m back and nearly 5 m up, nearer where a wall is in the way.
                            Vector3 way = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward, pivot = p + Vector3.up * 1.8f, eye = pivot - way * 9f + Vector3.up * 2.9f; if (Hit(pivot, eye, out var wall)) eye = Vector3.Lerp(pivot, wall.point, 0.95f); if (Hit(eye, pivot, out _)) { inRock++; continue; } // seen through the back of a rock: no real view
                            double began = fitClock.Elapsed.TotalMilliseconds; FindTableSpot(p, eye, way, fitTan, fitLow, _holoSize.Value, out float wide, out var land, out float top); double spent = fitClock.Elapsed.TotalMilliseconds - began; slowest = Math.Max(slowest, spent);
                            if (spent > 10) { over10++; began = fitClock.Elapsed.TotalMilliseconds; FindTableSpot(p, eye, way, fitTan, fitLow, _holoSize.Value, out _, out _, out _); again += " " + spent.ToString("F0") + "ms, again " + (fitClock.Elapsed.TotalMilliseconds - began).ToString("F1") + "ms;"; }
                            float past = OffScreen(new Vector3(land.x, p.y, land.z), eye, way, fitTan, wide) + 0f; all++; sizes += wide; if (BelowScreen(new Vector3(land.x, p.y, land.z), eye, way, fitLow, wide) > 0.1f) cut++; if (past > 0.04f) off++; if (past > 0.3f) far++; if (wide < 4f) small++; int cover = TableHidden(eye, new Vector3(land.x, top + 0.4f, land.z), wide); if (cover > 0) part++; if (cover >= 4) { hidden++; if (weight > 0f) { Hit(eye, new Vector3(land.x, top + 0.4f, land.z), out var by); string who = by.collider ? "[" + by.collider.name + "] in [" + (by.collider.transform.parent ? by.collider.transform.parent.name : "none") + "] " + by.collider.GetType().Name + " " + by.collider.bounds.size.ToString("F0") + (by.collider.GetComponent<Renderer>() is Renderer seen && seen.enabled ? "" : " (unseen)") : ""; if (who == "") for (int c = 0; c < 6; c++) if (Hit(eye, new Vector3(land.x, top + 0.4f, land.z) + Quaternion.Euler(0f, 90f - c * 60f, 0f) * Vector3.forward * wide * 0.85f, out var edge)) { who = "corners: " + edge.collider.name + (edge.collider.GetComponent<Renderer>() is Renderer shown && shown.enabled ? "" : " (unseen)"); break; } fitBy.TryGetValue(who, out int had); fitBy[who] = had + 1; fitWhere = p.ToString("F1") + " yaw " + k * 45 + " eye " + eye.ToString("F1") + " land " + land.ToString("F1") + " half " + wide.ToString("F1"); } if (weight == 0f && cover > _fitCover) { _fitCover = cover; _fitAt = p; _fitYaw = k * 45; } }
                            if (past > worst) { worst = past; worstAt = p.ToString("F1") + " yaw " + k * 45; }
                        }
                        AutoLog("holofit " + step[1] + (weight > 0f ? " new" : " old") + ": " + all + " views (" + inRock + " in rock left out), past the screen edge " + off + ", by much " + far + ", worst " + worst.ToString("F2") + " at " + worstAt + ", half or more hidden " + hidden + ", some hidden " + part + ", near edge cut " + cut + ", small " + small + ", mean half width " + (sizes / Math.Max(1, all)).ToString("F1") + "m, slowest " + slowest.ToString("F2") + "ms, over 10ms " + over10 + again + " all " + fitClock.ElapsedMilliseconds + "ms");
                        yield return null;
                    }
                    _holoFitWeight = 40f; foreach (var pair in fitBy) AutoLog("   hidden by " + pair.Key + " x" + pair.Value); AutoLog("   last: " + fitWhere); break;
                }
                case "grassback": // the same view with the grass still there
                    ShowGrass(); yield return new WaitForSecondsRealtime(0.3f); break;
                case "tograss":
                {
                    // Stand 8 m short of the thickest grass that has open, level ground around it.
                    var clumps = new List<Vector3>(); foreach (var r in FindObjectsOfType<MeshRenderer>()) if (r.name.IndexOf("grass", StringComparison.OrdinalIgnoreCase) >= 0 && r.name.EndsWith("LOD0") && r.bounds.size.y < 9f) clumps.Add(r.bounds.center);
                    bool Under(Vector3 p, out RaycastHit hit) => Physics.Raycast(p + Vector3.up * 12f, Vector3.down, out hit, 24f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore);
                    int most = -1; Vector3 stand = LocalBody().footPosition;
                    foreach (var c in clumps)
                    {
                        int n = 0; foreach (var o in clumps) if ((o - c).sqrMagnitude < 49f) n++;
                        if (n <= most || !Under(c, out var on) || !Under(c + new Vector3(0f, 0f, -8f), out var at) || Mathf.Abs(on.point.y - at.point.y) > 1.2f) continue;
                        if (!Under(c + new Vector3(5f, 0f, 0f), out var e) || !Under(c + new Vector3(-5f, 0f, 0f), out var w) || Mathf.Abs(e.point.y - w.point.y) > 2f || Mathf.Abs(e.point.y - on.point.y) > 1.5f) continue;
                        most = n; stand = at.point;
                    }
                    AutoLog("tograss: " + clumps.Count + " clumps, " + most + " together"); var iv = System.Globalization.CultureInfo.InvariantCulture;
                    Submit("sc_test_position " + stand.x.ToString("F1", iv) + " " + (stand.y + 1f).ToString("F1", iv) + " " + stand.z.ToString("F1", iv)); yield return new WaitForSecondsRealtime(1.5f);
                    break;
                }
                case "grass": // what stands on the ground where the map lies
                    var grassClock = System.Diagnostics.Stopwatch.StartNew(); var allMeshes = FindObjectsOfType<MeshRenderer>(); double grassTook = grassClock.Elapsed.TotalMilliseconds;
                    var grassKinds = new SortedDictionary<string, int>(); Vector3 grassMid = WholeReady ? _holoCentre : LocalBody().footPosition;
                    foreach (var r in allMeshes)
                    {
                        var b = r.bounds; if (!r.enabled || !r.gameObject.activeInHierarchy || Mathf.Abs(b.center.x - grassMid.x) > b.extents.x + 6.5f || Mathf.Abs(b.center.z - grassMid.z) > b.extents.z + 6.5f || Mathf.Abs(b.center.y - grassMid.y) > b.extents.y + 2f) continue;
                        if (_wholePanel && r.transform.IsChildOf(_wholePanel.transform)) continue; var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                        string key = r.name + " | " + (r.sharedMaterial ? r.sharedMaterial.name + " | " + r.sharedMaterial.shader.name : "-") + " | size " + b.size.ToString("F1") + " | " + (mesh ? mesh.vertexCount + "v readable " + mesh.isReadable : "-") + " | collider " + (bool)r.GetComponent<Collider>() + " batch " + r.isPartOfStaticBatch;
                        grassKinds.TryGetValue(key, out int n); grassKinds[key] = n + 1;
                    }
                    AutoLog("grass " + step[1] + ": " + allMeshes.Length + " renderers, " + _holoGrass.Count + " clumps hidden (" + _holoState + "), found in " + grassTook.ToString("F1") + "ms");
                    foreach (var pair in grassKinds) AutoLog("   x" + pair.Value + " " + pair.Key);
                    break;
                case "holodie":
                    // Lets its light run out, as after HologramSeconds.
                    if (WholeStageOpen) PutOutHologram(HoloDie);
                    break;
                case "holoquick":
                    // Throw without waiting, to look at the flight and the opening.
                    _holoForever = true; ToggleWholeStage();
                    break;
                case "wholedump":
                    yield return new WaitForEndOfFrame();
                    DumpWholeStage(Path.Combine(_autoCheckOut ?? BepInEx.Paths.BepInExRootPath, step[1])); AutoLog(WholeFogReport());
                    break;
                case "capture":
                    yield return new WaitForEndOfFrame();
                    CaptureMinimap(Path.Combine(_autoCheckOut ?? BepInEx.Paths.BepInExRootPath, step[1] + ".png"));
                    break;
                case "screen":
                    // Whole game window, HUD included (minimap icons; v0.7.187).
                    ScreenCapture.CaptureScreenshot(Path.Combine(_autoCheckOut ?? BepInEx.Paths.BepInExRootPath, step[1] + ".png"));
                    yield return new WaitForSecondsRealtime(0.5f);
                    break;
                case "markers":
                {
                    // Map icons: where each sits on the panel vs where the map
                    // camera draws its anchor (v0.7.187).
                    var snaps = _minimapInteractables.Diagnostics(_minimapRawImage, _minimapCamera, _minimapPointsHolder, ScaleMarkerPoint);
                    var body = LocalBody();
                    int shown = 0;
                    foreach (var s in snaps)
                    {
                        if (!s.visible) continue;
                        shown++;
                        AutoLog("marker " + s.name + " " + s.anchorKind + " at " + s.worldAnchor.ToString("F1") + (body ? " dist " + Vector3.Distance(body.footPosition, s.worldAnchor).ToString("F0") : "") +
                            " panel " + s.panelPosition.ToString("F1") + " expected " + s.expectedPanelPosition.ToString("F1") + " err " + s.errorPixels.ToString("F2") + "px rel " + s.relativeHeight.ToString("F1"));
                    }
                    AutoLog("markers " + snaps.Length + " known, " + shown + " shown, worst error " + _minimapInteractables.MaximumProjectionErrorPixels.ToString("F2") + "px, model top " + _modelTop.ToString("F1"));
                    break;
                }
                case "console":
                    Submit(string.Join(" ", step, 1, step.Length - 1));
                    yield return null;
                    break;
                case "roof":
                    // HideRoofsAbove for this test (run-autocheck.ps1 restores the config).
                    _minimapRoofHeight.Value = F(1);
                    _floorGrid.Clear(); _gridSubmitted.Clear(); _gridSignatures.Clear(); _gridOutlineKey = (-1, 0f); _gridStepWallVersion = -1;
                    break;
                case "fetch":
                {
                    // Copy a file the game wrote under BepInEx into the results.
                    string source = Path.Combine(BepInEx.Paths.BepInExRootPath, step[1]);
                    if (File.Exists(source) && _autoCheckOut != null) { File.Copy(source, Path.Combine(_autoCheckOut, step[1]), true); AutoLog("fetched " + step[1]); }
                    else AutoLog("fetch: missing " + step[1]);
                    break;
                }
                case "mark":
                    // Start timing the map from here (v0.7.101).
                    _autoMarkTime = Time.realtimeSinceStartup; _autoMarkFrame = Time.frameCount; _autoMarkBuilds = _minimapBuildsCompleted;
                    _minimapStageCpu.Clear(); _minimapStageAlloc.Clear(); _minimapBuildGcs = 0;
                    break;
                case "mapready":
                {
                    // Ready: two completed builds in a row leave the map's contents
                    // unchanged. Reports seconds since "mark" and CPU per stage.
                    float until = Time.realtimeSinceStartup + (step.Length > 1 ? F(1) : 60f);
                    string last = null; int seenBuild = _minimapBuildsCompleted, stable = 0;
                    float secondBuild = float.NaN; var builds = new System.Text.StringBuilder();
                    // What ReadyForTerrain waits on, once a second until the first
                    // build: meshes/index pending/surface cells/waiting (v0.7.105).
                    var waits = new System.Text.StringBuilder(); float nextWait = 0f, lastBuildAt = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup < until && stable < 2)
                    {
                        yield return null;
                        // Idle also counts as settled (v0.7.124): since v0.7.123 the map
                        // often stops rebuilding after two builds, so no third came.
                        if (_minimapBuildsCompleted >= _autoMarkBuilds + 2 && _minimapBuild == null && !_minimapMeshDirty &&
                            Time.realtimeSinceStartup - lastBuildAt >= 4f) { stable = 2; break; }
                        if (_minimapBuildsCompleted == _autoMarkBuilds && Time.realtimeSinceStartup >= nextWait)
                        {
                            nextWait = Time.realtimeSinceStartup + 1f;
                            var n = _nativeTerrainContours;
                            waits.Append(' ').Append((Time.realtimeSinceStartup - _autoMarkTime).ToString("F0", inv)).Append("s:")
                                .Append(n.PendingMeshes).Append('/').Append(n.SurfaceIndexPending ? 1 : 0).Append('/')
                                .Append(n.PendingSurfaceCells).Append('/').Append(n.SurfaceCacheWaiting ? 1 : 0)
                                .Append(_minimapBuild != null ? "b" : "").Append(_minimapMeshDirty ? "d" : "");
                        }
                        if (_minimapBuildsCompleted == seenBuild) continue;
                        seenBuild = _minimapBuildsCompleted; lastBuildAt = Time.realtimeSinceStartup;
                        if (_minimapBuildsCompleted >= _autoMarkBuilds + 2 && float.IsNaN(secondBuild)) secondBuild = Time.realtimeSinceStartup - _autoMarkTime;
                        // Grid cells and step walls; surface face counts jitter with the
                        // survivor's height, so they are reported but not compared.
                        string now = _floorGrid.CellCount + "/" + _gridStepWalls.Count;
                        builds.Append(' ').Append((Time.realtimeSinceStartup - _autoMarkTime).ToString("F1", inv)).Append("s:").Append(now);
                        stable = now == last ? stable + 1 : 0; last = now;
                    }
                    AutoLog("builds after mark:" + builds + " | second build done " + secondBuild.ToString("F1", inv) + "s");
                    AutoLog("waiting (meshes/index/cells/waiting, b=building d=dirty):" + waits + " | surface index " + _nativeTerrainContours.SurfaceIndexStats);
                    float seconds = Time.realtimeSinceStartup - _autoMarkTime;
                    int frames = Time.frameCount - _autoMarkFrame;
                    double total = 0; foreach (var v in _minimapStageCpu.Values) total += v;
                    var top = new List<KeyValuePair<string, double>>(_minimapStageCpu);
                    top.Sort((a, b) => b.Value.CompareTo(a.Value));
                    var text = new System.Text.StringBuilder();
                    for (int i = 0; i < top.Count && i < 10; i++) text.Append(" | ").Append(top[i].Key).Append(' ').Append(top[i].Value.ToString("F0", inv)).Append("ms");
                    AutoLog((stable >= 2 ? "map ready " : "map NOT stable ") + seconds.ToString("F1", inv) + "s after mark, " + frames + " frames (" + (frames / Mathf.Max(0.01f, seconds)).ToString("F0", inv) + " fps), builds " + _minimapBuildsCompleted +
                        ", build CPU " + total.ToString("F0", inv) + "ms (" + last + " cells/faces/steps/walls)" + text);
                    var allocs = new List<KeyValuePair<string, long>>(_minimapStageAlloc);
                    allocs.Sort((a, b) => b.Value.CompareTo(a.Value));
                    var allocText = new System.Text.StringBuilder();
                    for (int i = 0; i < allocs.Count && i < 8; i++) allocText.Append(" | ").Append(allocs[i].Key).Append(' ').Append((allocs[i].Value / 1024).ToString(inv)).Append("KB");
                    AutoLog("build allocations, GCs " + _minimapBuildGcs + allocText);
                    break;
                }
                case "survey":
                {
                    // Map the whole stage into the disk cache (v0.7.138): teleport over
                    // a grid of ground points across the stage's world colliders and
                    // wait at each until its map is built, then save.
                    //   survey [spacing m = 190] [seconds per spot = 12]
                    if (_autoStageSkipped) { _autoStageSkipped = false; break; }
                    float spacing = step.Length > 1 ? F(1) : 190f, perSpot = step.Length > 2 ? F(2) : 30f;
                    float started = Time.realtimeSinceStartup;
                    int world = LayerMask.GetMask("World");
                    bool any = false; var bounds = new Bounds();
                    foreach (var c in UnityEngine.Object.FindObjectsOfType<Collider>())
                    {
                        if (!c || !c.enabled || c.isTrigger || ((1 << c.gameObject.layer) & world) == 0) continue;
                        if (!any) { bounds = c.bounds; any = true; } else bounds.Encapsulate(c.bounds);
                    }
                    if (!any) { AutoLog("survey: no world colliders"); break; }
                    // Ground spots first (rays are cheap); only spots with ground count
                    // toward the cap of 150, since backdrop colliders make the bounds
                    // mostly empty (live v0.7.140: Rallypoint spacing grew to 332m).
                    var spots = new List<Vector3>(); int skipped = 0;
                    // Preferred (v0.7.142): the stage's ground nodes, the walkable
                    // navigation points monsters use, so spots cover exactly the
                    // playable area. One node per spacing square, the one nearest
                    // its centre; rows in serpentine order.
                    var graph = SceneInfo.instance ? SceneInfo.instance.groundNodes : null;
                    int nodeCount = graph ? graph.GetNodeCount() : 0;
                    if (nodeCount > 0)
                    {
                        var best = new Dictionary<(int, int), Vector3>();
                        for (int i = 0; i < nodeCount; i++)
                        {
                            if (!graph.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex { nodeIndex = i }, out Vector3 p)) continue;
                            var key = (Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.z / spacing));
                            Vector2 centre = new Vector2((key.Item1 + 0.5f) * spacing, (key.Item2 + 0.5f) * spacing);
                            if (!best.TryGetValue(key, out var had) || (new Vector2(p.x, p.z) - centre).sqrMagnitude < (new Vector2(had.x, had.z) - centre).sqrMagnitude) best[key] = p;
                        }
                        var keys = new List<(int, int)>(best.Keys);
                        keys.Sort((a, b) => a.Item2 != b.Item2 ? a.Item2.CompareTo(b.Item2) : (a.Item2 % 2 == 0 ? a.Item1.CompareTo(b.Item1) : b.Item1.CompareTo(a.Item1)));
                        foreach (var key in keys) spots.Add(best[key] + Vector3.up);
                        AutoLog("survey: " + spots.Count + " spots from " + nodeCount + " ground nodes");
                    }
                    bool fromNodes = spots.Count > 0;
                    for (int attempt = 0; !fromNodes && attempt < 12; attempt++)
                    {
                        spots.Clear(); skipped = 0;
                        int nx = Mathf.Max(1, Mathf.CeilToInt(bounds.size.x / spacing)), nz = Mathf.Max(1, Mathf.CeilToInt(bounds.size.z / spacing));
                        for (int iz = 0; iz < nz; iz++)
                            for (int k = 0; k < nx; k++)
                            {
                                int ix = iz % 2 == 0 ? k : nx - 1 - k; // Serpentine: short jumps.
                                float x = bounds.min.x + (ix + 0.5f) * bounds.size.x / nx, z = bounds.min.z + (iz + 0.5f) * bounds.size.z / nz;
                                if (Physics.Raycast(new Vector3(x, bounds.max.y + 10f, z), Vector3.down, out var hit, bounds.size.y + 20f, world, QueryTriggerInteraction.Ignore))
                                    spots.Add(hit.point + Vector3.up);
                                else skipped++;
                            }
                        if (spots.Count <= 150) break;
                        spacing *= 1.15f;
                    }
                    int visited = 0, timedOut = 0, cellsBefore = _mapCells.Count;
                    _nativeTerrainContours.SurveyBoost = true; _modelMapSuspended = true;
                    var reasons = new System.Text.StringBuilder();
                    foreach (var spot in spots)
                        {
                            Submit("sc_test_position " + spot.x.ToString("F2", inv) + " " + spot.y.ToString("F2", inv) + " " + spot.z.ToString("F2", inv));
                            yield return null; yield return null;
                            int builds = _minimapBuildsCompleted;
                            float until = Time.realtimeSinceStartup + perSpot, from = Time.realtimeSinceStartup;
                            bool done = false; int target = -1;
                            while (Time.realtimeSinceStartup < until)
                            {
                                yield return null;
                                if (Time.realtimeSinceStartup - from < 1f || _nativeTerrainContours.ScanPending || _mapCacheDeferred.Count > 0) continue;
                                // Scan done: one build that starts after it has sampled
                                // everything (the map may keep rebuilding as the survivor
                                // settles: live v0.7.139), or there is nothing to build.
                                if (target < 0) target = _minimapBuildsCompleted + (_minimapBuild != null ? 2 : 1);
                                if (_minimapBuildsCompleted >= target || (_minimapBuild == null && !_minimapMeshDirty)) { done = true; break; }
                            }
                            visited++;
                            if (!done)
                            {
                                timedOut++;
                                var n = _nativeTerrainContours;
                                reasons.Append(' ').Append(visited).Append(':').Append(_minimapBuildsCompleted - builds).Append("b ")
                                    .Append(n.PendingMeshes).Append('/').Append(n.SurfaceIndexPending ? 1 : 0).Append('/').Append(n.PendingSurfaceCells)
                                    .Append(" q").Append(_mapCacheDeferred.Count).Append(_minimapBuild != null ? " building" : "").Append(_minimapMeshDirty ? " dirty" : "");
                            }
                        }
                    _nativeTerrainContours.SurveyBoost = false; _modelMapSuspended = false;
                    SaveMapCache(true);
                    AutoLog("survey " + (_mapCells.Scene ?? "?") + ": " + visited + " spots (" + timedOut + " timed out, " + skipped + " without ground), spacing " + spacing.ToString("F0", inv) +
                        "m, area " + bounds.size.x.ToString("F0", inv) + "x" + bounds.size.z.ToString("F0", inv) + "m, cells " + cellsBefore + " -> " + _mapCells.Count +
                        ", confirmed " + _mapCells.Verified + ", sampled " + _floorGrid.ResampledCells + ", probe tiles " + _nativeTerrainContours.ProbedTiles + " (" + _nativeTerrainContours.ProbeSourceCount + " sources), " + (Time.realtimeSinceStartup - started).ToString("F0", inv) + "s" + (reasons.Length > 0 ? " | timeouts (builds, meshes/index/cells, queued):" + reasons : ""));
                    break;
                }
                case "quit":
                    break;
                default:
                    throw new InvalidOperationException("unknown command " + step[0]);
            }
        }

        // What the minimap costs (v0.7.192): frame times with the map off, on,
        // and on without its crack fill, taking turns while the survivor paces
        // to and fro. The frame cap is lifted for this measurement only (not
        // through the saved settings).
        private bool _framesWhole;
        private bool _framesFloat; // compare the floating model with the round map
        private int _fightSize, _fightKills, _fightSpawned;
        // Each round: every setting once for a second (the first 0.35s left out), in
        // turning order; the cost is the mean of the differences within a round.
        private IEnumerator ThinLines(string label, int spots, Rect? area)
        {
            var nodes = SceneInfo.instance ? SceneInfo.instance.groundNodes : null; int size = _minimapTexture.width; var read = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var places = new List<Vector3>(); for (int i = 0; nodes && i < nodes.GetNodeCount(); i++) if (nodes.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex(i), out Vector3 p) && (area == null || area.Value.Contains(new Vector2(p.x, p.z)))) places.Add(p);
            int count = places.Count; var tour = new List<Vector3>(); for (int s = 0; s < spots && count > 0; s++) tour.Add(places[(int)((s + 0.5f) * count / spots)]); var rows = new Dictionary<Vector3, int>(); bool again = false;
            int found = 0, done = 0, saved = 0, longest = 0; var inv = CultureInfo.InvariantCulture; var lengths = new List<int>();
            float[] Shot(string without)
            {
                _mapWithout = without;
                foreach (var page in _modelPages.Values) { ShowPage(page, true); if (without == "fill") page.Fill.enabled = false; if (without == "lines" && page.LineRenderer) page.LineRenderer.enabled = false; if (without == "pits" && page.PitRenderer) page.PitRenderer.enabled = false; }
                _minimapCamera.Render(); var active = RenderTexture.active; RenderTexture.active = _minimapTexture; read.ReadPixels(new Rect(0, 0, size, size), 0, 0); RenderTexture.active = active;
                var raw = read.GetRawTextureData(); var light = new float[size * size]; for (int i = 0; i < light.Length; i++) { float solid = raw[i * 4 + 3] / 255f; light[i] = (raw[i * 4] * 0.3f + raw[i * 4 + 1] * 0.59f + raw[i * 4 + 2] * 0.11f) * solid + 12f * (1f - solid); } return light;
            }
            // Longest run of rows with a narrow streak, moving at most a pixel a row; short gaps count as the same line.
            (int Rows, int X, int Y, int X2, int Y2) Longest(float[] l)
            {
                var best = (0, 0, 0, 0, 0); var run = new int[size]; var gap = new int[size]; var from = new int[size]; var run2 = new int[size]; var gap2 = new int[size]; var from2 = new int[size];
                for (int y = 2; y < size - 2; y++)
                {
                    for (int x = 6; x < size - 6; x++)
                    {
                        int p = y * size + x; float side = Mathf.Abs(l[p - 4] - l[p + 4]), up = Mathf.Min(l[p] - l[p - 4], l[p] - l[p + 4]), down = Mathf.Min(l[p - 4] - l[p], l[p + 4] - l[p]); bool streak = side < 9f && (up > 6f || down > 6f);
                        int k = x; if (run[x - 1] > run[k]) k = x - 1; if (run[x + 1] > run[k]) k = x + 1;
                        run2[x] = streak ? run[k] + 1 : gap[k] < 5 && run[x] > 0 ? run[x] : 0; gap2[x] = streak ? 0 : gap[x] + 1; from2[x] = run2[x] == 1 && streak ? p : streak ? from[k] : from[x];
                        if (streak && run2[x] > best.Item1) best = (run2[x], from2[x] % size, from2[x] / size, x, y);
                    }
                    (run, run2) = (run2, run); (gap, gap2) = (gap2, gap); (from, from2) = (from2, from);
                }
                return best;
            }
            for (int s = 0; s <= tour.Count; s++)
            {
                // Second round: back to the worst spots, for pictures and causes.
                if (s == tour.Count) { if (again) break; again = true; tour = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(System.Linq.Enumerable.Where(tour, p => rows[p] >= 60), p => rows[p]), 8)); s = -1; continue; }
                Vector3 at = tour[s];
                Submit("sc_test_position " + at.x.ToString(inv) + " " + (at.y + 1f).ToString(inv) + " " + at.z.ToString(inv)); yield return new WaitForSecondsRealtime(0.35f);
                float until = Time.realtimeSinceStartup + 4f; while (Time.realtimeSinceStartup < until && (_modelWanted.Count > 0 || ModelJobs() > 0)) yield return null;
                yield return new WaitForEndOfFrame(); var line = Longest(Shot("none"));
                if (!again) { done++; rows[at] = line.Rows; lengths.Add(line.Rows); longest = Mathf.Max(longest, line.Rows); if (line.Rows >= 60) found++; continue; }
                saved++;
                string layers = ""; foreach (string part in new[] { "fill", "lines", "pits", "glow", "glass", "deep", "skirt" }) layers += " " + part + ":" + Longest(Shot(part)).Rows;
                _mapWithout = ""; foreach (var page in _modelPages.Values) ShowPage(page, true); Shot("none"); File.WriteAllBytes(Path.Combine(_autoCheckOut ?? BepInEx.Paths.BepInExRootPath, "line-" + label + "-" + saved + ".png"), read.EncodeToPNG());
                AutoLog("line " + label + " " + saved + ": " + line.Rows + " rows from " + line.X + "," + (size - 1 - line.Y) + " to " + line.X2 + "," + (size - 1 - line.Y2) + " (from the top left) at " + at.ToString("F1") + ", without" + layers);
                foreach (int off in new[] { -5, 0, 5 })
                {
                    var ray = _minimapCamera.ViewportPointToRay(new Vector3(((line.X + line.X2) * 0.5f + off + 0.5f) / size, ((line.Y + line.Y2) * 0.5f + 0.5f) / size, 0f));
                    Vector3 World(Vector3 v) { v = (v - _blockAt) / MinimapWorldScale; v.y /= MapElevation.VerticalScale; return v + _blockFoot; }
                    Vector3 o = World(ray.origin), d = World(ray.origin + ray.direction) - o; string what = ""; int n = 0;
                    foreach (var hit in _modelMap.RayHits(o.x, o.y, o.z, d.x, d.y, d.z)) { if (n++ > 3) break; Vector3 h = o + d * hit.At; what += " | " + h.ToString("F1") + " facing " + hit.Facing + (hit.Big ? " big" : "") + " [" + string.Join(" ", System.Linq.Enumerable.Select(hit.Corners, c => c.ToString("F1", inv))) + "]"; }
                    AutoLog("   " + off + "px:" + what);
                }
            }
            _mapWithout = ""; foreach (var page in _modelPages.Values) ShowPage(page, true); _minimapSceneVersion++; Destroy(read);
            AutoLog("lines " + label + ": " + found + " of " + done + " spots with a line of 60 rows or more, longest " + longest + " | " + string.Join(" ", lengths));
        }
        private IEnumerator Cracks(string label, int spots)
        {
            var sides = new[] { 0f, 0.1f, 0.25f, 0.5f }; var total = new long[sides.Length]; var worst = new int[sides.Length]; var rows = new List<string>(); float was = ModelFillSide;
            var nodes = SceneInfo.instance ? SceneInfo.instance.groundNodes : null; int count = nodes ? nodes.GetNodeCount() : 0; int size = _minimapTexture.width; var read = new Texture2D(size, size, TextureFormat.RGB24, false); int done = 0;
            byte[] Shot(Color back)
            {
                var keep = _minimapCamera.backgroundColor; _minimapCamera.backgroundColor = back; _minimapCamera.Render(); _minimapCamera.backgroundColor = keep; var active = RenderTexture.active; RenderTexture.active = _minimapTexture;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0); RenderTexture.active = active; return read.GetRawTextureData();
            }
            for (int s = 0; s < spots && count > 0; s++)
            {
                if (!nodes.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex((int)((s + 0.5f) * count / spots)), out Vector3 at)) continue;
                // Where cuts run straight at the camera: beside a line of the 12m grid.
                at.x = Mathf.Round(at.x / ModelMap.CellSize) * ModelMap.CellSize + new[] { 0.05f, 0.4f, -0.4f, 1.2f }[s % 4];
                Submit("sc_test_position " + at.x.ToString(CultureInfo.InvariantCulture) + " " + (at.y + 1f).ToString(CultureInfo.InvariantCulture) + " " + at.z.ToString(CultureInfo.InvariantCulture)); yield return new WaitForSecondsRealtime(0.4f);
                float until = Time.realtimeSinceStartup + 4f; while (Time.realtimeSinceStartup < until && (_modelWanted.Count > 0 || ModelJobs() > 0)) yield return null;
                yield return new WaitForEndOfFrame(); done++; var row = new int[sides.Length];
                for (int k = 0; k < sides.Length; k++)
                {
                    foreach (var page in _modelPages.Values) page.Fill.transform.localPosition = new Vector3(sides[k], -ModelFillDrop, 0f);
                    _mapWithout = "all"; var dark = Shot(Color.black); var light = Shot(Color.white); _mapWithout = "";
                    // Black and white behind the map differ only where one sees through it.
                    int Through(int x, int y) => light[(y * size + x) * 3 + 1] - dark[(y * size + x) * 3 + 1]; int n = 0;
                    for (int y = 3; y < size - 3; y++) for (int x = 3; x < size - 3; x++) if (Through(x, y) > 40 && (Through(x - 3, y) < 10 && Through(x + 3, y) < 10 || Through(x, y - 3) < 10 && Through(x, y + 3) < 10)) n++;
                    row[k] = n; total[k] += n; worst[k] = Mathf.Max(worst[k], n);
                }
                rows.Add(string.Join("/", row));
            }
            foreach (var page in _modelPages.Values) page.Fill.transform.localPosition = new Vector3(was, -ModelFillDrop, 0f); _minimapSceneVersion++; Destroy(read);
            AutoLog("cracks " + label + ": " + done + " spots, see-through pixels in all with the copy moved " + string.Join("/", sides) + "m: " + string.Join("/", total) + ", worst spot " + string.Join("/", worst) + " | " + string.Join(" ", rows));
        }
        private IEnumerator OnScreen(string label)
        {
            var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false); Color32[] with = null; float scale = Time.timeScale;
            for (int k = 0; k < 2; k++)
            {
                _minimapPanelObject.GetComponent<Canvas>().enabled = k == 0; Time.timeScale = 0f; yield return null; yield return new WaitForEndOfFrame();
                texture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); if (k == 0) with = texture.GetPixels32();
            }
            var without = texture.GetPixels32(); _minimapPanelObject.GetComponent<Canvas>().enabled = true; Time.timeScale = scale; Destroy(texture);
            int changed = 0, corner = 0, w = Screen.width, h = Screen.height;
            for (int y = 0; y < h; y += 2) for (int x = 0; x < w; x += 2) { var a = with[y * w + x]; var b = without[y * w + x]; if (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 30) continue; changed++; if (x > w * 0.8f && y < h * 0.5f) corner++; }
            float share = corner * 400f / (w * h); AutoLog("onscreen " + label + ": " + (share > 1f ? "ok" : "MISSING") + ", minimap changes " + share.ToString("F1") + "% of the screen in its corner, " + ((changed - corner) * 400f / (w * h)).ToString("F1") + "% elsewhere");
        }
        private static float Worst(List<float> all, float share) { if (all.Count == 0) return 0f; all.Sort(); return all[Mathf.Min(all.Count - 1, (int)(all.Count * share))]; }
        private bool _mapTestHidden; // the auto-check's "no map" while the projector is out
        private IEnumerator PairFrames(string label, int rounds, bool big)
        {
            var names = big ? new[] { "no map", "minimap", "both maps" } : new[] { "no map", "all at once", "in turns" }; int nm = names.Length, parts = MapCpuNames.Length;
            var mean = new float[nm, rounds]; var slow = new int[nm]; var late = new int[nm]; var every = new List<float>[nm]; for (int m = 0; m < nm; m++) every[m] = new List<float>(); var count = new int[nm]; var own = new long[nm]; var part = new long[nm, parts];
            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate; bool enabled = _minimapEnabled.Value;
            if (big) { _holoForever = true; if (!WholeStageOpen) ToggleWholeStage(); yield return new WaitForSecondsRealtime(3f); }
            try
            {
                for (int r = 0; r < rounds; r++)
                    for (int k = 0; k < nm; k++)
                    {
                        int mode = (k + r) % nm; _mapTakeTurns = big || mode == 2; bool on = big || mode != 0;
                        if (_minimapEnabled.Value != on) { _minimapEnabled.Value = on; ApplyMinimapRuntimeState(on); }
                        _holoTestHidden = big && mode != 2; _mapTestHidden = big && mode == 0;
                        float begin = Time.realtimeSinceStartup, sum = 0f; int n = 0; bool counting = false;
                        while (Time.realtimeSinceStartup - begin < 1f)
                        {
                            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; var body = LocalBody();
                            if (body && body.characterMotor) body.characterMotor.rootMotion += new Vector3(r % 2 == 0 ? 7f : -7f, 0, 0) * Time.deltaTime;
                            yield return null; if (Time.realtimeSinceStartup - begin < 0.35f) continue;
                            if (!counting) { counting = true; own[mode] -= _mapCpuLate + _mapCpuDraw; for (int q = 0; q < parts; q++) part[mode, q] -= _mapCpuPart[q]; continue; }
                            float ms = Time.unscaledDeltaTime * 1000f; sum += ms; n++; every[mode].Add(ms); if (ms > 16.9f) late[mode]++; if (ms > 33.3f) slow[mode]++;
                        }
                        if (counting) { own[mode] += _mapCpuLate + _mapCpuDraw; for (int q = 0; q < parts; q++) part[mode, q] += _mapCpuPart[q]; }
                        count[mode] += n; mean[mode, r] = n > 0 ? sum / n : 650f;
                    }
            }
            finally
            {
                _mapTakeTurns = true; _holoTestHidden = _mapTestHidden = false; QualitySettings.vSyncCount = vsync; Application.targetFrameRate = cap; _minimapEnabled.Value = enabled; ApplyMinimapRuntimeState(enabled);
                if (big) { _holoForever = false; if (WholeStageOpen) ToggleWholeStage(); }
            }
            for (int m = 0; m < nm; m++)
            {
                double all = 0, d = 0, dd = 0; for (int r = 0; r < rounds; r++) { all += mean[m, r]; double x = mean[m, r] - mean[0, r]; d += x; dd += x * x; }
                d /= rounds; double error = Math.Sqrt(Math.Max(0, dd / rounds - d * d) / Math.Max(1, rounds - 1)); var text = new System.Text.StringBuilder(); double tick = 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, count[m]);
                for (int q = 0; q < parts; q++) text.Append(", ").Append(MapCpuNames[q]).Append(' ').Append((part[m, q] * tick).ToString("F2"));
                AutoLog("pairs " + label + " " + names[m] + ": mean " + (all / rounds).ToString("F1") + "ms, added " + d.ToString("F1") + " +- " + error.ToString("F1") + "ms, " + (1000.0 * rounds / all).ToString("F0") + " fps, 1 in 100 over " + Worst(every[m], 0.99f).ToString("F1") + "ms, worst " + Worst(every[m], 1f).ToString("F1") + "ms, under 60fps " + (100f * late[m] / Mathf.Max(1, count[m])).ToString("F1") + "%, over 33ms " + (100f * slow[m] / Mathf.Max(1, count[m])).ToString("F1") + "% of " + count[m] + " | own " + (own[m] * tick).ToString("F2") + "ms" + text);
            }
        }
        private static void GiveFightItems()
        {
            var body = LocalBody(); if (!body || !body.inventory) return;
            foreach (var item in new[] { RoR2Content.Items.ExplodeOnDeath, RoR2Content.Items.IgniteOnKill, RoR2Content.Items.Dagger }) body.inventory.GiveItem(item, 3);
        }
        private IEnumerator Fight()
        {
            var kinds = new[] { "LemurianMaster", "BeetleMaster", "WispMaster", "GolemMaster", "LemurianBruiserMaster", "GreaterWispMaster" }; int n = 0; float nextKill = 0f, nextSpawn = 0f; string scene = SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : "";
            while (_fightSize > 0 && SceneCatalog.mostRecentSceneDef && SceneCatalog.mostRecentSceneDef.cachedName == scene)
            {
                yield return null; var body = LocalBody(); if (!body) continue;
                var members = TeamComponent.GetTeamMembers(TeamIndex.Monster);
                if (members.Count < _fightSize && (Time.time >= nextSpawn || _fightSpawned < _fightSize))
                {
                    nextSpawn = Time.time + 0.2f; // five a second: more than any stage sends
                    var prefab = MasterCatalog.FindMasterPrefab(kinds[n % kinds.Length]); float a = n * 2.4f, r = 12f + n % 5 * 5f; n++; _fightSpawned++;
                    if (prefab) new MasterSummon { masterPrefab = prefab, position = body.footPosition + new Vector3(Mathf.Cos(a) * r, 6f, Mathf.Sin(a) * r), rotation = Quaternion.identity, teamIndexOverride = TeamIndex.Monster, ignoreTeamMemberLimit = true }.Perform();
                }
                if (Time.time < nextKill || members.Count < _fightSize / 2) continue;
                // Whoever has fallen or strayed goes first, so the fight stays around the survivor.
                nextKill = Time.time + 0.33f; TeamComponent pick = null; float far = 60f;
                foreach (var m in members) { if (!m) continue; float d = Vector3.Distance(m.transform.position, body.footPosition); if (d > far) { far = d; pick = m; } }
                if (!pick) pick = members[UnityEngine.Random.Range(0, members.Count)];
                if (pick && pick.body && pick.body.healthComponent) { pick.body.healthComponent.Suicide(body.gameObject); _fightKills++; }
            }
        }
        private IEnumerator MeasureFrames(string label, int rounds, float seconds)
        {
            var inv = CultureInfo.InvariantCulture;
            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate;
            bool enabled = _minimapEnabled.Value, fill = _modelFill;
            bool wholeWas = WholeStageOpen;
            var modes = _framesFloat ? new[] { "off", "floating", "round" } : _framesWhole ? new[] { "off", "on", "whole" } : new[] { "off", "on", "nofill", "nomodel", "half" };
            int nm = modes.Length; var times = new List<float>[nm]; for (int m = 0; m < nm; m++) times[m] = new List<float>();
            var collections = new int[nm]; int draws = 0; var late = new long[nm]; var draw = new long[nm]; int parts = MapCpuNames.Length; var part = new long[nm, parts];
            try
            {
                for (int r = 0; r < rounds; r++)
                    for (int k = 0; k < nm; k++)
                    {
                        int mode = (k + r) % nm; // another order each round
                        _minimapEnabled.Value = mode != 0; ApplyMinimapRuntimeState(mode != 0);
                        { _holoForever = true; bool open = _framesWhole && mode == 2; if (WholeStageOpen != open) ToggleWholeStage(); }
                        _modelFill = _framesWhole || _framesFloat || mode != 2; if (_framesFloat) _floatingMap.Value = mode != 2; foreach (var page in _modelPages.Values) ShowPage(page, true);
                        _modelHiddenForTest = mode == 3; MapRedrawEvery = mode == 4 ? 2 : 1;
                        float begin = Time.realtimeSinceStartup, settle = 2f; int gc = 0; bool counting = false;
                        while (Time.realtimeSinceStartup - begin < settle + seconds)
                        {
                            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                            float t = Time.realtimeSinceStartup - begin;
                            var body = LocalBody();
                            if (body && body.characterMotor) body.characterMotor.rootMotion += new Vector3(t < (settle + seconds) / 2 ? 7f : -7f, 0, 0) * Time.deltaTime;
                            yield return null;
                            if (_modelMapRoot && _modelMapRoot.activeSelf == _modelHiddenForTest) _modelMapRoot.SetActive(!_modelHiddenForTest);
                            if (t < settle) continue;
                            if (mode == 1) draws = Math.Max(draws, ModelDrawCalls());
                            if (!counting) { counting = true; gc = GC.CollectionCount(0); late[mode] -= _mapCpuLate; draw[mode] -= _mapCpuDraw; for (int q = 0; q < parts; q++) part[mode, q] -= _mapCpuPart[q]; continue; }
                            times[mode].Add(Time.unscaledDeltaTime * 1000f);
                        }
                        collections[mode] += GC.CollectionCount(0) - gc; late[mode] += _mapCpuLate; draw[mode] += _mapCpuDraw; for (int q = 0; q < parts; q++) part[mode, q] += _mapCpuPart[q];
                    }
            }
            finally
            {
                QualitySettings.vSyncCount = vsync; Application.targetFrameRate = cap;
                _minimapEnabled.Value = enabled; ApplyMinimapRuntimeState(enabled);
                _modelFill = fill; foreach (var page in _modelPages.Values) ShowPage(page, true);
                _modelHiddenForTest = false; MapRedrawEvery = 1; _holoForever = false; if (WholeStageOpen != wholeWas) ToggleWholeStage();
            }
            AutoLog("frames " + label + " model draw calls " + draws);
            for (int m = 0; m < nm; m++)
            {
                var s = times[m]; s.Sort(); if (s.Count == 0) continue;
                double sum = 0; int slow = 0; foreach (float x in s) { sum += x; if (x > 33.3f) slow++; }
                AutoLog("frames " + label + " " + modes[m] + ": mean " + (sum / s.Count).ToString("F2", inv) + "ms median " + s[s.Count / 2].ToString("F2", inv) + " p95 " + s[(int)(s.Count * 0.95)].ToString("F2", inv) +
                    " p99 " + s[(int)(s.Count * 0.99)].ToString("F2", inv) + " max " + s[s.Count - 1].ToString("F1", inv) + " over33ms " + slow + " of " + s.Count + " gc " + collections[m] + " | own work: update " + (late[m] * 1000.0 / System.Diagnostics.Stopwatch.Frequency / s.Count).ToString("F2", inv) + "ms edges " + (draw[m] * 1000.0 / System.Diagnostics.Stopwatch.Frequency / s.Count).ToString("F2", inv) + "ms");
                if (m == 0) continue;
                var split = new System.Text.StringBuilder(); for (int q = 0; q < parts; q++) split.Append(q > 0 ? ", " : "").Append(MapCpuNames[q]).Append(' ').Append((part[m, q] * 1000.0 / System.Diagnostics.Stopwatch.Frequency / s.Count).ToString("F2", inv));
                AutoLog("frames " + label + " " + modes[m] + " parts ms: " + split);
            }
        }

        private void RefreshMinimapView()
        {
            UpdateMinimapCameraView();
            _minimapRenderGate.Invalidate();
            var body = LocalBody();
            if (body) RebuildMinimapMesh(body.footPosition);
        }

        private float _autoMarkTime; private int _autoMarkFrame, _autoMarkBuilds;
        private bool _autoCheckGod, _autoStageSkipped;
        private void HoldGod()
        {
            if (!_autoCheckGod || !NetworkServer.active || !Run.instance || Run.instance.participatingPlayerCount != 1) return;
            var body = LocalBody();
            if (body && body.healthComponent && !body.healthComponent.godMode) body.healthComponent.godMode = true;
        }

        private Vector3 _fitAt; private int _fitYaw, _fitCover;
        private static CharacterBody LocalBody() => LocalUserManager.GetFirstLocalUser()?.cachedBody;

        private static void Submit(string command)
        {
            var user = LocalUserManager.GetFirstLocalUser()?.currentNetworkUser;
            RoR2.Console.instance.SubmitCmd(user, command, false);
        }

        private IEnumerator Until(Func<bool> condition, float seconds, string what)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > until) throw new TimeoutException("waiting for " + what);
                yield return null;
            }
        }

        // The survivor starts inside the drop pod, where teleports do nothing.
        private IEnumerator LeavePod()
        {
            float until = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < until)
            {
                var body = LocalBody();
                VehicleSeat seat = null;
                if (body && NetworkServer.active)
                    foreach (var candidate in FindObjectsOfType<VehicleSeat>())
                        if (candidate.currentPassengerBody == body) { seat = candidate; break; }
                if (body && !seat) break;
                // The pod only opens once it has landed; keep trying.
                if (seat) { try { seat.EjectPassenger(body.gameObject); } catch { } }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            yield return new WaitForSecondsRealtime(1f);
        }

        // Session-only mute: sets Wwise's master volume parameter directly and
        // leaves the saved volume setting alone.
        private void MuteForSession()
        {
            try
            {
                var engine = Type.GetType("AkSoundEngine, AK.Wwise.Unity.API");
                var set = engine?.GetMethod("SetRTPCValue", new[] { typeof(string), typeof(float) });
                set?.Invoke(null, new object[] { "Volume_Master", 0f });
                AutoLog(set != null ? "muted" : "mute unavailable");
            }
            catch (Exception e) { AutoLog("mute failed " + e.Message); }
        }

        private IEnumerator LogHologramLife()
        {
            float start = Time.time; var was = _holoState;
            while (_holoState != HoloState.None) { if (_holoState != was) { was = _holoState; AutoLog("hologram " + was + " at " + (Time.time - start).ToString("F1") + "s"); } yield return null; }
            AutoLog("hologram gone at " + (Time.time - start).ToString("F1") + "s, object left: " + (GameObject.Find("SecondChanceHologram") != null));
        }
        private void AimCamera(Vector3 look)
        {
            try
            {
                var rig = _cachedMinimapHud.cameraRigController; bool set = false;
                for (var type = rig.cameraMode.GetType(); type != null && !set; type = type.BaseType)
                    foreach (var field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                        if (field.GetValue(rig.cameraMode) is System.Collections.IDictionary all)
                            foreach (var data in all.Values) { var turn = data?.GetType().GetMethod("SetPitchYawFromLookVector"); if (turn != null) { turn.Invoke(data, new object[] { look }); set = true; } }
                if (!set) AutoLog("aim: no camera data");
            }
            catch (Exception e) { AutoLog("aim failed " + e.Message); }
        }

        private void CaptureMinimap(string path)
        {
            if (!_minimapTexture || !_minimapCamera) { AutoLog("capture skipped: no map camera"); return; }
            RenderTexture previous = RenderTexture.active;
            Texture2D capture = null;
            try
            {
                _minimapCamera.Render();
                var picture = _minimapTexture;
                RenderTexture.active = picture;
                capture = new Texture2D(picture.width, picture.height, TextureFormat.RGB24, false);
                capture.ReadPixels(new Rect(0, 0, capture.width, capture.height), 0, 0);
                capture.Apply();
                File.WriteAllBytes(path, capture.EncodeToPNG());
                var body = LocalBody();
                AutoLog("captured " + Path.GetFileName(path) + (body ? " at " + body.footPosition.ToString("F2") : "") +
                    " flat " + _minimapFlatView.Value + " expanded " + _minimapExpanded +
                    " | walls " + _gridWallQuads + " step walls " + _gridStepWallsDrawn + "/" + _gridStepWalls.Count +
                    // Camera framing in world metres, to overlay world data on captures.
                    " | camera pos " + (_minimapCamera.transform.position / MinimapWorldScale).ToString("F2") +
                    " euler " + _minimapCamera.transform.eulerAngles.ToString("F2") +
                    " halfheight_m " + (_minimapCamera.orthographicSize / MinimapWorldScale).ToString("F2", CultureInfo.InvariantCulture) +
                    " ortho " + _minimapCamera.orthographic + " scene_root " + (_minimapSceneRoot ? _minimapSceneRoot.transform.position.ToString("F3") + " rot " + _minimapSceneRoot.transform.eulerAngles.ToString("F1") : "none"));
            }
            finally
            {
                RenderTexture.active = previous;
                if (capture) Destroy(capture);
            }
        }
    }
}
