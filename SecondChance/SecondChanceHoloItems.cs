using System.Collections.Generic;
using RoR2;
using RoR2.UI;
using UnityEngine;

namespace SecondChance
{
    // Every chest, shrine, drone, dropped item and the teleporter on the thrown
    // map (v0.7.221): a round token on a stem that stands at its exact spot. All
    // of the stage's, not only those the minimap's radar has found.
    public sealed partial class SecondChancePlugin
    {
        private sealed class HoloItem { public Transform Target, Root; public Vector3 Anchor; public SpriteRenderer Disc, Rim, Icon, Stem; public Color Tint; public float Big, Away, Wide; public bool OnTable, Pinned; public Vector2 At, Want, Shift; public Vector3 Foot; public bool New = true, Near; public float Metres; public TMPro.TextMeshPro Far; public int Told = -1; }
        // Where a token may move, in token widths across and up.
        private static readonly Vector2[] HoloPlaces = MakeHoloPlaces();
        private static Vector2[] MakeHoloPlaces()
        {
            var all = new List<Vector2>(); for (int y = -8; y <= 14; y++) for (int x = -11; x <= 11; x++) all.Add(new Vector2(x * 0.65f, y * 0.65f));
            all.Sort((a, b) => HoloPlaceCost(a).CompareTo(HoloPlaceCost(b))); return all.ToArray();
        }
        private const float HoloSpace = 1.12f; // a gap between tokens: at 0.95 they touched (v0.7.311)
        private static float HoloPlaceCost(Vector2 place) => Mathf.Abs(place.x) * 1.05f + (place.y < 0f ? -1.5f * place.y : place.y); // below its place only when the others are taken
        private readonly List<HoloItem> _holoShownItems = new List<HoloItem>();
        private readonly Dictionary<int, HoloItem> _holoItems = new Dictionary<int, HoloItem>();
        private readonly HashSet<int> _holoItemsLive = new HashSet<int>(); private readonly List<int> _holoItemsGone = new List<int>();
        private float _holoNextItems, _holoNextSeek; private Sprite _holoDiscSprite, _holoRimSprite, _holoStemSprite;

        private static readonly Color HoloTeleporter = new Color(1f, 0.25f, 0.2f), HoloChest = new Color(1f, 0.82f, 0.25f), HoloShrine = new Color(0.78f, 0.55f, 1f), HoloDrone = new Color(0.45f, 1f, 0.5f);
        // Red teleporter, gold chests, violet shrines, green drones, white for the rest.
        private static Color HoloItemTint(MonoBehaviour thing)
        {
            if (thing is TeleporterInteraction) return HoloTeleporter;
            string n = thing.name;
            if (n.Contains("Shrine")) return HoloShrine;
            if (n.Contains("Drone") || n.Contains("Turret")) return HoloDrone;
            if (n.Contains("Chest") || n.Contains("Shop") || n.Contains("Barrel") || n.Contains("Lockbox")) return HoloChest;
            return Color.white;
        }
        private void RefreshHoloItems()
        {
            if (Time.time < _holoNextItems) return;
            _holoNextItems = Time.time + 0.5f; _holoItemsLive.Clear(); int made = 0; bool more = false;
            var all = InterfaceInstanceTracker<IInteractable>.GetInstancesList();
            if (all != null)
                foreach (var one in all)
                {
                    var thing = one as MonoBehaviour;
                    if (!thing || !thing.isActiveAndEnabled || !one.ShouldShowOnScanner()) continue;
                    int id = thing.gameObject.GetInstanceID();
                    if (!_holoItemsLive.Add(id) || _holoItems.ContainsKey(id)) continue;
                    if (made++ >= 3) { more = true; continue; } // a few a frame, or a full stage stutters
                    _holoItems.Add(id, MakeHoloItem(thing));
                }
            if (more) _holoNextItems = 0f;
            _holoItemsGone.Clear();
            foreach (var pair in _holoItems) if (!_holoItemsLive.Contains(pair.Key) || !pair.Value.Target) _holoItemsGone.Add(pair.Key);
            foreach (int id in _holoItemsGone) { if (_holoItems[id].Root) Destroy(_holoItems[id].Root.gameObject); _holoItems.Remove(id); }
            foreach (var (text, word, tint) in _holoKey)
            {
                if (!text || tint == HoloTeleporter) continue;
                int n = 0; foreach (var item in _holoItems.Values) if (item.Tint == tint) n++;
                string now = word + " " + n; if (text.text != now) text.text = now;
            }
        }
        private HoloItem MakeHoloItem(MonoBehaviour thing)
        {
            if (!_holoDiscSprite) { _holoDiscSprite = RoundSprite(0f, 0.92f); _holoRimSprite = RoundSprite(0.86f, 0.98f); _holoStemSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0f, 0f, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), new Vector2(0.5f, 0f), Texture2D.whiteTexture.width); }
            var item = new HoloItem { Target = thing.transform, Tint = HoloItemTint(thing), Big = thing is TeleporterInteraction ? 1.6f : 1f };
            item.Anchor = thing.transform.InverseTransformPoint(MinimapInteractables.Footprint(thing, out _));
            var root = new GameObject("Item " + thing.name).transform; root.SetParent(_wholePanel.transform, false); item.Root = root;
            SpriteRenderer Layer(string name, Sprite sprite, int order, float width)
            {
                var go = new GameObject(name); go.transform.SetParent(root, false); var r = go.AddComponent<SpriteRenderer>(); r.sprite = sprite; r.sortingOrder = order + HoloOver;
                if (sprite) { var b = sprite.bounds.size; go.transform.localScale = Vector3.one * width / Mathf.Max(0.0001f, Mathf.Max(b.x, b.y)); }
                return r;
            }
            item.Stem = Layer("Stem", _holoStemSprite, 6, 1f); item.Disc = Layer("Disc", _holoDiscSprite, 7, 2f); item.Rim = Layer("Rim", _holoRimSprite, 8, 2f); item.Icon = Layer("Icon", PingIndicator.GetInteractableIcon(thing.gameObject), 9, 1.35f);
            return item;
        }
        private static Sprite RoundSprite(float inner, float outer)
        {
            const int n = 64; var t = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "SecondChanceHoloToken", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset }; var p = new Color[n * n];
            for (int i = 0; i < p.Length; i++) { float x = (i % n + 0.5f) / n * 2f - 1f, y = (i / n + 0.5f) / n * 2f - 1f, r = Mathf.Sqrt(x * x + y * y); p[i] = new Color(1f, 1f, 1f, Mathf.Clamp01((outer - r) * n * 0.5f) * (inner > 0f ? Mathf.Clamp01((r - inner) * n * 0.5f) : 1f)); }
            t.SetPixels(p); t.Apply(true, true); var s = Sprite.Create(t, new Rect(0f, 0f, n, n), new Vector2(0.5f, 0.5f), n * 0.5f); s.hideFlags = HideFlags.DontUnloadUnusedAsset; return s;
        }
        private static bool Clear(Vector2 from, float under, float radius, float token) => Mathf.Abs(from.x) > radius + token * 1.9f || Mathf.Abs(from.y - under - token * 0.8f) > radius + token * 0.75f;
        // The five nearest things and the teleporter say how far they are; they
        // are drawn larger, the rest smaller.
        private const int HoloNearest = 5; private float _holoNextNear; private readonly List<HoloItem> _holoByDistance = new List<HoloItem>();
        private void MarkNearItems()
        {
            if (Time.unscaledTime < _holoNextNear && _holoByDistance.Count == _holoShownItems.Count) return;
            _holoNextNear = Time.unscaledTime + 0.25f; var body = LocalBody(); if (!body) return;
            _holoByDistance.Clear(); _holoByDistance.AddRange(_holoShownItems);
            foreach (var item in _holoByDistance) item.Metres = Vector3.Distance(item.Target.position, body.footPosition) - (item.Near ? 2f : 0f); // no flicker between two as far
            _holoByDistance.Sort((a, b) => a.Metres.CompareTo(b.Metres)); int left = HoloNearest; bool written = false;
            foreach (var item in _holoByDistance)
            {
                bool gate = item.Tint == HoloTeleporter, near = gate || left-- > 0; if (item.Near) item.Metres += 2f; item.Near = near; item.Big = gate ? 1.6f : near ? 1.3f : 0.85f;
                if (near && !item.Far && written) { _holoNextNear = 0f; continue; } // one a frame
                if (near && !item.Far) { written = true; item.Far = HoloText(item.Root, "", 15f, 10); item.Far.transform.localPosition = new Vector3(0f, 1.62f, 0f); }
                if (item.Far && item.Far.gameObject.activeSelf != near) item.Far.gameObject.SetActive(near);
                int whole = Mathf.RoundToInt(item.Metres); if (near && whole != item.Told) { item.Told = whole; item.Far.text = whole + "m"; }
                if (near) item.Far.transform.localScale = Vector3.one * 1.3f / item.Big;
            }
        }
        // map: from a place in the stage to its place on the table.
        private void PlaceHoloItems(System.Func<Vector3, Vector3> map, Quaternion look, Vector3 up, float size, float grow, float light)
        {
            RefreshHoloItems(); _holoShownItems.Clear();
            float token = size * 0.031f * grow, stem = size * 0.06f * grow;
            foreach (var item in _holoItems.Values)
            {
                if (!item.Target || !item.Root) continue;
                Vector3 foot = map(item.Target.TransformPoint(item.Anchor)), flat = Vector3.ProjectOnPlane(foot - _holoAt, up);
                float far = flat.magnitude, edge = size * 1.2f * grow; item.Pinned = far > edge; if (item.Pinned) foot = _holoAt + flat * (edge / far);
                item.OnTable = true; bool show = item.OnTable && light > 0.05f;
                if (item.Root.gameObject.activeSelf != show) item.Root.gameObject.SetActive(show);
                if (!show) continue;
                item.Foot = foot; _holoShownItems.Add(item);
            }
            MarkNearItems();
            // Tokens that would cover each other fan out, the farther one moves.
            Quaternion toCard = Quaternion.Inverse(look); 
            // As the eye sees it: up close, what is nearer is larger and lies farther out (v0.7.314).
            Vector3 lens = ViewCamera().transform.position; float deep = Mathf.Max(0.5f, (toCard * (_holoAt - lens)).z);
            Vector3 Seen(Vector3 place, out float wide) { Vector3 at = toCard * (place - lens); wide = deep / Mathf.Max(deep * 0.3f, at.z); return new Vector3(at.x * wide, at.y * wide, at.z); }
            Vector3 you = Seen(_holoArrow.position, out float youWide);
            foreach (var item in _holoShownItems) { Vector3 at = Seen(item.Foot + up * (stem + token * item.Big), out item.Wide); item.At = at; item.Away = at.z; }
            _holoShownItems.Sort((a, b) => a.Near != b.Near ? (a.Near ? -1 : 1) : a.Away.CompareTo(b.Away)); // those with a distance keep their place
            // Looked for ten times a second; between, each keeps its place.
            bool seek = Time.unscaledTime >= _holoNextSeek; if (seek) _holoNextSeek = Time.unscaledTime + 0.1f;
            for (int i = 0; i < _holoShownItems.Count; i++)
            {
                // The nearest free place around its own, the last one if that is still free.
                var item = _holoShownItems[i]; float unit = token * item.Wide; Vector2 own = item.At, best = item.Want; float least = float.MaxValue;
                if (seek || item.New) foreach (Vector2 place in HoloPlaces)
                {
                    float cost = HoloPlaceCost(place); if (cost - 0.6f >= least) break; if (place == item.Want) cost -= 0.6f; if (cost >= least) continue; // cheapest first
                    Vector2 at = own + place * unit; float mine = unit * item.Big;
                    float shy = mine + token * youWide * (item.Near ? 2.6f : 2f); bool free = ((Vector2)you - at).sqrMagnitude >= shy * shy && (!item.Near || Clear((Vector2)you - at, mine, token * youWide * 1.6f, unit)); // never over your arrow
                    for (int k = 0; k < i && free; k++) { var other = _holoShownItems[k]; float its = token * other.Wide, room = (mine + its * other.Big) * HoloSpace; free = (other.At - at).sqrMagnitude >= room * room;
                        // The written distance over a token needs its room too.
                        if (free && other.Near && item.Near) free = Mathf.Abs(at.x - other.At.x) > (unit + its) * 2.6f || Mathf.Abs(at.y - other.At.y) > (unit + its) * 1.1f; if (free && other.Near) free = Clear(at - other.At, its * other.Big, mine, its); if (free && item.Near) free = Clear(other.At - at, mine, its * other.Big, unit); }
                    if (free) { least = cost; best = place; }
                }
                item.Want = best; item.At = own + best * unit;
                item.Shift = item.New ? best : Vector2.Lerp(item.Shift, best, 1f - Mathf.Exp(-Time.deltaTime * 7f)); item.New = false;
            }
            Vector3 eye = ViewCamera().transform.position;
            foreach (var item in _holoShownItems)
            {
                Vector3 foot = item.Foot; float unit = token * item.Big, close = Mathf.Clamp01((Vector3.Distance(eye, foot) - size * 0.3f) / (size * 0.25f)); if (close < 0.02f) { item.Root.gameObject.SetActive(false); continue; } unit *= close; // those right in front of the camera shrink away
                item.Root.SetPositionAndRotation(foot + up * (stem + unit) + look * (Vector3)(item.Shift * token), look); item.Root.localScale = Vector3.one * unit;
                // The stem runs from the token down to the ground, seen flat on.
                Vector3 down = toCard * (foot - item.Root.position); down.z = 0f; var s = item.Stem.transform;
                s.localRotation = Quaternion.FromToRotation(Vector3.up, down.sqrMagnitude > 1e-8f ? down.normalized : Vector3.down); s.localPosition = Vector3.zero;
                s.localScale = new Vector3(0.13f / item.Big, Mathf.Max(0.05f, down.magnitude / unit), 1f);
                float a = Mathf.Clamp01(light); Color tint = item.Tint; tint.a = a;
                item.Stem.color = tint; item.Rim.color = tint; item.Icon.color = item.Tint == HoloTeleporter ? new Color(1f, 1f, 1f, a) : tint; item.Disc.color = new Color(0.01f, 0.02f, 0.04f, 0.92f * a); if (item.Far) item.Far.enabled = light > 0.3f;
            }
        }
        // Auto-check: how many there are, and how far each token's foot is from
        // where the map's own camera draws that place, in screen pixels.
        internal string HoloItemReport()
        {
            if (!WholeReady) return "(" + _holoState + ", " + _holoWhy + ")";
            int total = 0, on = 0, icons = 0, pinned = 0; float worst = 0f; var cam = ViewCamera(); var kinds = new SortedDictionary<string, int>();
            var all = InterfaceInstanceTracker<IInteractable>.GetInstancesList();
            if (all != null) { var seen = new HashSet<int>(); foreach (var one in all) { var thing = one as MonoBehaviour; if (thing && thing.isActiveAndEnabled && one.ShouldShowOnScanner() && seen.Add(thing.gameObject.GetInstanceID())) total++; } }
            foreach (var item in _holoItems.Values)
            {
                if (!item.Target) continue;
                string n = item.Target.name.Replace("(Clone)", ""); kinds[n] = kinds.TryGetValue(n, out int k) ? k + 1 : 1;
                if (!item.OnTable) continue;
                on++; if (item.Icon.sprite) icons++; if (item.Pinned) { pinned++; continue; }
                Vector3 world = item.Target.TransformPoint(item.Anchor), v = _wholeCamera.WorldToViewportPoint(WholePoint(world));
                Vector3 onCard = _holoCardCut.TransformPoint(new Vector3(v.x - 0.5f, v.y - 0.5f, 0f));
                worst = Mathf.Max(worst, Vector2.Distance(cam.WorldToScreenPoint(onCard), cam.WorldToScreenPoint(_holoMap(world))));
            }
            // Pairs that cover each other, and how far a token was moved, in token widths.
            int covered = 0; float moved = 0f, token = _holoWide * 0.031f; for (int i = 0; i < _holoShownItems.Count; i++) { var a = _holoShownItems[i]; moved = Mathf.Max(moved, a.Want.magnitude); for (int k = 0; k < i; k++) if ((a.At - _holoShownItems[k].At).magnitude < token * (a.Big * a.Wide + _holoShownItems[k].Big * _holoShownItems[k].Wide) * 0.93f) covered++; }
            var text = new System.Text.StringBuilder("lean " + _holoLeanNow.ToString("F0") + ", " + covered + " pairs overlap, moved up to " + moved.ToString("F1") + " | "); foreach (var p in kinds) text.Append(p.Key).Append(" x").Append(p.Value).Append(", ");
            return "(" + _holoState + ", light " + _holoLight.ToString("F2") + ", last closed: " + _holoWhy + ") holo items: " + total + " on the stage, " + _holoItems.Count + " tracked, " + on + " on the table (" + pinned + " at its edge), " + icons + " with an icon, worst offset " + worst.ToString("F1") + "px | " + text;
        }
        private System.Func<Vector3, Vector3> _holoMap;
    }
}
