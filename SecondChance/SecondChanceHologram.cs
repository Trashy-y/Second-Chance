using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using RoR2;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace SecondChance
{
    // The big map (v0.7.211): the survivor throws a small projector, and a
    // hexagonal table of light with the whole stage on it opens above it. It
    // stands in the world: it can be walked around and hides behind walls.
    // The stage is drawn from the player's own view of the table into a
    // texture, shown on a card that always faces the player, so every side of
    // it is right without 700k triangles going through the game's own camera.
    // After a while its light flickers and dies.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<float> _holoSeconds, _holoSize;
        private const float HoloFlight = 0.8f, HoloOpen = 0.55f, HoloDie = 3.2f, HoloQuit = 1.1f, HoloDark = 0.9f;
        // Heights on the big map are drawn at less than half: from where you play,
        // the stage's own sides hid the ground and the pins on it (v0.7.263).
        private const float HoloTall = 0.42f;
        private const float HoloTableToMap = 1.18f, HoloCard = 1.32f;
        private static readonly Color HoloCyan = new Color(0.30f, 0.85f, 1f), HoloWhite = new Color(0.85f, 0.97f, 1f), HoloViolet = new Color(0.60f, 0.42f, 1f);
        private enum HoloState { None, Flying, Waiting, Open, Dying, Dark }
        private HoloState _holoState;
        private float _holoWide, _holoTime, _holoDieFor, _holoLight, _holoSeed;
        private bool _holoForever; // auto-check only
        private Vector3 _holoFrom, _holoLand, _holoCentre, _holoHover;
        // The map leans toward the survivor like a drawing board, its near edge
        // where the level table was: from play height the ground under the pins was
        // a sliver (v0.7.311). It turns after them, and lies down as they walk onto it.
        private ConfigEntry<float> _holoTilt; private static float _holoLeanMost = 32f; private float _holoLeanTest = -1f; // auto-check only
        private Vector3 _holoAt, _holoFace; private bool _holoHeadFits = true; private float _holoHeadNear; private float _holoLeanNow, _holoLeanRoom;
        private static float LeanFor(Vector3 eye, Vector3 centre)
        {
            Vector3 to = eye - centre; float high = Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
            // Uphill it lies near eye level: it leans up to half as far again (v0.7.315).
            return _holoLeanMost * (Mathf.SmoothStep(1f, 0f, (high - 18f) / 34f) + 0.5f * Mathf.Clamp01((8f - high) / 12f));
        }
        // The header stands where the game shows a boss's health.
        private static bool BossBarShown()
        {
            foreach (var group in InstanceTracker.GetInstancesList<BossGroup>()) if (group.shouldDisplayHealthBarOnHud && group.combatSquad && group.combatSquad.memberCount > 0) return true;
            return false;
        }
        private Quaternion LeanHologram(CharacterBody body, Vector3 eye, float size, float grow)
        {
            Vector3 to = body.footPosition - _holoCentre; to.y = 0f;
            if (to.magnitude < size + 1.6f) { to = eye - _holoCentre; to.y = 0f; } // beside it or on it, it faces the camera
            if (to.magnitude > size * 0.6f) _holoFace = Quaternion.Euler(0f, Mathf.LerpAngle(Mathf.Atan2(_holoFace.x, _holoFace.z) * Mathf.Rad2Deg, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 1f - Mathf.Exp(-Time.deltaTime * 4f)), 0f) * Vector3.forward;
            float want = Mathf.Min(LeanFor(eye, _holoCentre), _holoLeanRoom);
            _holoLeanNow = _holoLeanNow < 0f ? want : Mathf.Lerp(_holoLeanNow, want, 1f - Mathf.Exp(-Time.deltaTime * 5f));
            float lean = _holoLeanNow * grow; _holoAt = _holoCentre + Vector3.up * (size * 0.87f * grow * Mathf.Sin(lean * Mathf.Deg2Rad));
            return Quaternion.AngleAxis(lean, Vector3.Cross(Vector3.up, _holoFace));
        }
        private const int HoloOver = 2; // all but the beam is drawn after the haze of the stage, which lay grey over the glass (v0.7.312)
        private Transform _holoDevice, _holoTable, _holoCardCut, _holoCardGhost, _holoArrow, _holoBeam, _holoTexts;
        private Light _holoLamp;
        private readonly List<LineRenderer> _holoBolts = new List<LineRenderer>();
        private float _holoNextBolt;
        private Material _holoGlow, _holoSolid, _holoCutMaterial, _holoGhostMaterial, _holoTextGlow;
        private Texture2D _holoSoft;
        private readonly List<UnityEngine.Object> _holoOwned = new List<UnityEngine.Object>();

        private void BindHologramConfig()
        {
            _holoSeconds = Config.Bind("Minimap", "HologramSeconds", 25f, new ConfigDescription("How long the thrown whole-stage map stays before its light dies.", new AcceptableValueRange<float>(5f, 300f)));
            _holoSize = Config.Bind("Minimap", "HologramMapHalfWidth", 6.5f, new ConfigDescription("Half the width of the whole-stage map on the ground, in metres.", new AcceptableValueRange<float>(1.5f, 10f)));
            _holoTilt = Config.Bind("Minimap", "HologramMapTilt", 32f, new ConfigDescription("How far the whole-stage map leans toward you, in degrees. 0 lays it flat.", new AcceptableValueRange<float>(0f, 50f)));
        }

        private Camera ViewCamera()
        {
            var rig = _cachedMinimapHud ? _cachedMinimapHud.cameraRigController : null;
            return rig && rig.sceneCam ? rig.sceneCam : Camera.main;
        }

        internal bool HologramOut => _holoState != HoloState.None && _holoState != HoloState.Dying && _holoState != HoloState.Dark;
        // M: throw it, or put out the one that is there.
        private void ThrowHologram(CharacterBody body)
        {
            DropHologram(); long lap = System.Diagnostics.Stopwatch.GetTimestamp();
            var cam = ViewCamera(); if (!body || !cam) return;
            _holoLeanMost = _holoLeanTest >= 0f ? _holoLeanTest : _holoTilt.Value; _holoLeanNow = -1f; ResetMakeWay();
            AimHologram(body, cam, HoloFlight + HoloOpen + 0.5f);
            OpenStep("spot", ref lap);
            Vector3 way = _holoHover - body.corePosition; way.y = 0f; _holoFrom = body.corePosition + way.normalized * 0.5f + Vector3.up * 0.4f; _holoHead = 0f; _holoNear = 1f; _holoFresh = true; _holoAimed = false; _holoBend = Vector3.zero;
            _holoSeed = UnityEngine.Random.value * 100f; _holoSqueeze = 0f;
            BuildHologram(_holoWide); OpenStep("projector", ref lap);
            SetHolo(HoloState.Flying); PlaceHologram(body, cam, 0f); OpenStep("place", ref lap);
        }
        // Where the map will lie. It is thrown ahead of a running survivor, to
        // where they will be when it opens; it opened on top of them (v0.7.302).
        private void AimHologram(CharacterBody body, Camera cam, float seconds)
        {
            Vector3 lead = RunLead(body, seconds);
            Vector3 ahead = cam.transform.forward; ahead.y = 0f;
            if (ahead.sqrMagnitude < 1e-4f) ahead = body.transform.forward;
            ahead.y = 0f; ahead.Normalize();
            float tan = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * cam.aspect;
            _holoScreenTop = cam.fieldOfView * 0.5f - 2f - Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(cam.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg, -10f, 12f);
            FindTableSpot(body.footPosition + lead, cam.transform.position + lead, ahead, tan, cam.fieldOfView * 0.5f - 2f + Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(cam.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg, 0f, 35f), _holoSize.Value, out _holoWide, out _holoLand, out float height);
            _holoCentre = new Vector3(_holoLand.x, height, _holoLand.z);
            float room = Physics.Raycast(_holoCentre + Vector3.up * 0.5f, Vector3.up, out var roof, _holoWide * 1.7f + 1f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore) ? roof.distance - 0.4f : _holoWide * 1.7f, high = Mathf.Max(_holoWide * 1.1f, _holoWide * 1.74f * Mathf.Sin(LeanFor(cam.transform.position + lead, _holoCentre) * Mathf.Deg2Rad) + 1.2f);
            _holoHover = _holoCentre + Vector3.up * Mathf.Max(2.5f, Mathf.Min(room, high));
            // Under a low roof it leans less, or its far edge went through.
            _holoLeanRoom = Mathf.Asin(Mathf.Clamp01((Mathf.Min(room, high) - 0.5f) / (_holoWide * 1.74f))) * Mathf.Rad2Deg; _holoAt = _holoCentre;
            _holoFace = cam.transform.position + lead - _holoCentre; _holoFace.y = 0f; _holoFace = _holoFace.sqrMagnitude > 0.01f ? _holoFace.normalized : -ahead;
        }
        // How far the survivor runs in that time, along the ground and no farther than a wall or a drop.
        private static Vector3 RunLead(CharacterBody body, float seconds)
        {
            if (!body.characterMotor) return Vector3.zero;
            Vector3 run = body.characterMotor.velocity; run.y = 0f; float length = Mathf.Min(run.magnitude * seconds, 18f); if (length < 2f) return Vector3.zero;
            Vector3 at = body.footPosition, step = run.normalized * length / 6f; int world = LayerIndex.world.mask;
            for (int i = 0; i < 6; i++)
            {
                if (Physics.Raycast(at + Vector3.up * 1.6f, step, step.magnitude + 1f, world, QueryTriggerInteraction.Ignore)) break;
                if (!Physics.Raycast(at + step + Vector3.up * 1.6f, Vector3.down, out var ground, 5f, world, QueryTriggerInteraction.Ignore)) break;
                at = ground.point;
            }
            return at - body.footPosition;
        }
        // Halfway up it is steered once more, for a survivor who stopped or turned.
        private bool _holoAimed, _holoFresh; private Vector3 _holoBend; private float _holoNear;
        private void SteerHologram(CharacterBody body)
        {
            _holoAimed = true; var cam = ViewCamera(); if (!cam) return;
            Vector3 land = _holoLand, centre = _holoCentre, hover = _holoHover; float wide = _holoWide;
            AimHologram(body, cam, HoloFlight - _holoTime + HoloOpen + 0.5f);
            if ((_holoLand - land).sqrMagnitude < 9f) { _holoLand = land; _holoCentre = centre; _holoHover = hover; _holoWide = wide; return; }
            _holoBend = hover - _holoHover; if (Mathf.Abs(wide - _holoWide) < 0.01f) return;
            var state = _holoState; float time = _holoTime; DropHologram(); BuildHologram(_holoWide); _holoState = state; _holoTime = time; // another size
        }
        // Auto-check: the longest each step of opening the map took, in ms.
        private Dictionary<string, double> _openTimes;
        private void OpenStep(string name, ref long since)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp(); double ms = (now - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; since = now; if (_openTimes == null) return;
            _openTimes.TryGetValue(name, out double most); if (ms > most) _openTimes[name] = ms;
        }
        private float _holoHead; private string _holoWhy = ""; // why the last one went, for the auto-check
        // A little to the left, clear of the survivor and the minimap: of many
        // spots the one where the level table lies low, in plain sight and on
        // the screen. Beside a wall that is a smaller one (v0.7.270).
        private static float _holoFitWeight = 40f; // 0 in the auto-check, to compare
        private static Vector3 FindTableSpot(Vector3 foot, Vector3 eye, Vector3 straight, float tan, float low, float full, out float wide, out Vector3 land, out float height)
        {
            float best = float.MaxValue; Vector3 ahead = straight; wide = full; land = foot; height = foot.y;
            foreach (float turn in new[] { -17f, -8f, -26f, 17f, 0f, -34f, 34f, -52f, 52f })
                foreach (float share in new[] { 1f, 0.8f, 0.62f, 0.48f })
                    foreach (float gap in new[] { 1.8f, 4f })
                    {
                        float size = full * share; Vector3 way = Quaternion.Euler(0f, turn, 0f) * straight;
                        float cost = (1f - share) * 7f + Mathf.Abs(turn + 17f) * 0.03f + Mathf.Max(0f, Mathf.Abs(turn) - 17f) * 0.09f + (gap - 1.8f) * 0.25f;
                        cost += _holoFitWeight * OffScreen(foot + way * (size + gap), eye, straight, tan, size) + (_holoFitWeight > 0f ? 8f : 0f) * BelowScreen(foot + way * (size + gap), eye, straight, low, size); if (cost >= best) continue;
                        cost += TableSpot(foot, eye, way, size, size + gap, out var under, out float top) + (_holoFitWeight > 0f ? 20f : 0f) * AboveScreen(new Vector3(under.x, top, under.z), eye, straight, size); if (cost >= best) continue;
                        best = cost; ahead = way; wide = size; land = under; height = top;
                    }
            // Up against a wall or a hill there is no room ahead: it opens beside the
            // survivor, where it does not hide them (v0.7.318).
            if (_holoSide && _holoFitWeight > 0f && best > 5f)
            {
                Vector3 right = Vector3.Cross(Vector3.up, straight);
                foreach (float share in new[] { 0.62f, 0.48f, 0.4f, 0.33f, 0.27f })
                    foreach (float side in new[] { -1f, 1f })
                        foreach (float back in new[] { 0f, 1.2f, 2.4f })
                        {
                            float size = full * share, cost = 3.5f + (1f - share) * 7f + (side > 0f ? 2.2f : 0f); if (cost >= best) continue;
                            Vector3 to = right * side * (size + 0.7f) - straight * back, at = foot + to;
                            cost += _holoFitWeight * OffScreen(at, eye, straight, tan, size); if (cost >= best) continue;
                            cost += TableSpot(foot, eye, to.normalized, size, to.magnitude, out var under, out float top); if (cost >= best) continue;
                            // It floats up until its near edge clears the health bar.
                            float near = Mathf.Max(0.5f, Vector3.Dot(at - eye, straight) - size * 0.87f), lift = Mathf.Clamp(eye.y - Mathf.Tan((low - 9f) * Mathf.Deg2Rad) * near - top, 0f, 1.8f);
                            if (lift > 0f && !Physics.Raycast(new Vector3(under.x, top, under.z), Vector3.up, lift + 1f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) top += lift;
                            Vector3 middle = new Vector3(under.x, top, under.z);
                            cost += 20f * AboveScreen(middle, eye, straight, size) + 24f * BelowScreen(middle + Vector3.down * 0.55f, eye, straight, low - 6f, size) + (HidesSurvivor(middle, eye, foot, size) ? 6f : 0f); if (cost >= best) continue;
                            best = cost; ahead = straight; wide = size; land = under; height = top;
                        }
            }
            // The last resort: around the survivor's feet, or a little nearer to
            // the camera, where the view is always clear.
            if (_holoFitWeight > 0f && best > 5f)
                foreach (float share in new[] { 0.8f, 0.62f, 0.48f, 0.36f })
                    foreach (float back in new[] { 0f, 0.5f })
                    {
                        float size = full * share, cost = 3.5f + (1f - share) * 7f + _holoFitWeight * OffScreen(foot - straight * size * back, eye, straight, tan, size) + 8f * BelowScreen(foot - straight * size * back, eye, straight, low, size); if (cost >= best) continue;
                        cost += TableSpot(foot, eye, -straight, size, size * back, out var under, out float top) + 20f * AboveScreen(new Vector3(under.x, top, under.z), eye, straight, size) + (_holoSide ? 6f : 0f); if (cost >= best) continue;
                        best = cost; ahead = straight; wide = size; land = under; height = top;
                    }
            return ahead;
        }
        // How far its near edge lies below the screen, 1 for 30 degrees; low is
        // the steepest angle still on it. A cut edge beats one inside a wall.
        private static float BelowScreen(Vector3 centre, Vector3 eye, Vector3 straight, float low, float size)
        {
            float near = Mathf.Max(0.1f, Vector3.Dot(centre - eye, straight) - size * 0.87f);
            return Mathf.Max(0f, Mathf.Atan2(eye.y - centre.y - 0.55f, near) * Mathf.Rad2Deg - low) / 30f;
        }
        // How far its far edge, raised by the lean, lies above the screen, 1 for
        // 30 degrees: uphill the top of the map was cut off (v0.7.317).
        private static float _holoScreenTop = 22f;
        private static float AboveScreen(Vector3 centre, Vector3 eye, Vector3 straight, float size)
        {
            float lean = LeanFor(eye, centre) * Mathf.Deg2Rad, far = Mathf.Max(1f, Vector3.Dot(centre - eye, straight) + size * 0.87f * Mathf.Cos(lean));
            return Mathf.Max(0f, Mathf.Atan2(centre.y + size * (1.74f * Mathf.Sin(lean) + 0.15f) - eye.y, far) * Mathf.Rad2Deg - _holoScreenTop) / 30f;
        }
        private static bool _holoSide = true; // off in the auto-check, to compare
        // Does the leaning map, opened there, stand between the camera and the survivor?
        private static bool HidesSurvivor(Vector3 centre, Vector3 eye, Vector3 foot, float size)
        {
            Vector3 face = eye - centre; face.y = 0f; face.Normalize(); float lean = LeanFor(eye, centre);
            return Covers(centre + Vector3.up * size * 0.87f * Mathf.Sin(lean * Mathf.Deg2Rad), Quaternion.AngleAxis(lean, Vector3.Cross(Vector3.up, face)), eye, foot, size);
        }
        // How many of its middle and six corners a wall hides, the middle counting twice.
        private static int TableHidden(Vector3 eye, Vector3 centre, float size)
        {
            // Asks for the hit: without it the test also counts the backs of walls, which are never drawn.
            float rise = Mathf.Sin(LeanFor(eye, centre) * Mathf.Deg2Rad); Vector3 face = eye - centre; face.y = 0f; face.Normalize(); // leaning, the far corners stand higher
            int world = LayerIndex.world.mask, n = Physics.Linecast(eye, centre + Vector3.up * size * 0.87f * rise, out _, world, QueryTriggerInteraction.Ignore) ? 2 : 0;
            for (int i = 0; i < 6; i++) { float a = i * 60f * Mathf.Deg2Rad; Vector3 way = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.85f; if (Physics.Linecast(eye, centre + (way + Vector3.up * (0.87f - Vector3.Dot(way, face)) * rise) * size, out _, world, QueryTriggerInteraction.Ignore)) n++; }
            return n;
        }
        // How far the table reaches past the edges of the screen, in half screens.
        private static float OffScreen(Vector3 centre, Vector3 eye, Vector3 straight, float tan, float size)
        {
            Vector3 side = Vector3.Cross(Vector3.up, straight); float past = 0f;
            for (int i = 0; i < 6; i++)
            {
                float a = i * 60f * Mathf.Deg2Rad; Vector3 to = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * size - eye;
                past = Mathf.Max(past, Mathf.Abs(Vector3.Dot(to, side)) / (Mathf.Max(0.5f, Vector3.Dot(to, straight)) * tan) - 0.96f);
            }
            return past;
        }
        // How bad a spot is for a level table: ground poking up through it, a
        // top above eye level (seen edge-on), rock in the line of sight.
        private static float TableSpot(Vector3 foot, Vector3 eye, Vector3 way, float size, float reach, out Vector3 land, out float height)
        {
            int world = LayerIndex.world.mask; Vector3 over = foot + way * reach; float from = Physics.Raycast(foot + Vector3.up, Vector3.up, out var roof, 4f, world, QueryTriggerInteraction.Ignore) ? Mathf.Max(1f, 0.7f + roof.distance) : 5f; // under an overhang, not on top of it
            bool Ground(Vector3 at, out RaycastHit hit) => Physics.Raycast(new Vector3(at.x, foot.y + from, at.z), Vector3.down, out hit, 13f, world, QueryTriggerInteraction.Ignore);
            land = Ground(over, out var middle) ? middle.point : new Vector3(over.x, foot.y, over.z); // over a drop it hovers
            float cost = land.y < foot.y - 5f ? 4f : 0f; height = land.y + 0.55f; // over the grass
            for (int i = 0; i < 12; i++)
            {
                float a = i * 60f * Mathf.Deg2Rad, out_ = size * (i < 6 ? 1f : 0.55f);
                if (Ground(over + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * out_, out var under)) height = Mathf.Max(height, under.point.y + 0.35f);
            }
            height = Mathf.Min(height, foot.y + 4f);
            float up = height - foot.y; cost += up > 0.9f ? (up - 0.9f) * 4f : up < -2f ? (-2f - up) * 0.8f : 0f; cost += Mathf.Max(0f, height - land.y - 0.8f); // level ground lies closest under it
            int behind = TableHidden(eye, new Vector3(land.x, height + 0.4f, land.z), size); return cost + behind * 1.8f + Mathf.Max(0, behind - 1) * 2f; // a small one beats one a third inside a wall
        }
        private void SetHolo(HoloState state)
        {
            _holoState = state; _holoTime = 0f;
            if (state == HoloState.Open) HideGrass(); else if (state == HoloState.Dark) ShowGrass();
        }
        // Grass and bushes under the lit map stood up through it. Each clump is an
        // object of its own: those are not drawn until the light is out. Trees,
        // rocks and all that can be bumped into stay (v0.7.268).
        private readonly List<Renderer> _holoGrass = new List<Renderer>();
        private bool _holoGrassFound; private readonly List<(MeshRenderer, Bounds)> _grassAll = new List<(MeshRenderer, Bounds)>();
        private void HideGrass()
        {
            if (!_holoGrassFound) FindGrass();
            foreach (var r in _holoGrass) if (r) r.forceRenderingOff = true;
        }
        // Looked for while the projector is in the air (v0.7.281): done as the
        // map lit up, it shared a frame with the icons and the first picture.
        private void FindGrass()
        {
            _holoGrassFound = true; long lap = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_grassAll.Count == 0) foreach (var r in FindObjectsOfType<MeshRenderer>()) _grassAll.Add((r, r.bounds)); // once a throw: the map may glide on
            foreach (var (r, b) in _grassAll)
            {
                if (!r || r.forceRenderingOff) continue; float wide = Mathf.Max(b.extents.x, b.extents.z);
                if (b.size.y > 9f || wide > 14f) continue; // their bounds leave room for the wind: 6 m for knee-high grass
                float x = b.center.x - _holoCentre.x, z = b.center.z - _holoCentre.z, near = _holoWide + wide * 0.6f;
                if (x * x + z * z > near * near || Mathf.Abs(b.center.y - _holoCentre.y) > 5f) continue;
                var look = r.sharedMaterial; if (!look || look.shader.name.IndexOf("SpeedTree", System.StringComparison.OrdinalIgnoreCase) < 0 && r.name.IndexOf("grass", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (r.GetComponent<Collider>()) continue;
                _holoGrass.Add(r);
            }
            OpenStep("grass", ref lap);
        }
        private void ShowGrass() { foreach (var r in _holoGrass) if (r) r.forceRenderingOff = false; _holoGrass.Clear(); _holoGrassFound = false; }
        private void PutOutHologram(float over)
        {
            if (_holoState == HoloState.Dying || _holoState == HoloState.Dark || _holoState == HoloState.None) return;
            if (_holoState != HoloState.Open) { DropHologram(); return; }
            _holoDieFor = over; SetHolo(HoloState.Dying);
        }
        private void DropHologram()
        {
            _holoState = HoloState.None; ShowGrass(); _grassAll.Clear();
            if (_wholePanel) Destroy(_wholePanel);
            _wholePanel = null; _holoBolts.Clear(); _holoRays.Clear(); _holoItems.Clear(); _holoNextItems = 0f;
            foreach (var o in _holoOwned) if (o) Destroy(o);
            _holoOwned.Clear();
        }

        // Every LateUpdate, after the survivor has moved; body is null when nobody is alive.
        private void UpdateHologram(CharacterBody body)
        {
            if (_holoState == HoloState.None) return;
            if (!_wholePanel || !_wholePanel.activeSelf) { _holoWhy = "panel " + (_wholePanel ? "off" : "gone"); DropHologram(); return; } // it went with its stage, or the minimap was switched off
            if (!body) { _holoWhy = "no survivor"; DropHologram(); return; }
            _holoTime += Time.deltaTime;
            float light = 0f, grow = 0f;
            switch (_holoState)
            {
                case HoloState.Flying:
                    if (!_holoAimed && _holoTime > HoloFlight * 0.45f) SteerHologram(body);
                    else if (!_holoGrassFound && _holoTime > HoloFlight * 0.5f) FindGrass();
                    else if (_holoGrassFound) { long lap = System.Diagnostics.Stopwatch.GetTimestamp(); RefreshHoloItems(); OpenStep("icons", ref lap); }
                    if (_holoTime >= HoloFlight) SetHolo(HoloState.Waiting); break;
                case HoloState.Waiting:
                    if (!WholeReady) break;
                    // Just after a stage loads it hangs waiting for the map: a survivor who ran on gets it thrown after them (v0.7.303).
                    if (_holoFresh && _holoTime > 0.3f && ViewCamera())
                    {
                        Vector3 land = _holoLand, centre = _holoCentre, hover = _holoHover, from = _holoDevice.position; float wide = _holoWide;
                        AimHologram(body, ViewCamera(), HoloFlight + HoloOpen + 0.5f);
                        if ((_holoLand - land).sqrMagnitude > 9f)
                        {
                            DropHologram(); BuildHologram(_holoWide); _holoFrom = from; _holoBend = Vector3.zero; _holoAimed = true; _holoFresh = false; SetHolo(HoloState.Flying); break;
                        }
                        _holoLand = land; _holoCentre = centre; _holoHover = hover; _holoWide = wide;
                    }
                    _holoFresh = false; SetHolo(HoloState.Open); break;
                case HoloState.Open:
                    grow = Mathf.SmoothStep(0f, 1f, _holoTime / HoloOpen);
                    light = HologramLight.Opening(_holoTime / HoloOpen, _holoTime, _holoSeed);
                    if (_holoTime > _holoSeconds.Value && !_holoForever) { _holoDieFor = HoloDie; SetHolo(HoloState.Dying); }
                    break;
                case HoloState.Dying:
                    grow = 1f; light = HologramLight.Dying(_holoTime / _holoDieFor, _holoTime, _holoSeed);
                    if (_holoTime >= _holoDieFor) SetHolo(HoloState.Dark);
                    break;
                case HoloState.Dark: if (_holoTime >= HoloDark) { DropHologram(); return; } break;
            }
            _holoLight = light;
            var cam = ViewCamera(); if (!cam) return;
            MakeWay(body, cam, grow); PlaceHologram(body, cam, grow);
        }

        private int _holoStill; private float _holoShownRamp, _holoSure;
        private static bool SamePicture(WholePose a, WholePose b) => (a.Position - b.Position).sqrMagnitude < 1e-6f * a.Far * a.Far * 0.01f && Quaternion.Angle(a.Rotation, b.Rotation) < 0.02f && (a.Player - b.Player).sqrMagnitude < 1e-6f && Mathf.Abs(a.Fov - b.Fov) < 0.01f && Mathf.Abs(a.Squeeze - b.Squeeze) < 0.001f && a.Uncut == b.Uncut;
        private void PlaceHologram(CharacterBody body, Camera cam, float grow)
        {
            // The projector: tossed up spinning, then it hangs over the map with
            // its lens down; when its light is out it drops (v0.7.264).
            float f = _holoState == HoloState.Flying ? Mathf.Clamp01(_holoTime / HoloFlight) : 1f, ease = 1f - (1f - f) * (1f - f), sway = f < 1f ? 0f : 0.09f * Mathf.Sin(Time.time * 1.7f), fallen = _holoState == HoloState.Dark ? 9f * _holoTime * _holoTime : 0f;
            _holoDevice.position = Vector3.Lerp(_holoFrom, _holoHover + _holoBend * Mathf.SmoothStep(1f, 0f, (f - 0.45f) / 0.55f), ease) + Vector3.up * (1.6f * Mathf.Sin(f * Mathf.PI) * (1f - f) + sway - fallen);
            _holoDevice.rotation = Quaternion.Euler(180f + (1f - ease) * 720f, ease * 540f + (f < 1f ? 0f : Time.time * 35f % 360f), 0f);
            _holoDevice.localScale = Vector3.one * (_holoState == HoloState.Dark ? Mathf.Clamp01((HoloDark - _holoTime) * 3f) : 1f) * Mathf.Lerp(0.3f, 1f, (Vector3.Distance(cam.transform.position, _holoDevice.position) - 2.5f) / 5f); // small beside a wall, where it hangs right before the camera
            bool lit = grow > 0.01f && _holoLight > 0.004f && WholeReady;
            _holoTable.gameObject.SetActive(lit); _holoTexts.gameObject.SetActive(lit);
            foreach (var card in new[] { _holoRange[0], _holoRange[1], _holoRangeText[0].transform, _holoRangeText[1].transform, _holoCardCut, _holoCardGhost, _holoArrow, _holoBeam, _holoTop, _holoCone, _holoPulse }) card.gameObject.SetActive(lit);
            _holoLamp.intensity = lit ? 2.2f * _holoLight * grow : _holoState == HoloState.Dark ? 0f : 0.5f;
            foreach (var bolt in _holoBolts) bolt.enabled = lit;
            foreach (var ray in _holoRays) ray.enabled = lit;
            if (!lit) { foreach (var item in _holoItems.Values) if (item.Root) item.Root.gameObject.SetActive(false); return; }

            float size = _holoWide, fit = size / _holoBuilt; // it may have been built at another size
            _holoLamp.transform.position = _holoCentre + Vector3.up * 0.4f; _holoLamp.range = size * 3f;
            Vector3 eye = cam.transform.position; Quaternion lean = LeanHologram(body, eye, size, grow);
            _holoTable.SetPositionAndRotation(_holoAt, lean); _holoTable.localScale = Vector3.one * grow * fit;
            _holoTop.SetPositionAndRotation(_holoAt, lean); _holoTop.localScale = Vector3.one * grow * fit;

            var area = _wholeModel.AreaAt(body.footPosition.x, body.footPosition.z);
            // Tall stages, and a survivor high above, are drawn smaller so they fit too.
            float bottom = Mathf.Max(_wholeModel.Floor, area.Y - area.HalfHeight), wide = Mathf.Max(area.Radius, Mathf.Max(area.HalfHeight * 2f, (body.footPosition.y - bottom) * 1.1f) * HoloTall);
            // So are those with something to find beyond their walkable ground, a
            // little: what lies farther still stands on the table's edge.
            long lap = System.Diagnostics.Stopwatch.GetTimestamp(); RefreshHoloItems(); OpenStep("icons", ref lap); float reach = wide;
            foreach (var item in _holoItems.Values)
            {
                if (!item.Target) continue;
                Vector3 p = item.Target.position; float out_ = Mathf.Sqrt((p.x - area.X) * (p.x - area.X) + (p.z - area.Z) * (p.z - area.Z));
                reach = Mathf.Max(reach, out_ / (1.15f * HoloTableToMap));
            }
            wide = Mathf.Min(reach, wide * 1.2f);
            wide = Mathf.Min(wide, area.Radius * 3f);
            float mapRadius = size / HoloTableToMap, perWorld = wide * MinimapWorldScale / mapRadius; // model units per metre
            float floor = float.IsNegativeInfinity(_wholeModel.Floor) ? area.Y - area.HalfHeight : Mathf.Max(_wholeModel.Floor, area.Y - area.HalfHeight - WholeStageModel.Base);
            floor = Mathf.Max(floor, area.Y - Mathf.Max(area.Radius * 0.2f, wide > area.Radius ? area.HalfHeight : 0f)); // deep stages reach through the table instead of floating over it
            Vector3 anchor = WholePoint(new Vector3(area.X, floor, area.Z));
            Vector3 middle = _holoAt + lean * Vector3.up * (0.22f * mapRadius) * grow;
            Vector3 toMiddle = middle - eye; float distance = toMiddle.magnitude, half = mapRadius * HoloCard;
            if (distance < half * 0.55f) { eye = middle - toMiddle.normalized * half * 0.55f; distance = half * 0.55f; }
            Quaternion look = Quaternion.LookRotation(middle - eye, cam.transform.up), back = Quaternion.Inverse(lean);
            // Colours stretch over the whole height of the stage around the survivor.
            float rise = area.Y + area.HalfHeight - body.footPosition.y, fall = body.footPosition.y - (area.Y - area.HalfHeight);
            float squeeze = Mathf.Clamp(Mathf.Min(40f / Mathf.Max(40f, rise), 40f / Mathf.Max(40f, fall)), 0.12f, 1f);
            _holoSqueeze = _holoSqueeze <= 0f ? squeeze : Mathf.Lerp(_holoSqueeze, squeeze, 1f - Mathf.Exp(-Time.deltaTime * 2f));
            // The same eye, seen from the model's side.
            var pose = new WholePose
            {
                Position = anchor + back * (eye - _holoAt) * perWorld / Mathf.Max(0.05f, grow),
                Rotation = back * look, Perspective = true, Ghost = _wholeGhostTurn || _holoTime < 0.1f, Aspect = 1f, Squeeze = _holoSqueeze,
                Fov = 2f * Mathf.Atan2(half, distance) * Mathf.Rad2Deg,
                Near = Mathf.Max(0.05f, (distance - half * 1.5f) * perWorld), Far = (distance + half * 1.8f) * perWorld,
                Player = WholePoint(body.footPosition), Uncut = area.Y - body.footPosition.y > 60f // far below the stage: cutting would leave nothing (moon2)
            };
            lap = System.Diagnostics.Stopwatch.GetTimestamp(); // The card keeps the place it was drawn for until the next picture, so nothing swims.
            bool picture = !MapPictureLimit || grow < 1f || Time.unscaledTime >= _nextWholePicture;
            if (grow >= 1f && !MapTurn(true)) picture = false;
            // Standing still, the last picture is still right (v0.7.282); four
            // more after any move, so the ghost layer has caught up too.
            float ramp = _modelRampMaterial.GetTextureOffset("_MainTex").x;
            if (!SamePicture(pose, _holoShown) || Mathf.Abs(ramp - _holoShownRamp) > 0.0005f) _holoStill = 0;
            if (MapPictureLimit && grow >= 1f && _holoTime > 1f && _holoStill >= 4 && Time.unscaledTime < _holoSure) picture = false;
            if (picture) { _holoStill++; _holoShownRamp = ramp; _holoSure = Time.unscaledTime + 1f; _nextWholePicture = Time.unscaledTime + 0.0205f; _wholeGhostTurn = !_wholeGhostTurn; _holoShown = pose; MakeWholeCamera(); RenderWhole(pose, _wholeCut, _wholeFull); long drawn = lap; Lap(4, ref lap); OpenStep("picture", ref drawn); }

            void Card(Transform card, float nearer) { card.SetPositionAndRotation(middle - (middle - eye).normalized * nearer, look); card.localScale = new Vector3(half * 2f, half * 2f, 1f) * grow; }
            if (picture) { Card(_holoCardCut, 0f); Card(_holoCardGhost, 0f); }
            float flicker = _holoLight * _holoClear;
            _holoCutMaterial.SetVector("_Color", new Vector4(0.80f, 0.80f, 0.82f, Mathf.Clamp01(1.08f * flicker)));
            _holoGhostMaterial.SetVector("_Color", new Vector4(0.3f, 0.5f, 0.6f, 0.20f * flicker));
            // Walking over the map, its header and beam fold away: they filled the screen (v0.7.302).
            float off = Vector3.Distance(cam.transform.position, _holoCentre) / size; _holoHeadNear = Mathf.MoveTowards(_holoHeadNear, _holoHeadFits && _holoNear > 0.5f && !BossBarShown() ? 1f : 0f, Time.deltaTime * 5f); _holoNear = Mathf.MoveTowards(_holoNear, off < (_holoNear > 0.5f ? 1.15f : 1.3f) ? 0f : 1f, Time.deltaTime * 5f);
            SetGlow(_holoConeGlow, 0.34f * flicker * Mathf.Lerp(0.25f, 1f, _holoNear)); SetGlow(_holoGlow, 0.34f * flicker);
            _holoTopMaterial.SetVector("_Color", new Vector4(1f, 1f, 1f, 0.985f * Mathf.Clamp01(flicker)));
            _holoSolid.SetVector("_Color", new Vector4(1f, 1f, 1f, Mathf.Clamp01(flicker)));
            _holoTexts.gameObject.SetActive(flicker > 0.3f && _holoHeadNear > 0.02f); // letters keep a dark outline, so they go out at once

            // You: a white arrow lying on the map, under a thin beam.
            _holoMap = place => _holoAt + lean * ((WholePoint(place) - anchor) / perWorld) * grow;
            Vector3 onMap = _holoMap(body.footPosition), up = lean * Vector3.up;
            Vector3 aim = body.inputBank ? body.inputBank.aimDirection : body.transform.forward; aim.y = 0f;
            Quaternion facing = aim.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(aim) : Quaternion.identity;
            Vector3 lift = -(onMap - eye).normalized * 0.05f;
            // Seen from low down the arrow stands up a little, or it is only a sliver.
            Vector3 toEye = Vector3.ProjectOnPlane(eye - onMap, up).normalized; float low = Mathf.Max(0f, 42f - Vector3.Angle(toEye, eye - onMap)) * Mathf.Deg2Rad;
            Quaternion raise = Quaternion.FromToRotation(up, up * Mathf.Cos(low) + toEye * Mathf.Sin(low));
            _holoArrow.SetPositionAndRotation(onMap + up * (0.05f + size * 0.09f * Mathf.Sin(low)) + lift, raise * lean * facing); _holoArrow.localScale = Vector3.one * size * 0.07f * grow;
            PlaceHoloRanges(onMap + up * 0.04f + lift, lean, cam.transform.rotation, toEye, mapRadius / wide, size, grow, flicker);
            float pulse = _holoTime / 1.6f % 1f; _holoPulse.SetPositionAndRotation(onMap + up * 0.04f + lift, lean); _holoPulse.localScale = Vector3.one * size * Mathf.Lerp(0.07f, 0.24f, pulse) * grow; _holoPulse.gameObject.SetActive(lit);
            SetGlow(_holoPulseMaterial, 0.9f * (1f - pulse) * flicker);
            Vector3 side = Vector3.Cross(up, onMap - eye).normalized;
            _holoBeam.SetPositionAndRotation(onMap + up * 0.05f, Quaternion.LookRotation(Vector3.Cross(side, up), up)); _holoBeam.localScale = new Vector3(size * 0.012f, size * 0.34f, 1f) * grow;
            // Text and tokens lie flat on the screen, or they look skewed. The header
            // moves down over the map rather than off the top of the screen.
            Quaternion square = cam.transform.rotation; Vector3 cardUp = square * Vector3.up; 
            // Just over the highest token, as it looks from here.
            float highest = 0.25f; foreach (var item in _holoShownItems) if (item.Root) highest = Mathf.Max(highest, Vector3.Dot(item.Root.position - _holoAt, cardUp) / size + (item.Near ? 0.12f : 0.05f));
            for (int i = 0; i < 6; i++) { float an = i * 60f * Mathf.Deg2Rad; highest = Mathf.Max(highest, Vector3.Dot(lean * new Vector3(Mathf.Cos(an), 0.13f, Mathf.Sin(an)), cardUp) * grow); }
            _holoHead = _holoHead <= 0f ? highest : Mathf.Lerp(_holoHead, highest, 1f - Mathf.Exp(-Time.deltaTime * 5f));
            // As large as the room up to the top of the screen allows; with too
            // little it folds away rather than cover the map (v0.7.313).
            float under = _holoHead + 0.03f, low_ = cam.WorldToViewportPoint(_holoAt + cardUp * size * under).y, high_ = cam.WorldToViewportPoint(_holoAt + cardUp * size * (under + 0.2f)).y;
            float room = high_ > low_ + 0.001f ? (0.985f - low_) / (high_ - low_) * 0.2f / 0.64f : 0f; _holoHeadFits = room > (_holoHeadFits ? 0.4f : 0.46f);
            float head = Mathf.Clamp(room, 0.4f, 0.7f), over = under - 0.90f * head;
            // Drawn nearer and smaller, which looks the same but clears most rock beside the table.
            const float nearer = 0.65f; Vector3 seen = cam.transform.position;
            _holoTexts.SetPositionAndRotation(seen + (_holoAt + cardUp * size * over - seen) * nearer, square); _holoTexts.localScale = Vector3.one * fit * head * grow * nearer * _holoHeadNear;

            lap = System.Diagnostics.Stopwatch.GetTimestamp(); PlaceHoloItems(_holoMap, square, up, size, grow, flicker); Lap(5, ref lap);

            // The beam: from the lens to every corner of the table.
            Vector3 lens = _holoDevice.position + Vector3.down * 0.34f;
            for (int i = 0; i < 6; i++)
            {
                float an = i * 60f * Mathf.Deg2Rad; var way = new Vector3(Mathf.Cos(an), 0f, Mathf.Sin(an)); Vector3 corner = _holoTable.TransformPoint(way * _holoBuilt);
                _holoConeAt[i] = lens + way * 0.12f; _holoConeAt[i + 6] = corner;
                _holoRays[i].SetPosition(0, _holoConeAt[i]); _holoRays[i].SetPosition(1, corner);
            }
            _holoConeMesh.SetVertices(_holoConeAt); _holoConeMesh.RecalculateBounds();
            if (Time.time >= _holoNextBolt)
            {
                _holoNextBolt = Time.time + UnityEngine.Random.Range(0.05f, 0.11f);
                for (int i = 0; i < _holoBolts.Count; i++)
                {
                    float an = i * 120f * Mathf.Deg2Rad;
                    Bolt(_holoBolts[i], lens, _holoTable.TransformPoint(new Vector3(Mathf.Cos(an), 0f, Mathf.Sin(an)) * _holoBuilt), 0.2f);
                }
            }
            foreach (var bolt in _holoBolts) bolt.widthMultiplier = 0.011f * Mathf.Clamp01(flicker * 1.2f);
        }
        private WholePose _holoShown; private float _holoSqueeze;
        private Transform _holoTop, _holoCone, _holoPulse; private Material _holoPulseMaterial; private Material _holoTopMaterial; private Material _holoConeGlow; private Mesh _holoConeMesh;
        private readonly List<Vector3> _holoConeAt = new List<Vector3>(new Vector3[12]); private readonly List<LineRenderer> _holoRays = new List<LineRenderer>();
        private static void Bolt(LineRenderer line, Vector3 from, Vector3 to, float wild)
        {
            int n = line.positionCount;
            for (int i = 0; i < n; i++)
            {
                float t = i / (n - 1f);
                line.SetPosition(i, Vector3.Lerp(from, to, t) + UnityEngine.Random.insideUnitSphere * wild * Mathf.Sin(t * Mathf.PI));
            }
        }

        // ---- What it is made of ----
        // The stock sprite shader multiplies colour by alpha and blends over.
        // A colour of K with alpha 1/K therefore adds light instead of covering.
        private static void SetGlow(Material m, float power) { const float k = 10f; m.SetVector("_Color", new Vector4(k, k, k, power / k)); }
        private Material HoloMaterial(string name, Texture texture)
        {
            var m = new Material(Shader.Find("Sprites/Default")) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset, mainTexture = texture };
            _holoOwned.Add(m); return m;
        }
        private void BuildHologram(float size)
        {
            MakeWholeCamera(); _holoBuilt = size;
            if (!_holoSoft)
            {
                // A soft line: bright in the middle, gone at both edges.
                _holoSoft = new Texture2D(64, 4, TextureFormat.RGBA32, false) { name = "SecondChanceHoloSoft", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
                var p = new Color[64 * 4];
                for (int i = 0; i < p.Length; i++) { float x = Mathf.Abs((i % 64 + 0.5f) / 32f - 1f); p[i] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.75f * Mathf.Exp(-x * x * 40f) + 0.35f * Mathf.Exp(-x * x * 5f) * (1f - x))); }
                _holoSoft.SetPixels(p); _holoSoft.Apply(false, true);
            }
            _wholePanel = new GameObject("SecondChanceHologram");
            _holoGlow = HoloMaterial("SecondChanceHoloGlow", _holoSoft); SetGlow(_holoGlow, 1f);
            _holoSolid = HoloMaterial("SecondChanceHoloSolid", null);
            _holoCutMaterial = HoloMaterial("SecondChanceHoloMap", _wholeCut); _holoGhostMaterial = HoloMaterial("SecondChanceHoloGhost", _wholeFull);

            Transform Piece(string name, Mesh mesh, Material material, int order)
            {
                _holoOwned.Add(mesh);
                var go = new GameObject(name); go.transform.SetParent(_wholePanel.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh; var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.lightProbeUsage = LightProbeUsage.Off; r.sortingOrder = order < -1 ? order : order + HoloOver;
                return go.transform;
            }
            // A dark glass top behind the map, so the world does not shine through it.
            _holoTopMaterial = HoloMaterial("SecondChanceHoloTop", null); var top = new HoloMesh(); var glass = new Color(0.03f, 0.07f, 0.12f, 1f);
            for (int i = 0; i < 6; i++) { float a = i * 60f * Mathf.Deg2Rad, b = (i + 1) * 60f * Mathf.Deg2Rad; top.Triangle(Vector3.zero, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * size, new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * size, glass); }
            _holoTop = Piece("Top", top.Build("SecondChanceHoloTop"), _holoTopMaterial, -1);
            // The projector's beam, brightest at the lens.
            var cone = _holoConeMesh = new Mesh { name = "SecondChanceHoloCone" }; cone.MarkDynamic(); cone.SetVertices(_holoConeAt);
            var coneTint = new Color[12]; var coneUv = new Vector2[12]; var coneIndex = new List<int>();
            for (int i = 0; i < 6; i++) { coneTint[i] = new Color(0.10f, 0.62f, 1f, 0.022f); coneTint[i + 6] = new Color(0.07f, 0.5f, 1f, 0.002f); coneUv[i] = coneUv[i + 6] = new Vector2(0.5f, 0.5f); int n = (i + 1) % 6; coneIndex.AddRange(new[] { i, i + 6, n + 6, i, n + 6, n }); }
            cone.colors = coneTint; cone.uv = coneUv; cone.SetTriangles(coneIndex, 0); _holoConeGlow = HoloMaterial("SecondChanceHoloBeam", _holoSoft); _holoCone = Piece("Beam", cone, _holoConeGlow, -2);
            _holoTable = Piece("Table", TableMesh(size), _holoGlow, 0);
            var card = new HoloMesh(); card.Quad(new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f), Color.white, Color.white, true);
            _holoCardCut = Piece("Map", card.Build("SecondChanceHoloCard"), _holoCutMaterial, 2);
            // The ghost fades out toward its rim: high cave roofs reach past the card.
            _holoCardGhost = Piece("Ghost", FadingDisc(), _holoGhostMaterial, 1);
            var arrow = new HoloMesh(); Color dark = new Color(0.02f, 0.03f, 0.05f, 1f);
            void Head(float s, float y, Color c) { arrow.Triangle(new Vector3(0f, y, 1.25f * s), new Vector3(0.95f * s, y, -1f * s), new Vector3(0f, y, -0.5f * s), c); arrow.Triangle(new Vector3(0f, y, 1.25f * s), new Vector3(0f, y, -0.5f * s), new Vector3(-0.95f * s, y, -1f * s), c); }
            Head(1.45f, 0f, dark); Head(1f, 0f, Color.white);
            _holoArrow = Piece("Survivor", arrow.Build("SecondChanceHoloArrow"), _holoSolid, 12);
            var wave = new HoloMesh(); wave.Ring(Vector3.zero, 1f, 0.13f, 40, Color.white); _holoPulseMaterial = HoloMaterial("SecondChanceHoloPulse", _holoSoft); SetGlow(_holoPulseMaterial, 0f);
            _holoPulse = Piece("You", wave.Build("SecondChanceHoloPulse"), _holoPulseMaterial, 4);
            var beam = new HoloMesh(); beam.Quad(new Vector3(-0.5f, 0f), new Vector3(0.5f, 0f), new Vector3(0.5f, 1f), new Vector3(-0.5f, 1f), HoloWhite, new Color(1f, 1f, 1f, 0f), true, true);
            _holoBeam = Piece("Beam", beam.Build("SecondChanceHoloBeam"), _holoGlow, 4);

            // The projector itself: a dark drum on three feet, with a lens on top.
            var device = new GameObject("Projector"); device.transform.SetParent(_wholePanel.transform, false); _holoDevice = device.transform;
            Material metal = null, trim = null;
            if (_modelRampMaterial) { metal = new Material(_modelRampMaterial.shader) { color = new Color(0.16f, 0.18f, 0.23f) }; trim = new Material(_modelRampMaterial.shader) { color = new Color(0.55f, 0.40f, 0.16f) }; _holoOwned.Add(metal); _holoOwned.Add(trim); }
            void Part(PrimitiveType type, Vector3 at, Vector3 scale, float turn, Material made)
            {
                var go = GameObject.CreatePrimitive(type); Destroy(go.GetComponent<Collider>()); go.transform.SetParent(_holoDevice, false);
                go.transform.localPosition = at; go.transform.localScale = scale; go.transform.localRotation = Quaternion.Euler(0f, turn, 0f); if (made) go.GetComponent<MeshRenderer>().sharedMaterial = made;
            }
            Part(PrimitiveType.Cylinder, Vector3.up * 0.12f, new Vector3(0.74f, 0.06f, 0.74f), 0f, metal); Part(PrimitiveType.Cylinder, Vector3.up * 0.20f, new Vector3(0.62f, 0.035f, 0.62f), 0f, trim); Part(PrimitiveType.Cylinder, Vector3.up * 0.26f, new Vector3(0.40f, 0.05f, 0.40f), 0f, metal);
            for (int i = 0; i < 3; i++) Part(PrimitiveType.Cube, Quaternion.Euler(0f, i * 120f, 0f) * new Vector3(0f, 0.06f, 0.40f), new Vector3(0.14f, 0.12f, 0.26f), i * 120f, metal);
            var rim = new HoloMesh(); rim.Ring(Vector3.up * 0.185f, 0.375f, 0.09f, 40, HoloCyan); rim.Ring(Vector3.up * 0.32f, 0.10f, 0.20f, 24, HoloWhite);
            var rimGlow = HoloMaterial("SecondChanceHoloRim", _holoSoft); SetGlow(rimGlow, 1.4f);
            var ring = Piece("Rim", rim.Build("SecondChanceHoloRim"), rimGlow, 1); ring.SetParent(_holoDevice, false);
            var trail = device.AddComponent<TrailRenderer>(); trail.sharedMaterial = rimGlow; trail.time = 0.28f; trail.startWidth = 0.32f; trail.endWidth = 0f; trail.startColor = HoloCyan; trail.endColor = new Color(0.3f, 0.6f, 1f, 0f); trail.shadowCastingMode = ShadowCastingMode.Off;
            var lamp = new GameObject("Lamp"); lamp.transform.SetParent(_wholePanel.transform, false); lamp.transform.position = _holoLand + Vector3.up * 0.9f;
            _holoLamp = lamp.AddComponent<Light>(); _holoLamp.type = LightType.Point; _holoLamp.color = HoloCyan; _holoLamp.range = size * 3f; _holoLamp.shadows = LightShadows.None;

            for (int i = 0; i < 6; i++)
            {
                var go = new GameObject("Ray" + i); go.transform.SetParent(_wholePanel.transform, false);
                var line = go.AddComponent<LineRenderer>(); line.sharedMaterial = _holoGlow; line.positionCount = 2; line.useWorldSpace = true; line.shadowCastingMode = ShadowCastingMode.Off; line.sortingOrder = -2;
                line.startColor = new Color(0.3f, 0.85f, 1f, 0.4f); line.endColor = new Color(0.3f, 0.85f, 1f, 0.04f); line.startWidth = 0.03f; line.endWidth = 0.05f; _holoRays.Add(line);
            }
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject("Bolt" + i); go.transform.SetParent(_wholePanel.transform, false);
                var line = go.AddComponent<LineRenderer>(); line.sharedMaterial = _holoGlow; line.positionCount = 11; line.useWorldSpace = true; line.shadowCastingMode = ShadowCastingMode.Off; line.sortingOrder = -2;
                line.startColor = line.endColor = i == 0 ? HoloWhite : HoloViolet; line.widthMultiplier = 0.055f; line.textureMode = LineTextureMode.Stretch; _holoBolts.Add(line);
            }
            BuildHoloTexts(size);
            _holoRangeGlow = HoloMaterial("SecondChanceHoloRange", null); _holoRangeStep = 0f;
            for (int i = 0; i < 2; i++)
            {
                var band = _holoRangeMesh[i] = new Mesh { name = "SecondChanceHoloRange" }; band.MarkDynamic(); band.SetVertices(_holoRangeAt); band.SetColors(_holoRangeTint); var index = new int[RangeSteps * 6];
                for (int k = 0; k < RangeSteps; k++) { int a = k * 2; new[] { a, a + 1, a + 3, a, a + 3, a + 2 }.CopyTo(index, k * 6); }
                band.SetTriangles(index, 0); _holoRange[i] = Piece("Range" + i, band, _holoRangeGlow, 3); _holoRangeText[i] = HoloText(_wholePanel.transform, "", 1.5f, 5); _holoRangeText[i].color = new Color(0.35f, 0.85f, 1f, 0.9f); // blue like the table, or they pass for a pin's
            }
        }
        // Rings at two round distances from the survivor, to judge how far things are.
        private readonly Transform[] _holoRange = new Transform[2]; private readonly TextMeshPro[] _holoRangeText = new TextMeshPro[2]; private Material _holoRangeGlow; private float _holoRangeStep;
        private const int RangeSteps = 96; private readonly Mesh[] _holoRangeMesh = new Mesh[2];
        private readonly List<Vector3> _holoRangeAt = new List<Vector3>(new Vector3[RangeSteps * 2 + 2]); private readonly List<Color> _holoRangeTint = new List<Color>(new Color[RangeSteps * 2 + 2]);
        private static float OutOfHex(Vector3 p, float size) => Mathf.Max(Mathf.Abs(p.z) / 0.8660254f, Mathf.Abs(p.x) + Mathf.Abs(p.z) / 1.7320508f) / size;
        private void PlaceHoloRanges(Vector3 at, Quaternion lean, Quaternion square, Vector3 toEye, float perMetre, float size, float grow, float light)
        {
            Quaternion flat = Quaternion.Inverse(lean); Vector3 up = lean * Vector3.up;
            float step = 25f; while (step * perMetre < size * 0.17f && step < 400f) step *= 2f;
            for (int i = 0; i < 2; i++)
            {
                float far = step * (i + 1) * perMetre * grow, half = size * 0.004f; bool lit = light > 0.3f;
                _holoRange[i].gameObject.SetActive(lit); _holoRangeText[i].gameObject.SetActive(lit); if (!lit) continue;
                // Only the part over the map.
                for (int k = 0; k <= RangeSteps; k++)
                {
                    float a = k * Mathf.PI * 2f / RangeSteps; var way = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); way = lean * way; _holoRangeAt[k * 2] = at + way * (far - half); _holoRangeAt[k * 2 + 1] = at + way * (far + half);
                    _holoRangeTint[k * 2] = _holoRangeTint[k * 2 + 1] = new Color(1f, 1f, 1f, Mathf.InverseLerp(0.99f, 0.95f, OutOfHex(flat * (at + way * far - _holoAt), size * grow)));
                }
                _holoRangeMesh[i].SetVertices(_holoRangeAt); _holoRangeMesh[i].SetColors(_holoRangeTint); _holoRangeMesh[i].RecalculateBounds();
                // Its distance stands on it, toward you if there is map there.
                Vector3 spot = at + toEye * far; bool on = false;
                foreach (float turn in new[] { 25f, -25f, 60f, -60f, 95f, -95f, 140f, -140f }) { spot = at + Quaternion.AngleAxis(turn, up) * toEye * far; if (on = OutOfHex(flat * (spot - _holoAt), size * grow) < 0.9f) break; }
                _holoRangeText[i].enabled = on;
                _holoRangeText[i].transform.SetPositionAndRotation(spot + up * size * 0.025f, square); _holoRangeText[i].transform.localScale = Vector3.one * size * 0.36f * grow;
                if (step != _holoRangeStep) _holoRangeText[i].text = (step * (i + 1)).ToString("F0") + "m";
            }
            if (light > 0.3f) _holoRangeStep = step; _holoRangeGlow.SetVector("_Color", new Vector4(1f, 1f, 1f, 0.5f * light));
        }
        private TextMeshPro HoloText(Transform parent, string text, float points, int order)
        {
            var go = new GameObject("Text"); go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshPro>(); var font = RoR2.UI.HGTextMeshProUGUI.defaultLanguageFont; if (font) t.font = font;
            t.text = text; t.fontSize = points; t.alignment = TextAlignmentOptions.Center; t.enableWordWrapping = false; t.color = Color.white; t.sortingOrder = order + HoloOver; t.rectTransform.sizeDelta = new Vector2(8f, 3f);
            if (_holoTextGlow) t.fontSharedMaterial = _holoTextGlow; return t;
        }

        private static Mesh FadingDisc()
        {
            const int steps = 48; var at = new List<Vector3> { Vector3.zero }; var tint = new List<Color> { Color.white }; var index = new List<int>();
            foreach (float r in new[] { 0.34f, 0.5f })
                for (int i = 0; i < steps; i++) { float a = i * Mathf.PI * 2f / steps; at.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a)) * r); tint.Add(new Color(1f, 1f, 1f, r < 0.4f ? 1f : 0f)); }
            for (int i = 0; i < steps; i++) { int a = 1 + i, b = 1 + (i + 1) % steps, c = a + steps, d = b + steps; index.AddRange(new[] { 0, a, b, a, c, d, a, d, b }); }
            var uv = new List<Vector2>(); foreach (var p in at) uv.Add(new Vector2(p.x + 0.5f, p.y + 0.5f));
            var m = new Mesh { name = "SecondChanceHoloGhost" }; m.SetVertices(at); m.SetUVs(0, uv); m.SetColors(tint); m.SetTriangles(index, 0); m.RecalculateBounds(); return m;
        }
        private readonly List<(TextMeshPro Text, string Word, Color Tint)> _holoKey = new List<(TextMeshPro, string, Color)>();
        private void BuildHoloTexts(float size)
        {
            _holoTexts = new GameObject("Texts").transform; _holoTexts.SetParent(_wholePanel.transform, false); _holoTextGlow = null;
            // All of it stands over the table, clear of the minimap: the name,
            // the height scale with the survivor in the middle, the icon key.
            var scale = new HoloMesh(); const int steps = 48; float x = size * 0.6f, h = size * 0.034f, y = size * 1.16f, key = size * 0.98f;
            // Dark glass behind it: the projector and bright sky showed through the letters.
            var pane = new Color(0.01f, 0.03f, 0.05f, 0.62f); scale.Quad(new Vector3(-size * 1.08f, size * 0.90f, 0.01f), new Vector3(size * 1.08f, size * 0.90f, 0.01f), new Vector3(size * 1.08f, size * 1.54f, 0.01f), new Vector3(-size * 1.08f, size * 1.54f, 0.01f), pane, pane, true);
            var edge = new Color(0.02f, 0.04f, 0.07f, 1f); scale.Quad(new Vector3(-x - h * 0.4f, y - h * 1.4f), new Vector3(x + h * 0.4f, y - h * 1.4f), new Vector3(x + h * 0.4f, y + h * 1.4f), new Vector3(-x - h * 0.4f, y + h * 1.4f), edge, edge, true);
            for (int i = 0; i < steps; i++)
            {
                float from = 2f * i / steps - 1f, to = 2f * (i + 1) / steps - 1f; var c = HoloRamp(44f * (from + to) * 0.5f); c.a = 1f;
                scale.Quad(new Vector3(x * from, y - h, -0.004f), new Vector3(x * to, y - h, -0.004f), new Vector3(x * to, y + h, -0.004f), new Vector3(x * from, y + h, -0.004f), c, c, true);
            }
            scale.Quad(new Vector3(-h * 0.2f, y - h * 1.8f, -0.008f), new Vector3(h * 0.2f, y - h * 1.8f, -0.008f), new Vector3(h * 0.2f, y + h * 1.8f, -0.008f), new Vector3(-h * 0.2f, y + h * 1.8f, -0.008f), Color.white, Color.white, true);
            var kinds = new[] { ("TELEPORTER", HoloTeleporter, 0.62f), ("CHESTS", HoloChest, 0.48f), ("SHRINES", HoloShrine, 0.51f), ("DRONES", HoloDrone, 0.42f) }; float left = -1.0f * size;
            _holoKey.Clear();
            foreach (var (word, tint, wide) in kinds)
            {
                Vector3 dot = new Vector3(left + size * 0.03f, key); for (int k = 0; k < 16; k++) { float p = k * Mathf.PI / 8f, q = (k + 1) * Mathf.PI / 8f; scale.Triangle(dot, dot + new Vector3(Mathf.Cos(q), Mathf.Sin(q)) * size * 0.03f, dot + new Vector3(Mathf.Cos(p), Mathf.Sin(p)) * size * 0.03f, tint); }
                var t = Label(word, new Vector3(left + size * 0.08f, key), size * 0.74f, TextAlignmentOptions.Left); _holoKey.Add((t, word, tint)); left += wide * size;
            }
            var bar = new GameObject("Scale"); bar.transform.SetParent(_holoTexts, false); var mesh = scale.Build("SecondChanceHoloScale"); _holoOwned.Add(mesh);
            bar.AddComponent<MeshFilter>().sharedMesh = mesh; var r = bar.AddComponent<MeshRenderer>(); r.sharedMaterial = _holoSolid; r.shadowCastingMode = ShadowCastingMode.Off; r.sortingOrder = 11 + HoloOver;
            var def = SceneCatalog.mostRecentSceneDef;
            Label(def ? Language.GetString(def.nameToken).ToUpperInvariant() : "", new Vector3(0f, size * 1.41f), size * 1.3f, TextAlignmentOptions.Center);
            Label("BELOW", new Vector3(-x - h * 1.2f, y), size * 0.78f, TextAlignmentOptions.Right);
            Label("YOU", new Vector3(0f, y + h * 2.9f), size * 0.66f, TextAlignmentOptions.Center);
            Label("ABOVE", new Vector3(x + h * 1.2f, y), size * 0.78f, TextAlignmentOptions.Left);
            TextMeshPro Label(string text, Vector3 at, float points, TextAlignmentOptions align)
            {
                var go = new GameObject("Text " + text); go.transform.SetParent(_holoTexts, false);
                var t = go.AddComponent<TextMeshPro>(); var font = RoR2.UI.HGTextMeshProUGUI.defaultLanguageFont; if (font) t.font = font;
                t.text = text; t.fontSize = points; t.alignment = align; t.enableWordWrapping = false; t.color = Color.white; t.sortingOrder = 12 + HoloOver;
                t.rectTransform.pivot = new Vector2(align == TextAlignmentOptions.Left ? 0f : align == TextAlignmentOptions.Right ? 1f : 0.5f, 0.5f); t.rectTransform.sizeDelta = new Vector2(size * 2f, size * 0.3f); t.rectTransform.localPosition = at;
                if (!_holoTextGlow) { _holoTextGlow = new Material(t.fontSharedMaterial); _holoTextGlow.SetColor("_FaceColor", new Color(0.55f, 0.95f, 1f, 1f)); _holoOwned.Add(_holoTextGlow); }
                t.fontSharedMaterial = _holoTextGlow; return t;
            }
        }

        // The table: a honeycomb of light inside a hexagon, with a post on every corner.
        private static Mesh TableMesh(float size)
        {
            var m = new HoloMesh(); float cell = size / 9f; Color faint = HoloCyan; faint.a = 0.22f;
            Vector3 Corner(int i, float r) => new Vector3(Mathf.Cos(i * 60f * Mathf.Deg2Rad), 0f, Mathf.Sin(i * 60f * Mathf.Deg2Rad)) * r;
            float Out(Vector3 p) => Mathf.Max(Mathf.Abs(p.z) / 0.8660254f, Mathf.Abs(p.x) + Mathf.Abs(p.z) / 1.7320508f) / size;
            for (int q = -9; q <= 9; q++)
                for (int r = -9; r <= 9; r++)
                {
                    var c = new Vector3(cell * 1.5f * q, 0f, cell * 1.7320508f * (r + q * 0.5f));
                    for (int e = 0; e < 3; e++)
                    {
                        var a = c + Corner(e, cell); var b = c + Corner(e + 1, cell); float o = Mathf.Max(Out(a), Out(b)); if (o > 0.99f) continue;
                        Color k = faint; k.a = Mathf.Lerp(0.04f, 0.20f, o * o); m.Line(a, b, Vector3.up, size * 0.007f, k, k);
                    }
                }
            for (int i = 0; i < 6; i++)
            {
                Vector3 a = Corner(i, size), b = Corner(i + 1, size), a2 = Corner(i, size * 1.055f), b2 = Corner(i + 1, size * 1.055f);
                m.Line(a, b, Vector3.up, size * 0.026f, HoloCyan, HoloCyan); m.Line(a, b, Vector3.up, size * 0.008f, new Color(1f, 1f, 1f, 0.7f), new Color(1f, 1f, 1f, 0.7f));
                Color outer = HoloCyan; outer.a = 0.4f; m.Line(Vector3.Lerp(a2, b2, 0.12f), Vector3.Lerp(a2, b2, 0.88f), Vector3.up, size * 0.012f, outer, outer);
                Color v = HoloViolet; v.a = 0.45f; Vector3 drop = Vector3.down * size * 0.03f; m.Line(a + drop, b + drop, Vector3.Cross(b - a, Vector3.up), size * 0.05f, v, v);
                Color gone = HoloCyan; gone.a = 0f; Vector3 top = a + Vector3.up * size * 0.13f;
                m.Line(a, top, Vector3.forward, size * 0.022f, HoloCyan, gone); m.Line(a, top, Vector3.right, size * 0.022f, HoloCyan, gone);
                m.Ring(a, size * 0.010f, size * 0.034f, 12, HoloWhite);
            }
            return m.Build("SecondChanceHoloTable");
        }

        private sealed class HoloMesh
        {
            private readonly List<Vector3> at = new List<Vector3>(); private readonly List<Vector2> uv = new List<Vector2>(); private readonly List<Color> tint = new List<Color>(); private readonly List<int> index = new List<int>();
            private int Add(Vector3 p, float u, float v, Color c) { at.Add(p); uv.Add(new Vector2(u, v)); tint.Add(c); return at.Count - 1; }
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color low, Color high, bool full, bool soft = false)
            { int i = Add(a, 0f, 0f, low); Add(b, 1f, 0f, low); Add(c, 1f, 1f, high); Add(d, 0f, 1f, high); index.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 }); }
            // A soft line of light in the plane whose normal is given.
            public void Line(Vector3 a, Vector3 b, Vector3 normal, float width, Color ca, Color cb)
            { Vector3 s = Vector3.Cross(normal, b - a).normalized * width * 0.5f; Quad(a - s, a + s, b + s, b - s, ca, cb, true); }
            public void Ring(Vector3 middle, float radius, float width, int steps, Color c)
            { for (int i = 0; i < steps; i++) { float a = i * Mathf.PI * 2f / steps, b = (i + 1) * Mathf.PI * 2f / steps; Vector3 p = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), q = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)); float lo = Mathf.Max(0f, radius - width * 0.5f), hi = radius + width * 0.5f; Quad(middle + p * lo, middle + p * hi, middle + q * hi, middle + q * lo, c, c, true); } }
            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color k) { int i = Add(a, 0.5f, 0.5f, k); Add(b, 0.5f, 0.5f, k); Add(c, 0.5f, 0.5f, k); index.Add(i); index.Add(i + 1); index.Add(i + 2); }
            public Mesh Build(string name) { var m = new Mesh { name = name }; m.SetVertices(at); m.SetUVs(0, uv); var light = new List<Color>(tint.Count); foreach (var c in tint) light.Add(c.linear); /* not converted by themselves */ m.SetColors(light); m.SetTriangles(index, 0); m.RecalculateBounds(); return m; }
        }
    }
}
