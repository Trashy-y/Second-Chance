using System.Collections.Generic;
using RoR2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace SecondChance
{
    // The minimap as a floating 3D model (v0.7.225): a round piece of
    // the stage around the survivor, seen in perspective, with nothing behind it.
    // It is the exact map model.
    public sealed partial class SecondChancePlugin
    {
        private BepInEx.Configuration.ConfigEntry<bool> _floatingMap;
        private const float BlockPitch = 50f, BlockFov = 30f, BlockFill = 0.97f, BlockUp = 0.3f, BlockDeep = 0.46f, BlockSpare = 24f;
        private const int BlockSteps = 72;
        // How much ground the model shows: metres from the survivor to its edge.
        private BepInEx.Configuration.ConfigEntry<float> _blockSlice;
        // The round model covers as much ground as a square one of the set reach did.
        private float BlockReach => _minimapExpanded ? 216f : (_blockSlice != null ? _blockSlice.Value : 120f) * 1.125f;
        private bool _blockOn, _blockHooked;
        private float _blockHalf, _blockFront, _blockWantFront, _blockDown, _blockWantDown, _blockNextProbe;
        private Vector3 _blockAt, _blockFoot; // the survivor, on the model and in the stage
        private readonly float[] _blockTop = new float[BlockSteps + 1];
        private Material _blockClear;
        private RawImage _blockBeamMask;

        private void BindFloatingMapConfig()
        {
            _floatingMap = Config.Bind("Minimap", "FloatingModel", true, "Show the minimap as a floating 3D model of the ground around you. Off: the round map.");
            _holoLook = Config.Bind("Minimap", "HologramLook", true, "Draw the floating minimap as a hologram: a glowing edge, fine height lines (one every 10m) and a projector beam under it.");
            _blockSlice = Config.Bind("Minimap", "SliceMetres", 120f, new BepInEx.Configuration.ConfigDescription("How far the small floating minimap reaches around you, in metres.", new BepInEx.Configuration.AcceptableValueRange<float>(50f, 180f)));
            _blockSlice.SettingChanged += (_, __) => { _minimapSceneVersion++; _modelNextScan = 0f; };
        }
        // ---- The hologram look (v0.7.234) ----
        private BepInEx.Configuration.ConfigEntry<bool> _holoLook;
        private bool HoloLook => _blockOn && _holoLook != null && _holoLook.Value;
        public const float HeightLineEvery = 10f, HeightLineLift = 0.3f;
        private Material _heightLineMaterial;
        private MinimapHoloBeam _blockBeam;
        private bool _holoLookShown;
        private Material _blockGlass;
        // Ground this far over the survivor turns to glass step by step.
        private static readonly float[] BlockGlassAt = { 13f, 15.5f, 18f, 20.5f, 23f };
        private const float GlassKeep = 0.6f;
        // Higher hills are left open like a floor plan: a sheet of far-off
        // hilltop hid the ground you can walk on (v0.7.252).
        private const float BlockCeiling = 26f;

        // Where a triangle crosses each full 10m of height: glowing lines that
        // stay on the ground as you walk, one pixel wide at any slope.
        private static void HeightLines(List<float> v, int o, List<Vector3> main, List<Vector3> between)
        {
            // Not on cliffs: there the lines pile up into noise (v0.7.251).
            float ux = v[o + 3] - v[o], uy = v[o + 4] - v[o + 1], uz = v[o + 5] - v[o + 2], wx = v[o + 6] - v[o], wy = v[o + 7] - v[o + 1], wz = v[o + 8] - v[o + 2];
            float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx; if (ny * ny * 3f < nx * nx + nz * nz) return;
            float a = v[o + 1], b = v[o + 4], c = v[o + 7], low = Mathf.Min(a, Mathf.Min(b, c)), high = Mathf.Max(a, Mathf.Max(b, c));
            for (float at = Mathf.Ceil(low / HeightLineEvery) * HeightLineEvery; at < high; at += HeightLineEvery)
            {
                int n = 0; var lines = Mathf.RoundToInt(at / HeightLineEvery) % 2 == 0 ? main : between;
                for (int k = 0; k < 3 && n < 2; k++)
                {
                    int p = o + k * 3, q = o + (k + 1) % 3 * 3; if (v[p + 1] < at == v[q + 1] < at) continue;
                    float t = (at - v[p + 1]) / (v[q + 1] - v[p + 1]); n++;
                    lines.Add(new Vector3(v[p] + (v[q] - v[p]) * t, at + HeightLineLift, v[p + 2] + (v[q + 2] - v[p + 2]) * t));
                }
                if (n == 1) lines.RemoveAt(lines.Count - 1);
            }
        }
        // One draw for both kinds: every 20m bright, the 10m between fainter.
        private static readonly Color32 LineBright = new Color(0.6f, 1f, 1f, 0.42f), LineFaint = new Color(0.6f, 1f, 1f, 0.16f);
        private static readonly VertexAttributeDescriptor[] LineLayout = { new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3), new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4) };
        private void UploadLines(ModelMapPage page, LineVertex[] lines, int count)
        {
            if (count == 0) { if (page.LineRenderer) page.LineMesh.Clear(); return; }
            if (!page.LineRenderer)
            {
                if (!_heightLineMaterial)
                {
                    _heightLineMaterial = new Material(Shader.Find("Hidden/Internal-Colored")) { name = "SecondChanceHeightLines", hideFlags = HideFlags.DontUnloadUnusedAsset, color = Color.white };
                    _heightLineMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); _heightLineMaterial.SetInt("_DstBlend", (int)BlendMode.One); _heightLineMaterial.SetInt("_ZWrite", 0); _heightLineMaterial.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                }
                var go = new GameObject("Lines"); go.transform.SetParent(page.Object.transform, false);
                page.LineMesh = new Mesh { indexFormat = IndexFormat.UInt32 }; go.AddComponent<MeshFilter>().sharedMesh = page.LineMesh;
                page.LineRenderer = go.AddComponent<MeshRenderer>(); page.LineRenderer.sharedMaterial = _heightLineMaterial; page.LineRenderer.shadowCastingMode = ShadowCastingMode.Off; page.LineRenderer.receiveShadows = false;
            }
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices; var mesh = page.LineMesh; mesh.Clear();
            mesh.SetVertexBufferParams(count, LineLayout); mesh.SetVertexBufferData(lines, 0, 0, count, 0, quiet); mesh.SetIndexBufferParams(count, IndexFormat.UInt32); mesh.SetIndexBufferData(_modelIdentity, 0, 0, count, quiet);
            mesh.subMeshCount = 1; mesh.SetSubMesh(0, new SubMeshDescriptor(0, count, MeshTopology.Lines), quiet); var around = page.Mesh.bounds; around.Expand(HeightLineLift * 2f + 1f); mesh.bounds = around;
        }
        // The beam below, on the HUD: the map is not drawn again for it.
        private void UpdateHoloLook(Camera cam)
        {
            bool on = HoloLook;
            if (on != _holoLookShown)
            {
                _holoLookShown = on; _minimapSceneVersion++;
                foreach (var page in _modelPages.Values) if (page.LineRenderer) page.LineRenderer.enabled = on && page.Renderer.enabled;
                if (!on) _minimapRawImage.color = new Color(1f, 1f, 1f, _minimapOpacity != null ? _minimapOpacity.Value : 0.9f);
            }
            if (on && !_blockBeam && _blockBeamMask)
            {
                var beam = new GameObject("SecondChanceHoloBeam", typeof(RectTransform), typeof(MinimapHoloBeam)); var rect = beam.GetComponent<RectTransform>(); rect.SetParent(_minimapRawImage.transform.parent, false); rect.SetAsFirstSibling();
                rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = new Vector2(4f, 4f); rect.offsetMax = new Vector2(-4f, -4f);
                _blockBeam = beam.GetComponent<MinimapHoloBeam>(); _blockBeam.raycastTarget = false;
            }
            if (!_blockBeam) return;
            if (_blockBeam.enabled != on) _blockBeam.enabled = on;
            if (!on) return;
            _minimapRawImage.color = new Color(1f, 1f, 1f, _minimapOpacity != null ? _minimapOpacity.Value : 0.9f);
            _blockBeam.canvasRenderer.SetAlpha(0.94f + 0.06f * Mathf.PerlinNoise(Time.unscaledTime * 6f, 3f)); // not its colour: that made its whole mesh anew each frame
            var size = _minimapRawImage.rectTransform.rect.size;
            _blockBeam.Aim(i =>
            {
                float a = i * Mathf.PI * 2f / MinimapHoloBeam.Points; Vector3 v = cam.WorldToViewportPoint(_blockAt + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * _blockHalf);
                return new Vector2((v.x - 0.5f) * size.x, (v.y - 0.5f) * size.y);
            });
        }

        private bool FloatingWanted => _floatingMap != null && _floatingMap.Value && _modelMapShown && ModelMapActive && !(_minimapFlatView != null && _minimapFlatView.Value);
        private Vector3 OnModel(Vector3 world) => _minimapPointsHolder.transform.TransformPoint(ScaleWorldPoint(world));
        private bool PageInBlock(int px, int pz)
        {
            float reach = _blockHalf / MinimapWorldScale + BlockSpare, x = px * ModelMap.PageSize - _blockFoot.x, z = pz * ModelMap.PageSize - _blockFoot.z;
            float dx = Mathf.Max(0f, Mathf.Max(x, -x - ModelMap.PageSize)), dz = Mathf.Max(0f, Mathf.Max(z, -z - ModelMap.PageSize)); return dx * dx + dz * dz < reach * reach;
        }
        private bool InBlock(Vector3 world)
        {
            Vector3 p = OnModel(world) - _blockAt;
            return p.x * p.x + p.z * p.z < _blockHalf * _blockHalf * 0.95f && p.y > -_blockDown;
        }

        // Every LateUpdate before anything is projected.
        private float _blockNear; private System.Threading.Tasks.Task<float> _sight; private ModelMap _sightSource, _sightMap; private double _blockProbeWorst; // the last for the auto-check
        private void UpdateFloatingMap(CharacterBody body)
        {
            bool on = FloatingWanted;
            if (on != _blockOn)
            {
                _blockOn = on; _blockWantDown = _blockDown = _blockFront = _blockWantFront = 0f; _blockNextProbe = 0f; _modelNextScan = 0f; _minimapSceneVersion++; foreach (var page in _modelPages.Values) page.AppliedY = float.NaN;
                _minimapCamera.ResetProjectionMatrix(); _minimapCamera.ResetCullingMatrix();
                _minimapCamera.orthographic = !on; _minimapCamera.backgroundColor = on ? Color.clear : new Color(0.045f, 0.05f, 0.055f, 0.92f);
                if (!on) UpdateMinimapCameraView();
                var panel = _minimapPanelObject.GetComponent<RectTransform>(); panel.sizeDelta = MinimapPanelSize(_minimapExpanded); PositionMinimapAboveEquipment();
            }
            var frame = _minimapPanelObject.GetComponent<MinimapRadarFrame>(); if (frame.enabled == on) frame.enabled = !on;
            ((MinimapSweepImage)_minimapRawImage).SetWhole(on);
            _minimapInteractables.Block = on; MinimapRadarPulse.Soft = on;
            if (_blockBeamMask)
            {
                // The radar beam lights the model only, not the air around it.
                _blockBeamMask.texture = _minimapTexture; if (_blockBeamMask.enabled != on) { _blockBeamMask.enabled = on; _blockBeamMask.GetComponent<Mask>().enabled = on; }
            }
            if (!on) { _minimapHudArrow.anchoredPosition = Vector2.zero; UpdateHoloLook(_minimapCamera); return; }

            _blockFoot = body.footPosition; _blockAt = OnModel(_blockFoot);
            float half = _blockHalf = BlockReach * MinimapWorldScale, metres = BlockReach;
            // The rays here, the model on a worker: it took up to 1.9 ms of a
            // frame on Sundered Grove (v0.7.290). Just switched on, all at once.
            bool whole = _blockFront <= 0f; if (whole) _sight = null;
            long probeBegan = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_sight == null && (whole || Time.time >= _blockNextProbe))
            {
                _blockNextProbe = Time.time + 0.25f;
                // High ground in front would hide the survivor: the front face
                // is cut that much nearer, never closer than a few metres.
                float near = half, slope = Mathf.Tan(BlockPitch * Mathf.Deg2Rad);
                for (int i = 0; i < 28 && near == half; i++)
                {
                    float d = half * (0.06f + 0.94f * i / 27f); if (d * slope > BlockCeiling * MapElevation.VerticalScale) break; // what stands higher is not drawn
                    for (int side = -1; side <= 1; side++) if (BlockGround(_blockFoot.x + side * 5f, _blockFoot.z - d / MinimapWorldScale) > d * slope) { near = Mathf.Max(half * 0.09f, d - half * 0.03f); break; }
                }
                _blockNear = near;
                // The same for ground standing over lower ground, which the
                // rays above pass by: the model itself is asked.
                Vector3 eye = _minimapCamera.transform.position - _blockAt, foot = _blockFoot; float climb = eye.z < -0.01f ? Mathf.Max(0.2f, -eye.y / eye.z) : slope;
                float cut = _minimapModelCutAbove != null ? _minimapModelCutAbove.Value : 12f, top = _modelTop, scale = MinimapWorldScale;
                if (_sightSource != _modelMap) { _sightSource = _modelMap; _sightMap = _modelMap.Worker(); }
                var map = _sightMap;
                float Look()
                {
                    float found = float.PositiveInfinity;
                    for (int side = -1; side <= 1; side++)
                    {
                        float at = map.SightBlocked(foot.x + side * 4f, foot.y + 1f, foot.z - (side == 0 ? 0f : 2f), climb * scale / MapElevation.VerticalScale, metres, cut - 1f, top);
                        if (at * climb * scale < BlockCeiling * MapElevation.VerticalScale) found = Mathf.Min(found, Mathf.Max(half * 0.09f, at * scale - half * 0.03f));
                    }
                    return found;
                }
                if (whole) _sight = System.Threading.Tasks.Task.FromResult(Look());
                else { float found = float.PositiveInfinity; _sight = System.Threading.Tasks.Task.Run(() => { WholeStageModel.Quietly(() => found = Look()); return found; }); }
            }
            if (_sight != null && _sight.IsCompleted)
            {
                float near = _sight.IsFaulted ? _blockNear : Mathf.Min(_blockNear, _sight.Result); _sight = null;
                if (near == half || Mathf.Abs(near - _blockWantFront) > half * 0.05f) _blockWantFront = near;
            }
            double probeMs = (System.Diagnostics.Stopwatch.GetTimestamp() - probeBegan) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; if (!whole && probeMs > _blockProbeWorst) _blockProbeWorst = probeMs;
            // Always the same size: deeper ground fades out instead (v0.7.251).
            float down = _blockDown = half * BlockDeep;

            float front = _blockFront <= 0f ? _blockWantFront : Mathf.Lerp(_blockFront, _blockWantFront, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 6f));
            if (Mathf.Abs(front - _blockWantFront) < half * 0.002f) front = _blockWantFront;
            if (front != _blockFront) { _blockFront = front; _minimapSceneVersion++; }

            // Just far enough away for the whole block to fit the picture.
            Quaternion look = Quaternion.Euler(BlockPitch, 0f, 0f), back = Quaternion.Inverse(look);
            Vector3 aim = Vector3.down * half * (HoloLook ? 0.16f : 0.02f); float tan = Mathf.Tan(BlockFov * 0.5f * Mathf.Deg2Rad) * BlockFill, away = 0f;
            for (int i = 0; i < 24; i++)
            {
                float turn = i * Mathf.PI / 12f; var at = new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn)); at.y = at.z > 0f ? BlockUp * at.z : 0.12f * at.z; // room for hills behind
                Vector3 q = back * (at * half - aim); away = Mathf.Max(away, Mathf.Max(Mathf.Abs(q.x), Mathf.Abs(q.y)) / tan - q.z);
            }
            var cam = _minimapCamera; cam.orthographic = false; cam.fieldOfView = BlockFov; cam.aspect = 1f;
            cam.transform.SetPositionAndRotation(_blockAt + aim - look * Vector3.forward * away, look);
            cam.ResetProjectionMatrix(); cam.cullingMatrix = cam.projectionMatrix * cam.worldToCameraMatrix;
            cam.projectionMatrix = cam.CalculateObliqueMatrix(BlockPlane(cam, half));
            Vector3 v = cam.WorldToViewportPoint(_blockAt); var size = _minimapRawImage.rectTransform.rect.size;
            _minimapHudArrow.anchoredPosition = new Vector2((v.x - 0.5f) * size.x, (v.y - 0.5f) * size.y);
            UpdateHoloLook(cam);
            if (!_blockHooked) { _blockHooked = true; Camera.onPostRender += FinishBlock; }
        }

        // The upright plane this far in front of the survivor, for a camera's near side.
        private Vector4 BlockPlane(Camera cam, float front)
        {
            Vector3 normal = cam.worldToCameraMatrix.MultiplyVector(Vector3.forward).normalized, on = cam.worldToCameraMatrix.MultiplyPoint(_blockAt + Vector3.back * front);
            return new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, on));
        }
        // Height of the drawn ground at a spot, on the model, from the survivor's
        // feet; far down where there is none. Roofs the map cuts away are passed.
        private float BlockGround(float x, float z)
        {
            float cut = _blockFoot.y + (_minimapModelCutAbove != null ? _minimapModelCutAbove.Value : 12f), top = _blockFoot.y + ModelFlattenAbove, y = _blockFoot.y + 300f, found = float.NaN;
            float bottom = _blockFoot.y - _blockHalf * 1.2f / MapElevation.VerticalScale;
            for (int i = 0; i < 6 && y > bottom; i++)
            {
                if (!Physics.Raycast(new Vector3(x, y, z), Vector3.down, out var hit, y - bottom, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) break;
                found = hit.point.y; y = found - 0.5f; if (found <= cut) break;
            }
            return float.IsNaN(found) ? float.NaN : (Mathf.Min(found, top) - _blockFoot.y) * MapElevation.VerticalScale;
        }

        // After the ground is drawn: the front face, then what is in the block.
        private void FinishBlock(Camera cam)
        {
            if (!cam || !_blockOn || cam != _minimapCamera && cam != _portCamera || _mapWithout == "all") return;
            long began = System.Diagnostics.Stopwatch.GetTimestamp(); DrawBlock(cam); long took = System.Diagnostics.Stopwatch.GetTimestamp() - began; _mapCpuDraw += took; _mapCpuPart[10] += took;
        }
        internal long _mapCpuDraw, _mapCpuLate; // ticks spent, read by the frame check
        internal static readonly string[] MapCpuNames = { "block", "big map", "icons", "window", "big map picture", "big map icons", "camera", "pages", "upload", "cuts", "draw" };
        internal readonly long[] _mapCpuPart = new long[MapCpuNames.Length];
        private void Lap(int part, ref long since) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); _mapCpuPart[part] += now - since; since = now; }
        // Ground along the front edge, probed again only after the survivor has
        // moved a little: the probes were most of the map's cost (v0.7.245).
        private const float BlockTopStep = 0.4f; private readonly float[] _blockTopSaved = new float[BlockSteps + 1];
        private Vector3 _blockTopFoot; private float _blockTopHalf, _blockTopUntil;
        private static Vector2 RimAt(int i) { float a = (2f * i / BlockSteps - 1f) * 1.45f; return new Vector2(Mathf.Sin(a), -Mathf.Cos(a)); }
        private void ProbeBlockTop(float h, float metres)
        {
            if (_blockTopHalf != h || Time.time >= _blockTopUntil || Mathf.Max(Mathf.Abs(_blockFoot.x - _blockTopFoot.x), Mathf.Max(Mathf.Abs(_blockFoot.y - _blockTopFoot.y), Mathf.Abs(_blockFoot.z - _blockTopFoot.z))) > BlockTopStep)
            {
                _blockTopHalf = h; _blockTopFoot = _blockFoot; _blockTopUntil = Time.time + 1f;
                for (int i = 0; i <= BlockSteps; i++) { Vector2 at = RimAt(i) * metres * 0.997f; float g = BlockGround(_blockFoot.x + at.x, _blockFoot.z + at.y); _blockTopSaved[i] = g > BlockCeiling * MapElevation.VerticalScale ? float.NaN : g; }
            }
            float rise = (_blockTopFoot.y - _blockFoot.y) * MapElevation.VerticalScale;
            for (int i = 0; i <= BlockSteps; i++) _blockTop[i] = _blockTopSaved[i] + rise;
        }
        // The round cut (v0.7.251). There is no shader here that cuts at a
        // distance from the survivor, but upright walls of light and the depth
        // of the drawn ground tell the same: ground before the wall a ray enters
        // by, or behind the one it leaves by, is outside that wall's circle.
        private Mesh _rimGlow, _rimCut;
        private Material _rimMark, _rimKillNear, _rimGlowNear, _rimGlowFar, _rimSkirt, _blockDeepFade;
        private static readonly (float At, float Light)[] RimRings = { (0.86f, 0.012f), (0.90f, 0.02f), (0.94f, 0.04f), (0.965f, 0.08f), (0.982f, 0.30f) };
        private static Mesh RimMesh(string name, Vector3 eye, (float At, float Light)[] rings, Color tint)
        {
            const int steps = 96; var at = new List<Vector3>(); var colours = new List<Color>(); var enter = new List<int>(); var leave = new List<int>();
            foreach (var ring in rings)
            {
                int n = at.Count; Color k = tint * ring.Light; k.a = tint.a;
                for (int i = 0; i <= steps; i++) { float a = i * Mathf.PI * 2f / steps; var way = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * ring.At; at.Add(way + Vector3.down * 4f); at.Add(way + Vector3.up * 8f); colours.Add(k); colours.Add(k); }
                for (int i = 0; i < steps; i++)
                {
                    float a = (i + 0.5f) * Mathf.PI * 2f / steps; var way = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)); int p = n + i * 2;
                    (Vector3.Dot(way, eye - way * ring.At) > 0f ? enter : leave).AddRange(new[] { p, p + 1, p + 3, p, p + 3, p + 2 });
                }
            }
            var m = new Mesh { name = name, subMeshCount = 2 }; m.SetVertices(at); m.SetColors(colours); m.SetTriangles(enter, 0); m.SetTriangles(leave, 1); return m;
        }
        private void MakeRim(Camera cam)
        {
            Material Make(string name, BlendMode from, BlendMode to, CompareFunction test)
            {
                var m = new Material(Shader.Find("Hidden/Internal-Colored")) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
                m.SetInt("_SrcBlend", (int)from); m.SetInt("_DstBlend", (int)to); m.SetInt("_Cull", (int)CullMode.Off); m.SetInt("_ZWrite", 0); m.SetInt("_ZTest", (int)test); return m;
            }
            _blockClear = Make("SecondChanceBlockClear", BlendMode.Zero, BlendMode.SrcColor, CompareFunction.Always);
            _rimMark = Make("SecondChanceRimMark", BlendMode.One, BlendMode.One, CompareFunction.Greater);
            _rimKillNear = Make("SecondChanceRimKill", BlendMode.Zero, BlendMode.SrcColor, CompareFunction.Greater);
            _rimGlowNear = _rimMark; _rimGlowFar = Make("SecondChanceRimGlow", BlendMode.One, BlendMode.One, CompareFunction.Less);
            _rimSkirt = Make("SecondChanceRimSkirt", BlendMode.One, BlendMode.Zero, CompareFunction.LessEqual);
            _blockGlass = _rimKillNear; _blockDeepFade = Make("SecondChanceDeepFade", BlendMode.Zero, BlendMode.SrcColor, CompareFunction.Less);
            Vector3 eye = (_minimapCamera.transform.position - _blockAt) / _blockHalf; eye.y = 0f; // the same for every size
            _rimGlow = RimMesh("SecondChanceRimGlow", eye, RimRings, new Color(0.35f, 1f, 1.1f, 0f));
            _rimCut = RimMesh("SecondChanceRimCut", eye, new[] { (1f, 0f) }, new Color(0f, 0f, 0f, 1f));
        }
        internal string _mapWithout = ""; // the auto-check's "parts": layers left out of the picture
        private void DrawBlock(Camera cam)
        {
            if (!_rimCut) MakeRim(cam);
            float h = _blockHalf, metres = h / MinimapWorldScale; bool main = cam == _minimapCamera;
            // Nothing counts as drawn until it proves to be inside the circle.
            GL.PushMatrix(); GL.LoadOrtho(); _blockClear.SetPass(0); GL.Begin(GL.QUADS); GL.Color(new Color(1f, 1f, 1f, 0f));
            GL.Vertex3(0f, 0f, 0f); GL.Vertex3(0f, 1f, 0f); GL.Vertex3(1f, 1f, 0f); GL.Vertex3(1f, 0f, 0f); GL.End(); GL.PopMatrix();

            GL.PushMatrix(); GL.LoadProjectionMatrix(cam.projectionMatrix); GL.modelview = cam.worldToCameraMatrix;
            var place = Matrix4x4.TRS(_blockAt, Quaternion.identity, Vector3.one * h);
            _rimMark.SetPass(0); Graphics.DrawMeshNow(_rimCut, place, 1);
            void Level(float y, float keep) { GL.Color(new Color(1f, 1f, 1f, keep)); float w = h * 5f; GL.Vertex(_blockAt + new Vector3(-w, y, -w)); GL.Vertex(_blockAt + new Vector3(-w, y, w)); GL.Vertex(_blockAt + new Vector3(w, y, w)); GL.Vertex(_blockAt + new Vector3(w, y, -w)); }
            if (HoloLook)
            {
                if (main && !_mapWithout.Contains("glow")) { _rimGlowNear.SetPass(0); Graphics.DrawMeshNow(_rimGlow, place, 0); _rimGlowFar.SetPass(0); Graphics.DrawMeshNow(_rimGlow, place, 1); }
                if (!_mapWithout.Contains("glass")) { _blockGlass.SetPass(0); GL.Begin(GL.QUADS); foreach (float over in BlockGlassAt) Level(over * MapElevation.VerticalScale, GlassKeep); GL.End(); }
            }
            if (!_mapWithout.Contains("deep")) { _blockDeepFade.SetPass(0); GL.Begin(GL.QUADS); for (int i = 0; i < 6; i++) Level(-h * Mathf.Lerp(BlockDeep * 0.5f, BlockDeep, i / 5f), i == 5 ? 0f : 0.72f); GL.End(); }
            _rimKillNear.SetPass(0); var gone = _rimCutNear ? _rimCutNear : _rimCutNear = RimMesh("SecondChanceRimGone", (_minimapCamera.transform.position - _blockAt) / h - Vector3.up * (_minimapCamera.transform.position - _blockAt).y / h, new[] { (1f, 1f) }, new Color(1f, 1f, 1f, 0f));
            Graphics.DrawMeshNow(gone, place, 0);
            if (main && !_mapWithout.Contains("skirt")) DrawRimSkirt(h, metres);
            GL.PopMatrix();
        }
        private Mesh _rimCutNear;
        // Under the front edge the ground ends in a thin lip of light; what
        // would show through below it is the underside of the model.
        private void DrawRimSkirt(float h, float metres)
        {
            ProbeBlockTop(h, metres);
            // Slits narrower than a few metres are closed: they are cracks between rocks.
            for (int i = 1; i < BlockSteps; i++)
            {
                float left = float.NegativeInfinity, right = float.NegativeInfinity;
                for (int k = 1; k <= 3; k++) { if (i - k >= 0 && _blockTop[i - k] > left) left = _blockTop[i - k]; if (i + k <= BlockSteps && _blockTop[i + k] > right) right = _blockTop[i + k]; }
                float rim = Mathf.Min(left, right); if (!float.IsNegativeInfinity(rim) && !(_blockTop[i] >= rim - h * 0.15f)) _blockTop[i] = rim;
            }
            float level = float.IsNaN(_modelColourY) ? 0f : _blockFoot.y - _modelColourY, deep = -h * BlockDeep;
            // As see-through as the ground above it.
            float Solid(float y) { float s = 1f; foreach (float over in BlockGlassAt) if (y > over * MapElevation.VerticalScale) s *= GlassKeep; return s * Mathf.InverseLerp(deep, deep * 0.5f, y); }
            Color Tint(float y, float light, float solid) { var c = MapElevation.Ramp(y / MapElevation.VerticalScale + level); var k = new Color(c.R * light, c.G * light, c.B * light).linear; k.a = solid * Solid(y); return k; }
            _rimSkirt.SetPass(0); GL.Begin(GL.QUADS); float lip = h * 0.012f, skirt = h * 0.11f; var none = new Color(0f, 0f, 0f, 0f); var glow = new Color(0.10f, 0.42f, 0.46f, 0f);
            for (int i = 0; i < BlockSteps; i++)
            {
                float a = _blockTop[i], b = _blockTop[i + 1]; if (float.IsNaN(a) || float.IsNaN(b) || Mathf.Max(a, b) <= deep) continue;
                Vector2 p = RimAt(i) * h * 0.999f, q = RimAt(i + 1) * h * 0.999f;
                void Band(float from, float to, Color ca, Color cb, Color da, Color db)
                { GL.Color(da); GL.Vertex(_blockAt + new Vector3(p.x, a - to, p.y)); GL.Color(ca); GL.Vertex(_blockAt + new Vector3(p.x, a - from, p.y)); GL.Color(cb); GL.Vertex(_blockAt + new Vector3(q.x, b - from, q.y)); GL.Color(db); GL.Vertex(_blockAt + new Vector3(q.x, b - to, q.y)); }
                Color ta = Tint(a, 0.6f, 0.9f), tb = Tint(b, 0.6f, 0.9f), la = Tint(a, 0.15f, 0f), lb = Tint(b, 0.15f, 0f);
                Band(0f, lip, Tint(a, 1f, 1f) + glow, Tint(b, 1f, 1f) + glow, Tint(a, 1f, 1f) + glow, Tint(b, 1f, 1f) + glow);
                Band(lip, skirt, ta, tb, la, lb); Band(skirt, h * 3f, none, none, none, none);
            }
            GL.End();
        }
    }
}
