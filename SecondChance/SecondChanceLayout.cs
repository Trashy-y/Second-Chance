using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using RoR2;
using UnityEngine;

namespace SecondChance
{
    // Random layouts (v0.7.231). The game switches pieces of some stages on or
    // off at every visit. A stage's model holds every such piece; its .sclayout
    // file says which object of the stage each part was made from, and the
    // minimap leaves out the parts whose object is off on this visit.
    public sealed partial class SecondChancePlugin
    {
        private static string LayoutPath(string scene) => ModelMapPath(scene).Replace(".scmodel", ".sclayout");

        // The same object has the same key on every visit: where it is in the
        // stage's object tree, and its place. Several colliders on one object
        // are told apart by their order.
        private static readonly List<Collider> LayoutSame = new List<Collider>();
        private static string LayoutKey(Collider c)
        {
            var key = new System.Text.StringBuilder(c.name);
            for (var up = c.transform.parent; up; up = up.parent) key.Append('<').Append(up.name);
            var p = c.transform.position;
            c.GetComponents(LayoutSame);
            key.Append('@').Append(Mathf.RoundToInt(p.x * 4)).Append(',').Append(Mathf.RoundToInt(p.y * 4)).Append(',').Append(Mathf.RoundToInt(p.z * 4)).Append('#').Append(LayoutSame.IndexOf(c));
            return key.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').ToString();
        }

        private const float LayoutDrift = 12f; // metres an object may have moved
        private static void LayoutPlace(string key, out string tree, out Vector3 at)
        {
            int p = key.LastIndexOf('@'); tree = key.Substring(0, p + 1); var n = key.Substring(p + 1).Split(',', '#');
            at = new Vector3(int.Parse(n[0]), int.Parse(n[1]), int.Parse(n[2])) / 4f;
        }

        // ---- While playing ----

        private ModelMap _layoutBase, _layoutNext;
        private string _layoutScene, _layoutStatus = "", _layoutLost = "";
        private bool[] _layoutHidden, _layoutNextHidden;
        private readonly List<(Collider Object, int[] Parts)> _layoutPieces = new List<(Collider, int[])>();
        private bool[] _layoutSeen; private int _layoutAt;
        private Task _layoutTask; private float _layoutLook;
        private readonly HashSet<(int, int)> _layoutTouched = new HashSet<(int, int)>();
        private const int LayoutPerFrame = 400;
        private const float LayoutEvery = 2f;

        private static Dictionary<string, int[]> ReadLayout(string path)
        {
            var parts = new Dictionary<string, int[]>();
            if (!File.Exists(path)) return parts;
            foreach (var line in File.ReadAllLines(path))
            {
                int tab = line.IndexOf('\t'); if (tab < 0) continue;
                parts[line.Substring(tab + 1)] = Array.ConvertAll(line.Substring(0, tab).Split(','), int.Parse);
            }
            return parts;
        }

        // The stage's model is loaded and its objects exist: which of them are on?
        private void StartLayout(string scene, ModelMap map)
        {
            _layoutBase = map; _layoutScene = scene; _layoutPieces.Clear(); _layoutHidden = null; _layoutTask = null; _layoutNext = null; _layoutAt = 0; _layoutLook = 0f; _layoutChanged = _layoutStale = false;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var known = ReadLayout(LayoutPath(scene)); var found = new HashSet<int[]>();
            if (known.Count > 0)
            {
                var others = new List<(string Key, Collider C)>();
                foreach (var c in FindObjectsOfType<Collider>(true))
                {
                    if (c.gameObject.layer != LayerIndex.world.intVal) continue;
                    string key = LayoutKey(c);
                    if (known.TryGetValue(key, out var parts)) { _layoutPieces.Add((c, parts)); found.Add(parts); } else if (!c.isTrigger) others.Add((key, c));
                }
                // Floating pillars bob and chains swing: the same object of the
                // tree within a few metres is it, wherever it is just now.
                if (others.Count > 0)
                    foreach (var pair in known)
                    {
                        if (found.Contains(pair.Value)) continue;
                        LayoutPlace(pair.Key, out string tree, out var was); int best = -1; float least = LayoutDrift;
                        for (int i = 0; i < others.Count; i++)
                        {
                            if (!others[i].C || !others[i].Key.StartsWith(tree, StringComparison.Ordinal)) continue;
                            LayoutPlace(others[i].Key, out string mine, out var now); float moved = (now - was).magnitude; if (mine == tree && moved < least) { least = moved; best = i; }
                        }
                        if (best < 0) continue;
                        _layoutPieces.Add((others[best].C, pair.Value)); found.Add(pair.Value); others[best] = (others[best].Key, null);
                    }
            }
            _layoutSeen = new bool[_layoutPieces.Count]; for (int i = 0; i < _layoutSeen.Length; i++) _layoutSeen[i] = LayoutOn(_layoutPieces[i].Object);
            int off = HiddenParts(out var hide);
            _layoutStatus = scene + ": " + _layoutPieces.Count + " of " + known.Count + " pieces found, " + off + " parts off";
            _layoutLost = ""; int lost = 0;
            foreach (var pair in known) if (!found.Contains(pair.Value)) { if (lost++ < 12) _layoutLost += (lost > 1 ? " | " : "") + pair.Key.Split('<')[0]; }
            if (lost > 0) _layoutStatus += ", " + lost + " not here: " + _layoutLost;
            Logger.LogInfo("[MINIMAP] Layout of " + _layoutStatus + ", " + watch.ElapsedMilliseconds + "ms");
            if (off == 0) { _layoutHidden = hide; _modelMap = map; return; }
            BuildLayout(hide);
        }
        private static bool LayoutOn(Collider c) => c && c.enabled && c.gameObject.activeInHierarchy;
        private int HiddenParts(out bool[] hide)
        {
            // Only what is really there and on is drawn. A part of the scan
            // with no object was spawned on the day of the scan (teleporter,
            // shops, chests), and stood in the map as a ghost ever since.
            int most = _layoutBase.PartCount; hide = new bool[most]; if (_layoutPieces.Count == 0) return 0;
            for (int p = 0; p < most; p++) hide[p] = true;
            foreach (var piece in _layoutPieces) if (LayoutOn(piece.Object)) foreach (int p in piece.Parts) if (p < most) hide[p] = false;
            int off = 0; foreach (bool h in hide) if (h) off++;
            return off;
        }
        private void BuildLayout(bool[] hide)
        {
            var map = _layoutBase; var before = _layoutHidden; _layoutNextHidden = hide; _layoutTouched.Clear();
            _layoutRoofs = false;
            _layoutTask = Task.Run(() => { _layoutNext = map.ForLayout(hide, before, _layoutTouched, false); });
        }
        // Every frame: take a finished layout, and look again every 2s, a few
        // hundred objects a frame (gates open and bridges rise during a stage).
        private void UpdateLayout()
        {
            if (_layoutBase == null) return;
            if (_layoutTask != null)
            {
                if (!_layoutTask.IsCompleted) return;
                var task = _layoutTask; _layoutTask = null;
                if (task.IsFaulted) { Logger.LogWarning("[MINIMAP] Layout failed: " + task.Exception.GetBaseException().Message); if (_modelMap == null) _modelMap = _layoutBase; _layoutHidden = _layoutNextHidden; return; }
                bool first = _modelMap == null, roofed = _layoutRoofs;
                if (roofed && _wholeSource != null && _wholeSource == _modelMap) _wholeSource = _layoutNext; // the same ground: the big map stays
                _modelMap = _layoutNext; _layoutNext = null; _layoutHidden = _layoutNextHidden; _modelNextScan = 0f;
                // Only the pages that changed are made again; the rest stay up.
                if (!first) foreach (var at in _layoutTouched) if (_modelPages.TryGetValue(at, out var page)) page.BuiltTop = float.NaN;
                Logger.LogInfo("[MINIMAP] Layout " + (roofed ? "roofs made in " + _modelMap.RoofGridMs.ToString("F0") + "ms" : first ? "ready" : "changed, " + _layoutTouched.Count + " pages"));
                // Roofs take up to a few seconds, so the ground shows first.
                _layoutRoofs = !roofed;
                if (!roofed) { var map = _modelMap; _layoutTask = Task.Run(() => WholeStageModel.Quietly(() => _layoutNext = map.ReRoof())); }
                return;
            }
            if (_layoutPieces.Count == 0 || Time.unscaledTime < _layoutLook) return;
            bool changed = false;
            for (int n = 0; n < LayoutPerFrame && _layoutAt < _layoutPieces.Count; n++, _layoutAt++)
            {
                bool on = LayoutOn(_layoutPieces[_layoutAt].Object);
                if (on != _layoutSeen[_layoutAt]) { _layoutSeen[_layoutAt] = on; changed = true; }
            }
            if (changed) _layoutChanged = true;
            if (_layoutAt < _layoutPieces.Count) return;
            _layoutAt = 0; _layoutLook = Time.unscaledTime + LayoutEvery;
            if (!_layoutChanged) return;
            _layoutChanged = false; HiddenParts(out var hide);
            BuildLayout(hide);
        }
        private bool _layoutChanged, _layoutStale, _layoutRoofs;

        // Auto-check: how do the pieces that were not found differ from what is here?
        private void LayoutStrangers()
        {
            var known = ReadLayout(LayoutPath(_layoutScene)); var here = new List<(string Key, Collider C)>();
            foreach (var c in FindObjectsOfType<Collider>(true)) if (c.gameObject.layer == LayerIndex.world.intVal && !c.isTrigger) here.Add((LayoutKey(c), c));
            foreach (var h in here) known.Remove(h.Key);
            var full = ReadLayout(LayoutPath(_layoutScene)); here.RemoveAll(h => full.ContainsKey(h.Key));
            var tally = new Dictionary<string, int>(); foreach (var h in here) { string n = h.C.name + (h.Key.Contains("(Clone)") ? "*" : ""); tally.TryGetValue(n, out int k); tally[n] = k + 1; }
            var words = new List<string>(); foreach (var pair in tally) words.Add(pair.Key + " " + pair.Value);
            AutoLog("  here but unknown " + here.Count + ": " + string.Join(" | ", words.GetRange(0, Math.Min(18, words.Count))));
            var shown = new HashSet<string>();
            foreach (var pair in known)
            {
                string name = pair.Key.Split('<', '@')[0]; if (shown.Count >= 5 || !shown.Add(name)) continue;
                AutoLog("  lost " + pair.Key); int n = 0; foreach (var h in here) if (h.C.name == name && n++ < 3) AutoLog("    here " + h.Key + (LayoutOn(h.C) ? "" : " off"));
            }
        }
        // ---- Making the library (auto-check `pieces`, never during play) ----

        private sealed class PartGroup { public string Name; public readonly List<int> Parts = new List<int>(); public Bounds Box; }
        // The parts made from one object: up to six ray passes, or one part.
        private static List<PartGroup> PartGroups(StageModel model)
        {
            var groups = new List<PartGroup>(); int lastPass = 9;
            for (int i = 0; i < model.Parts.Count; i++)
            {
                var part = model.Parts[i]; string name = part.Name; int pass = 9;
                if (part.Kind == StageModel.Kind.Probe && name.Length > 3) { pass = "yxz".IndexOf(name[name.Length - 1]) * 2 + (name[name.Length - 2] == '+' ? 1 : 0); name = name.Substring(0, name.Length - 3); }
                else if (part.Kind != StageModel.Kind.Shape && name.LastIndexOf('/') >= 0) name = name.Substring(0, name.LastIndexOf('/'));
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                for (int k = part.FirstVertex; k < part.FirstVertex + part.VertexCount; k++)
                {
                    var v = new Vector3(model.Vertices[k * 3], model.Vertices[k * 3 + 1], model.Vertices[k * 3 + 2]); min = Vector3.Min(min, v); max = Vector3.Max(max, v);
                }
                var box = new Bounds((min + max) * 0.5f, max - min);
                var last = groups.Count > 0 ? groups[groups.Count - 1] : null;
                if (pass < 9 && last != null && lastPass < pass && last.Name == name) { last.Parts.Add(i); last.Box.Encapsulate(box); }
                else { var g = new PartGroup { Name = name, Box = box }; g.Parts.Add(i); groups.Add(g); }
                lastPass = pass;
            }
            return groups;
        }
        // How badly a group fits an object's bounds; infinity when it cannot be it.
        private static float GroupMisfit(Bounds part, Bounds whole)
        {
            var grown = whole; grown.Expand(2.5f);
            if (!grown.Contains(part.min) || !grown.Contains(part.max)) return float.PositiveInfinity;
            float off = (part.center - whole.center).magnitude + 0.25f * (part.size - whole.size).magnitude;
            return off <= 2f + 0.35f * whole.size.magnitude ? off : float.PositiveInfinity;
        }

        private IEnumerator ScanMissingPieces(float spacing)
        {
            string scene = SceneCatalog.mostRecentSceneDef.cachedName, path = ModelMapPath(scene);
            var watch = System.Diagnostics.Stopwatch.StartNew(); var slice = System.Diagnostics.Stopwatch.StartNew();
            StageModel model = null; var read = Task.Run(() => { model = StageModel.Load(path); }); while (!read.IsCompleted) yield return null;
            if (model == null) { AutoLog("pieces " + scene + ": no model"); yield break; }
            var all = new List<Collider>(); var keys = new Dictionary<Collider, string>(); var spawned = new HashSet<string>();
            foreach (var c in FindObjectsOfType<Collider>(true))
                if (c.gameObject.layer == LayerIndex.world.intVal && c.enabled && !c.isTrigger)
                {
                    // Spawned on this visit only (teleporter, shops): not the stage.
                    string key = LayoutKey(c);
                    if (key.Contains("(Clone)")) { spawned.Add(c.name); continue; }
                    all.Add(c); keys[c] = key;
                }
            // Switch everything on (scripts off first) so it can be measured;
            // the stage is left right after.
            int switched = 0;
            foreach (var c in all)
                for (var t = c.transform; t; t = t.parent)
                    if (!t.gameObject.activeSelf)
                    {
                        foreach (var script in t.GetComponentsInChildren<MonoBehaviour>(true)) if (script) script.enabled = false;
                        try { t.gameObject.SetActive(true); switched++; } catch (Exception e) { AutoLog("  " + t.name + ": " + e.Message); }
                    }
            yield return null; Physics.SyncTransforms(); slice.Restart();
            var byName = new Dictionary<string, List<Collider>>();
            foreach (var c in all) if (c && c.gameObject.activeInHierarchy) { if (!byName.TryGetValue(c.name, out var list)) byName[c.name] = list = new List<Collider>(); list.Add(c); }
            var parts = new Dictionary<Collider, List<int>>(); var strays = new List<PartGroup>(); int had = 0;
            foreach (var g in PartGroups(model))
            {
                Collider best = null; float least = float.PositiveInfinity;
                if (byName.TryGetValue(g.Name, out var list))
                    foreach (var c in list) { if (parts.ContainsKey(c)) continue; float off = GroupMisfit(g.Box, c.bounds); if (off < least) { least = off; best = c; } }
                if (best) { parts[best] = g.Parts; had++; } else strays.Add(g);
                if (slice.ElapsedMilliseconds > 25) { yield return null; slice.Restart(); }
            }
            // Big invisible boxes are blockers, unless the game walks on them.
            var walk = new List<Vector3>(); var nodes = SceneInfo.instance ? SceneInfo.instance.groundNodes : null;
            if (nodes) for (int i = 0; i < nodes.GetNodeCount(); i++) if (nodes.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex { nodeIndex = i }, out var at)) walk.Add(at);
            int added = 0, empty = 0; var rays = new long[1]; var fresh = new List<string>();
            foreach (var c in all)
            {
                if (!c || !c.gameObject.activeInHierarchy || parts.ContainsKey(c)) continue;
                if (BigBlocker(c) && !WalkedOn(c, walk)) continue;
                int first = model.Parts.Count;
                yield return ScanCollider(model, c, spacing, rays, slice);
                model.EndPart();
                if (model.Parts.Count == first) { empty++; continue; }
                var mine = parts[c] = new List<int>(); for (int i = first; i < model.Parts.Count; i++) mine.Add(i);
                added++; if (fresh.Count < 6) fresh.Add(c.name);
            }
            var lines = new Dictionary<string, List<int>>();
            foreach (var pair in parts) { string key = keys[pair.Key]; if (lines.TryGetValue(key, out var more)) more.AddRange(pair.Value); else lines[key] = new List<int>(pair.Value); }
            var write = Task.Run(() =>
            {
                if (added > 0) { model.Save(path + ".new"); File.Delete(path); File.Move(path + ".new", path); }
                using (var w = new StreamWriter(LayoutPath(scene))) foreach (var pair in lines) w.WriteLine(string.Join(",", pair.Value) + "\t" + pair.Key);
            });
            while (!write.IsCompleted) yield return null;
            AutoLog("pieces " + scene + ": " + all.Count + " objects, " + had + " already in the model, " + added + " added, " + empty + " empty, " + switched + " switched on, " + strays.Count + " parts without an object, " +
                model.Parts.Count + " parts, " + watch.Elapsed.TotalSeconds.ToString("F1") + "s" + (write.IsFaulted ? " WRITE FAILED " + write.Exception.GetBaseException().Message : ""));
            if (fresh.Count > 0) AutoLog("  new: " + string.Join(" | ", fresh));
            if (strays.Count > 0) AutoLog("  stray: " + string.Join(" | ", strays.GetRange(0, Math.Min(25, strays.Count)).ConvertAll(g => (spawned.Contains(g.Name) ? "*" : "") + g.Name + "@" + g.Box.center.ToString("F0") + " " + g.Box.size.magnitude.ToString("F0") + "m")));
            if (spawned.Count > 0) AutoLog("  spawned: " + string.Join(" | ", spawned));
        }
        private static bool BigBlocker(Collider c)
        {
            if (!(c is BoxCollider)) return false;
            var r = c.GetComponent<Renderer>();
            return !(r && r.enabled) && Mathf.Max(c.bounds.size.x, c.bounds.size.z) > 120f;
        }
        private static bool WalkedOn(Collider c, List<Vector3> walk)
        {
            var b = c.bounds; int on = 0;
            foreach (var p in walk)
                if (p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z && Mathf.Abs(p.y - b.max.y) < 1.5f && ++on >= 3) return true;
            return false;
        }
    }
}
