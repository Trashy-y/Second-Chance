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
        private sealed class HoloItem { public Transform Target, Root; public Vector3 Anchor; public SpriteRenderer Disc, Rim, Icon, Stem; public Color Tint; public float Big, Raise, Away; public bool OnTable; public Vector2 At; public Vector3 Foot; }
        private readonly List<HoloItem> _holoShownItems = new List<HoloItem>();
        private readonly Dictionary<int, HoloItem> _holoItems = new Dictionary<int, HoloItem>();
        private readonly HashSet<int> _holoItemsLive = new HashSet<int>(); private readonly List<int> _holoItemsGone = new List<int>();
        private float _holoNextItems; private Sprite _holoDiscSprite, _holoRimSprite, _holoStemSprite;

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
            _holoNextItems = Time.time + 0.5f; _holoItemsLive.Clear();
            var all = InterfaceInstanceTracker<IInteractable>.GetInstancesList();
            if (all != null)
                foreach (var one in all)
                {
                    var thing = one as MonoBehaviour;
                    if (!thing || !thing.isActiveAndEnabled || !one.ShouldShowOnScanner()) continue;
                    int id = thing.gameObject.GetInstanceID();
                    if (!_holoItemsLive.Add(id) || _holoItems.ContainsKey(id)) continue;
                    _holoItems.Add(id, MakeHoloItem(thing));
                }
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
            if (!_holoDiscSprite) { _holoDiscSprite = RoundSprite(0f, 0.92f); _holoRimSprite = RoundSprite(0.80f, 0.98f); _holoStemSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0f, 0f, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), new Vector2(0.5f, 0f), Texture2D.whiteTexture.width); }
            var item = new HoloItem { Target = thing.transform, Tint = HoloItemTint(thing), Big = thing is TeleporterInteraction ? 1.6f : 1f, Raise = -1f };
            item.Anchor = thing.transform.InverseTransformPoint(MinimapInteractables.Footprint(thing, out _));
            var root = new GameObject("Item " + thing.name).transform; root.SetParent(_wholePanel.transform, false); item.Root = root;
            SpriteRenderer Layer(string name, Sprite sprite, int order, float width)
            {
                var go = new GameObject(name); go.transform.SetParent(root, false); var r = go.AddComponent<SpriteRenderer>(); r.sprite = sprite; r.sortingOrder = order;
                if (sprite) { var b = sprite.bounds.size; go.transform.localScale = Vector3.one * width / Mathf.Max(0.0001f, Mathf.Max(b.x, b.y)); }
                return r;
            }
            item.Stem = Layer("Stem", _holoStemSprite, 6, 1f); item.Disc = Layer("Disc", _holoDiscSprite, 7, 2f); item.Rim = Layer("Rim", _holoRimSprite, 8, 2f); item.Icon = Layer("Icon", PingIndicator.GetInteractableIcon(thing.gameObject), 9, 1.25f);
            return item;
        }
        private static Sprite RoundSprite(float inner, float outer)
        {
            const int n = 64; var t = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "SecondChanceHoloToken", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset }; var p = new Color[n * n];
            for (int i = 0; i < p.Length; i++) { float x = (i % n + 0.5f) / n * 2f - 1f, y = (i / n + 0.5f) / n * 2f - 1f, r = Mathf.Sqrt(x * x + y * y); p[i] = new Color(1f, 1f, 1f, Mathf.Clamp01((outer - r) * n * 0.5f) * (inner > 0f ? Mathf.Clamp01((r - inner) * n * 0.5f) : 1f)); }
            t.SetPixels(p); t.Apply(true, true); var s = Sprite.Create(t, new Rect(0f, 0f, n, n), new Vector2(0.5f, 0.5f), n * 0.5f); s.hideFlags = HideFlags.DontUnloadUnusedAsset; return s;
        }
        // map: from a place in the stage to its place on the table.
        private void PlaceHoloItems(System.Func<Vector3, Vector3> map, Quaternion look, Vector3 up, float size, float grow, float light)
        {
            RefreshHoloItems(); _holoShownItems.Clear();
            float token = size * 0.05f * grow, stem = size * 0.13f * grow;
            foreach (var item in _holoItems.Values)
            {
                if (!item.Target || !item.Root) continue;
                Vector3 foot = map(item.Target.TransformPoint(item.Anchor)), flat = Vector3.ProjectOnPlane(foot - _holoCentre, up);
                item.OnTable = flat.magnitude < size * 1.25f; bool show = item.OnTable && light > 0.05f;
                if (item.Root.gameObject.activeSelf != show) item.Root.gameObject.SetActive(show);
                if (!show) continue;
                item.Foot = foot; _holoShownItems.Add(item);
            }
            // Tokens that would cover each other stand on taller stems, the
            // farther one higher.
            Quaternion toCard = Quaternion.Inverse(look); Vector3 rise = toCard * up, you = toCard * (_holoArrow.position - _holoCentre); float climb = Mathf.Max(0.2f, rise.y);
            foreach (var item in _holoShownItems) { Vector3 at = toCard * (item.Foot + up * (stem + token * item.Big) - _holoCentre); item.At = at; item.Away = at.z; }
            _holoShownItems.Sort((a, b) => a.Away.CompareTo(b.Away));
            for (int i = 0; i < _holoShownItems.Count; i++)
            {
                var item = _holoShownItems[i]; float want = 0f;
                for (int tries = 0; tries < 24; tries++)
                {
                    bool free = true; { float room = token * (item.Big + 1.5f), dx = item.At.x - you.x, dy = item.At.y + want * climb - you.y; if (dx * dx + dy * dy < room * room) { free = false; want += Mathf.Max(token * 0.1f, (Mathf.Sqrt(room * room - dx * dx) - dy) / climb); } } // never over your arrow
                    for (int k = 0; k < i && free; k++)
                    {
                        var other = _holoShownItems[k]; float room = token * (item.Big + other.Big) * 0.92f, dx = item.At.x - other.At.x, dy = item.At.y + want * climb - other.At.y;
                        if (dx * dx + dy * dy >= room * room) continue;
                        free = false; want += Mathf.Max(token * 0.1f, (Mathf.Sqrt(room * room - dx * dx) - dy) / climb);
                    }
                    if (free) break;
                }
                want = Mathf.Min(want, token * 9f); item.At.y += want * climb;
                item.Raise = item.Raise < 0f ? want / token : Mathf.Lerp(item.Raise, want / token, 1f - Mathf.Exp(-Time.deltaTime * 7f));
            }
            foreach (var item in _holoShownItems)
            {
                Vector3 foot = item.Foot; float stand = stem + item.Raise * token;
                item.Root.SetPositionAndRotation(foot + up * (stand + token * item.Big), look); item.Root.localScale = Vector3.one * token * item.Big;
                // The stem runs from the token down to the ground, seen flat on.
                Vector3 down = Quaternion.Inverse(look) * -up; down.z = 0f; var s = item.Stem.transform; float unit = token * item.Big;
                s.localRotation = Quaternion.FromToRotation(Vector3.up, down.sqrMagnitude > 1e-6f ? down.normalized : Vector3.down); s.localPosition = Vector3.zero;
                s.localScale = new Vector3(0.22f / item.Big, Mathf.Max(0.05f, (stand + unit) * Mathf.Sqrt(down.x * down.x + down.y * down.y) / unit), 1f);
                float a = Mathf.Clamp01(light); Color tint = item.Tint; tint.a = a;
                item.Stem.color = tint; item.Rim.color = tint; item.Icon.color = item.Big > 1f ? new Color(1f, 1f, 1f, a) : tint; item.Disc.color = new Color(0.01f, 0.02f, 0.04f, 0.92f * a);
            }
        }
        // Auto-check: how many there are, and how far each token's foot is from
        // where the map's own camera draws that place, in screen pixels.
        internal string HoloItemReport()
        {
            int total = 0, on = 0, icons = 0; float worst = 0f; var cam = ViewCamera(); var kinds = new SortedDictionary<string, int>();
            var all = InterfaceInstanceTracker<IInteractable>.GetInstancesList();
            if (all != null) { var seen = new HashSet<int>(); foreach (var one in all) { var thing = one as MonoBehaviour; if (thing && thing.isActiveAndEnabled && one.ShouldShowOnScanner() && seen.Add(thing.gameObject.GetInstanceID())) total++; } }
            foreach (var item in _holoItems.Values)
            {
                if (!item.Target) continue;
                string n = item.Target.name.Replace("(Clone)", ""); kinds[n] = kinds.TryGetValue(n, out int k) ? k + 1 : 1;
                if (!item.OnTable) continue;
                on++; if (item.Icon.sprite) icons++;
                Vector3 world = item.Target.TransformPoint(item.Anchor), v = _wholeCamera.WorldToViewportPoint(WholePoint(world));
                Vector3 onCard = _holoCardCut.TransformPoint(new Vector3(v.x - 0.5f, v.y - 0.5f, 0f));
                worst = Mathf.Max(worst, Vector2.Distance(cam.WorldToScreenPoint(onCard), cam.WorldToScreenPoint(_holoMap(world))));
            }
            var text = new System.Text.StringBuilder(); foreach (var p in kinds) text.Append(p.Key).Append(" x").Append(p.Value).Append(", ");
            return "holo items: " + total + " on the stage, " + _holoItems.Count + " tracked, " + on + " on the table, " + icons + " with an icon, worst offset " + worst.ToString("F1") + "px | " + text;
        }
        private System.Func<Vector3, Vector3> _holoMap;
    }
}
