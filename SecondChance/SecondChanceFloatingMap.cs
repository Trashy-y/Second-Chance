using System.Collections.Generic;
using RoR2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace SecondChance
{
    // The minimap as a floating 3D model (v0.7.225): a block cut out of the
    // stage around the survivor, seen in perspective, with nothing behind it.
    // It is the exact map model. The camera's near plane is the block's front
    // face; the other faces are all exits for a camera in front of the middle,
    // so a pixel belongs to the block when its ground lies before the exit.
    public sealed partial class SecondChancePlugin
    {
        private BepInEx.Configuration.ConfigEntry<bool> _floatingMap;
        private const float BlockPitch = 50f, BlockFov = 30f, BlockFill = 0.97f, BlockUp = 0.4f, BlockSpare = 24f;
        private const int BlockSteps = 72;
        // How much ground the model shows: metres from the survivor to its edge.
        private BepInEx.Configuration.ConfigEntry<float> _blockSlice;
        private float BlockReach => _minimapExpanded ? 192f : _blockSlice != null ? _blockSlice.Value : 120f;
        private bool _blockOn, _blockHooked;
        private float _blockHalf, _blockFront, _blockWantFront, _blockDown, _blockWantDown, _blockNextProbe;
        private Vector3 _blockAt, _blockFoot; // the survivor, on the model and in the stage
        private readonly float[] _blockTop = new float[BlockSteps + 1];
        private Material _blockClear, _blockFace, _blockMark;
        private RawImage _blockBeamMask;

        private void BindFloatingMapConfig()
        {
            _floatingMap = Config.Bind("Minimap", "FloatingModel", true, "Show the minimap as a floating 3D model of the ground around you. Off: the round map.");
            _holoLook = Config.Bind("Minimap", "HologramLook", true, "Draw the floating minimap as a hologram: glowing height lines (one every 10m), scan lines, a light sweep and a projector beam under it.");
            _blockSlice = Config.Bind("Minimap", "SliceMetres", 120f, new BepInEx.Configuration.ConfigDescription("How far the small floating minimap reaches around you, in metres.", new BepInEx.Configuration.AcceptableValueRange<float>(50f, 180f)));
            _blockSlice.SettingChanged += (_, __) => { _minimapSceneVersion++; _modelNextScan = 0f; };
        }
        // ---- The hologram look (v0.7.234) ----
        private BepInEx.Configuration.ConfigEntry<bool> _holoLook;
        private bool HoloLook => _blockOn && _holoLook != null && _holoLook.Value;
        public const float HeightLineEvery = 10f, HeightLineLift = 0.3f;
        private Material _heightLineMaterial, _blockFade;
        private MinimapHoloBeam _blockBeam; private RawImage _blockScan, _blockSweep;
        private bool _holoLookShown;
        private Material _blockGlass;
        private static readonly float[] BlockGlassAt = { 15f, 25f, 35f };

        // Where a triangle crosses each full 10m of height: glowing lines that
        // stay on the ground as you walk, one pixel wide at any slope.
        private static void HeightLines(List<float> v, int o, List<Vector3> main, List<Vector3> between)
        {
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
        private static readonly Color LineBright = new Color(0.6f, 1f, 1f, 0.75f), LineFaint = new Color(0.6f, 1f, 1f, 0.32f);
        private readonly List<Color> _lineTint = new List<Color>();
        private void UploadLines(ModelMapPage page, List<Vector3> lines, List<Vector3> between)
        {
            int main = lines.Count; lines.AddRange(between);
            if (lines.Count == 0) return;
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
            if (_modelIdentity.Length < lines.Count) { _modelIdentity = new int[Mathf.Max(lines.Count, _modelIdentity.Length * 2)]; for (int i = 0; i < _modelIdentity.Length; i++) _modelIdentity[i] = i; }
            _lineTint.Clear(); for (int i = 0; i < lines.Count; i++) _lineTint.Add(i < main ? LineBright : LineFaint);
            page.LineMesh.SetVertices(lines); page.LineMesh.SetColors(_lineTint); page.LineMesh.SetIndices(_modelIdentity, 0, lines.Count, MeshTopology.Lines, 0, true);
        }
        private RawImage HoloSheet(string name, Texture2D texture)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(RawImage)); var rect = go.GetComponent<RectTransform>(); rect.SetParent(_blockBeamMask.transform, false);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<RawImage>(); image.raycastTarget = false; image.texture = texture; return image;
        }
        // Scan lines, a slow sweep of light, the beam below and a faint
        // flicker: all on the HUD, so the map itself is not drawn again for them.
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
                var scan = new Texture2D(1, 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear }; for (int i = 0; i < 4; i++) scan.SetPixel(0, i, new Color(0f, 0.08f, 0.12f, i < 2 ? 0f : 0.3f)); scan.Apply();
                var sweep = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp }; for (int i = 0; i < 64; i++) { float t = i / 63f; sweep.SetPixel(0, i, new Color(0.6f, 1f, 1f, i == 0 || i == 63 ? 0f : 0.26f * Mathf.Sin(t * Mathf.PI) * Mathf.Sin(t * Mathf.PI))); } sweep.Apply();
                _blockScan = HoloSheet("SecondChanceHoloScan", scan); _blockSweep = HoloSheet("SecondChanceHoloSweep", sweep);
            }
            if (!_blockBeam) return;
            if (_blockBeam.enabled != on) { _blockBeam.enabled = on; _blockScan.enabled = on; _blockSweep.enabled = on; }
            if (!on) return;
            float time = Time.unscaledTime, light = 0.95f + 0.05f * Mathf.PerlinNoise(time * 9f, 3f), dip = Mathf.PerlinNoise(time * 0.9f, 7f) > 0.8f ? 0.82f + 0.18f * Mathf.PerlinNoise(time * 30f, 1f) : 1f;
            _minimapRawImage.color = new Color(0.9f, 1f, 1f, (_minimapOpacity != null ? _minimapOpacity.Value : 0.9f) * light * dip);
            _blockBeam.color = new Color(1f, 1f, 1f, light * dip);
            var size = _minimapRawImage.rectTransform.rect.size;
            // Above the dissolving front only: over it they drew a faint box.
            float foot = Mathf.Clamp(cam.WorldToViewportPoint(_blockAt + Vector3.back * _blockHalf).y - 0.05f, 0f, 0.8f), pass = Mathf.Min(1f, time / 5f % 1f * 1.6f);
            _blockScan.rectTransform.anchorMin = new Vector2(0f, foot); _blockScan.uvRect = new Rect(0f, time * 0.35f % 1f, 1f, size.y * (1f - foot) / 4f);
            _blockSweep.uvRect = new Rect(0f, -6f * Mathf.Lerp(foot, 1f, pass), 1f, 6f); _blockSweep.color = new Color(1f, 1f, 1f, Mathf.Sin(pass * Mathf.PI));
            Vector2 At(float x) { Vector3 v = cam.WorldToViewportPoint(_blockAt + new Vector3(x, 0f, -_blockHalf)); return new Vector2((v.x - 0.5f) * size.x, (v.y - 0.5f) * size.y); }
            _blockBeam.Aim(At(-_blockHalf), At(_blockHalf));
        }

        // A faint grid under the model, every 40m of the stage: over a drop it
        // shows where the model ends and how you move.
        private Material _blockGrid;
        private void BlockFloorGrid(float h, float floor, float metres)
        {
            if (!_blockGrid)
            {
                _blockGrid = new Material(Shader.Find("Hidden/Internal-Colored")) { name = "SecondChanceBlockGrid", hideFlags = HideFlags.DontUnloadUnusedAsset };
                _blockGrid.SetInt("_SrcBlend", (int)BlendMode.One); _blockGrid.SetInt("_DstBlend", (int)BlendMode.One); _blockGrid.SetInt("_Cull", (int)CullMode.Off); _blockGrid.SetInt("_ZWrite", 0); _blockGrid.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }
            void Line(float x0, float z0, float x1, float z1) { GL.Vertex(_blockAt + new Vector3(x0, floor, z0)); GL.Vertex(_blockAt + new Vector3(x1, floor, z1)); }
            _blockGrid.SetPass(0); GL.Begin(GL.LINES); GL.Color(new Color(0.04f, 0.18f, 0.23f, 0.28f));
            const float every = 40f; float k = h / metres;
            for (float at = Mathf.Ceil((_blockFoot.x - metres) / every) * every; at < _blockFoot.x + metres; at += every) { float x = (at - _blockFoot.x) * k; Line(x, -h, x, h); }
            for (float at = Mathf.Ceil((_blockFoot.z - metres) / every) * every; at < _blockFoot.z + metres; at += every) { float z = (at - _blockFoot.z) * k; Line(-h, z, h, z); }
            GL.Color(new Color(0.2f, 0.75f, 0.85f, 0.9f)); Line(-h, -h, h, -h); Line(h, -h, h, h); Line(h, h, -h, h); Line(-h, h, -h, -h);
            GL.End();
        }

        private bool FloatingWanted => _floatingMap != null && _floatingMap.Value && _modelMapShown && ModelMapActive && !(_minimapFlatView != null && _minimapFlatView.Value);
        private Vector3 OnModel(Vector3 world) => _minimapPointsHolder.transform.TransformPoint(ScaleWorldPoint(world));
        private bool PageInBlock(int px, int pz)
        {
            float reach = _blockHalf / MinimapWorldScale + BlockSpare, x = px * ModelMap.PageSize - _blockFoot.x, z = pz * ModelMap.PageSize - _blockFoot.z;
            return x < reach && z < reach && x + ModelMap.PageSize > -reach && z + ModelMap.PageSize > -reach;
        }
        private bool InBlock(Vector3 world)
        {
            Vector3 p = OnModel(world) - _blockAt;
            return Mathf.Abs(p.x) < _blockHalf && Mathf.Abs(p.z) < _blockHalf && p.y > -_blockDown;
        }

        // Every LateUpdate before anything is projected.
        private void UpdateFloatingMap(CharacterBody body)
        {
            bool on = FloatingWanted;
            if (on != _blockOn)
            {
                _blockOn = on; _blockWantDown = _blockDown = _blockFront = _blockWantFront = 0f; _blockNextProbe = 0f; _modelNextScan = 0f; _minimapSceneVersion++;
                _minimapCamera.ResetProjectionMatrix(); _minimapCamera.ResetCullingMatrix();
                _minimapCamera.orthographic = !on; _minimapCamera.backgroundColor = on ? Color.clear : new Color(0.045f, 0.05f, 0.055f, 0.92f);
                if (!on) UpdateMinimapCameraView();
                var panel = _minimapPanelObject.GetComponent<RectTransform>(); panel.sizeDelta = MinimapPanelSize(_minimapExpanded); PositionMinimapAboveEquipment();
            }
            var frame = _minimapPanelObject.GetComponent<MinimapRadarFrame>(); if (frame.enabled == on) frame.enabled = !on;
            ((MinimapSweepImage)_minimapRawImage).SetWhole(on);
            _minimapInteractables.Block = on;
            if (_blockBeamMask)
            {
                // The radar beam lights the model only, not the air around it.
                _blockBeamMask.texture = _minimapTexture; if (_blockBeamMask.enabled != on) { _blockBeamMask.enabled = on; _blockBeamMask.GetComponent<Mask>().enabled = on; }
            }
            if (!on) { _minimapHudArrow.anchoredPosition = Vector2.zero; UpdateHoloLook(_minimapCamera); return; }

            _blockFoot = body.footPosition; _blockAt = OnModel(_blockFoot);
            float half = _blockHalf = BlockReach * MinimapWorldScale, metres = BlockReach;
            // As deep as the ground in it goes, within reason.
            if (Time.time >= _blockNextProbe)
            {
                _blockNextProbe = Time.time + 0.25f; float low = 0f;
                for (int i = 0; i < 49; i++) { float g = BlockGround(_blockFoot.x + (i % 7 / 3f - 1f) * metres * 0.98f, _blockFoot.z + (i / 7 / 3f - 1f) * metres * 0.98f); if (g < low) low = g; } // over a void g is NaN, which Mathf.Min would keep: the block had no depth and lost flat floors
                float want = Mathf.Clamp(-low + half * 0.12f, half * 0.3f, half * 1.1f);
                if (Mathf.Abs(want - _blockWantDown) > half * 0.06f) _blockWantDown = want;
                // High ground in front would hide the survivor: the front face
                // is cut that much nearer, never closer than a few metres.
                float near = half, slope = Mathf.Tan(BlockPitch * Mathf.Deg2Rad);
                for (int i = 0; i < 28 && near == half; i++)
                {
                    float d = half * (0.06f + 0.94f * i / 27f);
                    for (int side = -1; side <= 1; side++) if (BlockGround(_blockFoot.x + side * 5f, _blockFoot.z - d / MinimapWorldScale) > d * slope) { near = Mathf.Max(half * 0.09f, d - half * 0.03f); break; }
                }
                // The same for ground standing over lower ground, which the
                // probes above pass by: the model itself is asked.
                Vector3 eye = _minimapCamera.transform.position - _blockAt; float climb = eye.z < -0.01f ? Mathf.Max(0.2f, -eye.y / eye.z) : slope;
                float cut = _minimapModelCutAbove != null ? _minimapModelCutAbove.Value : 12f;
                for (int side = -1; side <= 1; side++)
                    near = Mathf.Min(near, Mathf.Max(half * 0.09f, _modelMap.SightBlocked(_blockFoot.x + side * 4f, _blockFoot.y + 1f, _blockFoot.z - (side == 0 ? 0f : 2f), climb * MinimapWorldScale / MapElevation.VerticalScale, metres, cut - 1f, _modelTop) * MinimapWorldScale - half * 0.03f));
                // And the ground just in front of the arrow, on its own height.
                for (int side = -1; side <= 1; side += 2)
                {
                    const float ahead = 5f; float g = BlockGround(_blockFoot.x + side * 2f, _blockFoot.z - ahead) / MapElevation.VerticalScale; if (float.IsNaN(g) || Mathf.Abs(g) > 5f) continue;
                    near = Mathf.Min(near, Mathf.Max(half * 0.09f, (ahead + _modelMap.SightBlocked(_blockFoot.x + side * 2f, _blockFoot.y + g + 1f, _blockFoot.z - ahead, climb * MinimapWorldScale / MapElevation.VerticalScale, metres, cut - 1f - g, _modelTop)) * MinimapWorldScale - half * 0.03f));
                }
                if (near == half || Mathf.Abs(near - _blockWantFront) > half * 0.05f) _blockWantFront = near;
            }
            float down = _blockDown <= 0f ? _blockWantDown : Mathf.Lerp(_blockDown, _blockWantDown, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 3f));
            if (Mathf.Abs(down - _blockWantDown) < half * 0.002f) down = _blockWantDown;
            if (down != _blockDown) { _blockDown = down; _minimapSceneVersion++; }

            float front = _blockFront <= 0f ? _blockWantFront : Mathf.Lerp(_blockFront, _blockWantFront, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 6f));
            if (Mathf.Abs(front - _blockWantFront) < half * 0.002f) front = _blockWantFront;
            if (front != _blockFront) { _blockFront = front; _minimapSceneVersion++; }

            // Just far enough away for the whole block to fit the picture.
            Quaternion look = Quaternion.Euler(BlockPitch, 0f, 0f), back = Quaternion.Inverse(look);
            Vector3 aim = Vector3.up * ((half * BlockUp - down) * 0.5f - (HoloLook ? half * 0.2f : 0f)); float tan = Mathf.Tan(BlockFov * 0.5f * Mathf.Deg2Rad) * BlockFill, away = 0f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 q = back * (new Vector3((i & 1) == 0 ? -half : half, (i & 2) == 0 ? -down : half * BlockUp, (i & 4) == 0 ? -half : half) - aim);
                away = Mathf.Max(away, Mathf.Max(Mathf.Abs(q.x), Mathf.Abs(q.y)) / tan - q.z);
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
            if (!cam || !_blockOn || cam != _minimapCamera && cam != _portCamera) return;
            long began = System.Diagnostics.Stopwatch.GetTimestamp(); DrawBlock(cam); _mapCpuDraw += System.Diagnostics.Stopwatch.GetTimestamp() - began;
        }
        internal long _mapCpuDraw, _mapCpuLate; // ticks spent, read by the frame check
        internal static readonly string[] MapCpuNames = { "block", "big map", "icons", "window", "big map picture", "big map icons" };
        internal readonly long[] _mapCpuPart = new long[MapCpuNames.Length];
        private void Lap(int part, ref long since) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); _mapCpuPart[part] += now - since; since = now; }
        // Ground along the front edge, probed again only after the survivor has
        // moved a little: the probes were most of the map's cost (v0.7.245).
        private const float BlockTopStep = 0.4f; private readonly float[] _blockTopSaved = new float[BlockSteps + 1];
        private Vector3 _blockTopFoot; private float _blockTopHalf, _blockTopUntil;
        private void ProbeBlockTop(float h, float z, float metres)
        {
            if (_blockTopHalf != h || Time.time >= _blockTopUntil || Mathf.Max(Mathf.Abs(_blockFoot.x - _blockTopFoot.x), Mathf.Max(Mathf.Abs(_blockFoot.y - _blockTopFoot.y), Mathf.Abs(_blockFoot.z - _blockTopFoot.z))) > BlockTopStep)
            {
                _blockTopHalf = h; _blockTopFoot = _blockFoot; _blockTopUntil = Time.time + 1f;
                for (int i = 0; i <= BlockSteps; i++) _blockTopSaved[i] = BlockGround(_blockFoot.x + (2f * i / BlockSteps - 1f) * metres * 0.999f, _blockFoot.z + z / MinimapWorldScale);
            }
            float rise = (_blockTopFoot.y - _blockFoot.y) * MapElevation.VerticalScale;
            for (int i = 0; i <= BlockSteps; i++) _blockTop[i] = _blockTopSaved[i] + rise;
        }
        private void DrawBlock(Camera cam)
        {
            if (!_blockFace)
            {
                Material Make(string name, BlendMode from, BlendMode to, CompareFunction test, int write)
                {
                    var m = new Material(Shader.Find("Hidden/Internal-Colored")) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
                    m.SetInt("_SrcBlend", (int)from); m.SetInt("_DstBlend", (int)to); m.SetInt("_Cull", (int)CullMode.Off); m.SetInt("_ZWrite", write); m.SetInt("_ZTest", (int)test); return m;
                }
                _blockClear = Make("SecondChanceBlockClear", BlendMode.Zero, BlendMode.SrcColor, CompareFunction.Always, 0);
                _blockFace = Make("SecondChanceBlockFace", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, CompareFunction.LessEqual, 1);
                _blockMark = Make("SecondChanceBlockMark", BlendMode.One, BlendMode.One, CompareFunction.Greater, 0);
            }
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { GL.Vertex(_blockAt + a); GL.Vertex(_blockAt + b); GL.Vertex(_blockAt + c); GL.Vertex(_blockAt + d); }
            GL.PushMatrix(); GL.LoadOrtho(); _blockClear.SetPass(0); GL.Begin(GL.QUADS); GL.Color(new Color(1f, 1f, 1f, 0f));
            GL.Vertex3(0f, 0f, 0f); GL.Vertex3(0f, 1f, 0f); GL.Vertex3(1f, 1f, 0f); GL.Vertex3(1f, 0f, 0f); GL.End(); GL.PopMatrix();

            GL.PushMatrix(); GL.LoadProjectionMatrix(cam.projectionMatrix); GL.modelview = cam.worldToCameraMatrix;
            float h = _blockHalf, floor = -_blockDown, near = -_blockHalf, z = near + h * 0.004f, metres = h / MinimapWorldScale;
            ProbeBlockTop(h, z, metres);
            // Slits narrower than a few metres are closed: they are cracks between rocks.
            for (int i = 1; i < BlockSteps; i++)
            {
                float left = float.NegativeInfinity, right = float.NegativeInfinity;
                for (int k = 1; k <= 3; k++) { if (i - k >= 0 && _blockTop[i - k] > left) left = _blockTop[i - k]; if (i + k <= BlockSteps && _blockTop[i + k] > right) right = _blockTop[i + k]; }
                float rim = Mathf.Min(left, right); if (!float.IsNegativeInfinity(rim) && !(_blockTop[i] >= rim - h * 0.15f)) _blockTop[i] = rim;
            }
            _blockFace.SetPass(0); GL.Begin(GL.QUADS);
            float level = float.IsNaN(_modelColourY) ? 0f : _blockFoot.y - _modelColourY;
            Color Tint(float y, float light) { var c = MapElevation.Ramp(y / MapElevation.VerticalScale + level); var k = new Color(c.R * light, c.G * light, c.B * light).linear; k.a = 1f; return k; }
            // Cut walls that stand high in front are glass, so what is behind them shows.
            float Solid(float y) => Mathf.Lerp(1f, 0.22f, Mathf.InverseLerp(8f, 22f, y / MapElevation.VerticalScale));
            for (int i = 0; i < BlockSteps && cam == _minimapCamera; i++)
            {
                float a = _blockTop[i], b = _blockTop[i + 1]; if (float.IsNaN(a) || float.IsNaN(b) || Mathf.Max(a, b) <= floor) continue;
                float x0 = h * (2f * i / BlockSteps - 1f), x1 = h * (2f * (i + 1) / BlockSteps - 1f), line = h * 0.022f; a = Mathf.Max(a, floor); b = Mathf.Max(b, floor);
                Color ca = Tint(a, 0.55f), cb = Tint(b, 0.55f), low = Tint(floor, 0.22f); float solid = Solid((a + b) * 0.5f); ca.a = cb.a = low.a = solid;
                GL.Color(low); GL.Vertex(_blockAt + new Vector3(x0, floor, z)); GL.Color(ca); GL.Vertex(_blockAt + new Vector3(x0, a, z)); GL.Color(cb); GL.Vertex(_blockAt + new Vector3(x1, b, z)); GL.Color(low); GL.Vertex(_blockAt + new Vector3(x1, floor, z));
                GL.Color(Tint((a + b) * 0.5f, 1.1f)); Quad(new Vector3(x0, a - line, z), new Vector3(x0, a, z), new Vector3(x1, b, z), new Vector3(x1, b - line, z));
            }
            GL.End();
            _blockMark.SetPass(0); GL.Begin(GL.QUADS); GL.Color(new Color(0f, 0f, 0f, 1f)); float up = h * 3f;
            Quad(new Vector3(-h, floor, h), new Vector3(-h, up, h), new Vector3(h, up, h), new Vector3(h, floor, h));
            Quad(new Vector3(-h, floor, near), new Vector3(-h, up, near), new Vector3(-h, up, h), new Vector3(-h, floor, h));
            Quad(new Vector3(h, floor, near), new Vector3(h, up, near), new Vector3(h, up, h), new Vector3(h, floor, h));
            Quad(new Vector3(-h, floor, near), new Vector3(-h, floor, h), new Vector3(h, floor, h), new Vector3(h, floor, near));
            GL.End();
            if (HoloLook && cam == _minimapCamera) BlockFloorGrid(h, floor, metres);
            if (HoloLook)
            {
                // The higher ground stands over the survivor, the more it is
                // glass: a pixel whose ground is over a level is seen before
                // that level's plane.
                if (!_blockGlass) { _blockGlass = new Material(_blockClear) { name = "SecondChanceBlockGlass" }; _blockGlass.SetInt("_ZTest", (int)CompareFunction.Greater); }
                _blockGlass.SetPass(0); GL.Begin(GL.QUADS); GL.Color(new Color(1f, 1f, 1f, 0.62f));
                foreach (float over in BlockGlassAt) { float y = over * MapElevation.VerticalScale; Quad(new Vector3(-h * 3f, y, near), new Vector3(-h * 3f, y, h * 4f), new Vector3(h * 3f, y, h * 4f), new Vector3(h * 3f, y, near)); }
                GL.End();
                // The cut front dissolves downward into the beam.
                if (!_blockFade) { _blockFade = new Material(_blockClear) { name = "SecondChanceBlockFade" }; }
                _blockFade.SetPass(0); GL.Begin(GL.QUADS);
                for (int i = 0; i < BlockSteps; i++)
                {
                    float a = _blockTop[i], b = _blockTop[i + 1]; if (float.IsNaN(a) || float.IsNaN(b) || Mathf.Max(a, b) <= floor) continue;
                    float x0 = h * (2f * i / BlockSteps - 1f), x1 = h * (2f * (i + 1) / BlockSteps - 1f); a = Mathf.Max(a, floor); b = Mathf.Max(b, floor);
                    Color low = new Color(1f, 1f, 1f, 0.12f), high = Color.white;
                    GL.Color(low); GL.Vertex(_blockAt + new Vector3(x0, floor, z)); GL.Color(high); GL.Vertex(_blockAt + new Vector3(x0, a, z)); GL.Vertex(_blockAt + new Vector3(x1, b, z)); GL.Color(low); GL.Vertex(_blockAt + new Vector3(x1, floor, z));
                }
                GL.End();
            }
            GL.PopMatrix();
        }
    }
}
