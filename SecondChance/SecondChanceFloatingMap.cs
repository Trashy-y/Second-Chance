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
        private const float BlockPitch = 50f, BlockFov = 30f, BlockFill = 0.95f, BlockShare = 0.8f, BlockUp = 0.4f, BlockSpare = 24f;
        private const int BlockSteps = 72;
        private bool _blockOn, _blockHooked;
        private float _blockHalf, _blockFront, _blockWantFront, _blockDown, _blockWantDown, _blockNextProbe;
        private Vector3 _blockAt, _blockFoot; // the survivor, on the model and in the stage
        private readonly float[] _blockTop = new float[BlockSteps + 1];
        private Material _blockClear, _blockFace, _blockMark;
        private RawImage _blockBeamMask;

        private void BindFloatingMapConfig()
        {
            _floatingMap = Config.Bind("Minimap", "FloatingModel", true, "Show the minimap as a floating 3D model of the ground around you. Off: the round map.");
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
            if (!on) { _minimapHudArrow.anchoredPosition = Vector2.zero; return; }

            _blockFoot = body.footPosition; _blockAt = OnModel(_blockFoot);
            float half = _blockHalf = _minimapCamera.orthographicSize * BlockShare, metres = half / MinimapWorldScale;
            // As deep as the ground in it goes, within reason.
            if (Time.time >= _blockNextProbe)
            {
                _blockNextProbe = Time.time + 0.25f; float low = 0f;
                for (int i = 0; i < 49; i++) low = Mathf.Min(low, BlockGround(_blockFoot.x + (i % 7 / 3f - 1f) * metres * 0.98f, _blockFoot.z + (i / 7 / 3f - 1f) * metres * 0.98f));
                float want = Mathf.Clamp(-low + half * 0.12f, half * 0.3f, half * 1.1f);
                if (Mathf.Abs(want - _blockWantDown) > half * 0.06f) _blockWantDown = want;
                // High ground in front would hide the survivor: the front face
                // is cut that much nearer, never closer than a few metres.
                float near = half, slope = Mathf.Tan(BlockPitch * Mathf.Deg2Rad);
                for (int i = 0; i < 28 && near == half; i++)
                {
                    float d = half * (0.06f + 0.94f * i / 27f);
                    for (int side = -1; side <= 1; side++) if (BlockGround(_blockFoot.x + side * metres * 0.07f, _blockFoot.z - d / MinimapWorldScale) > d * slope) { near = Mathf.Max(half * 0.09f, d - half * 0.03f); break; }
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
            Vector3 aim = Vector3.up * (half * BlockUp - down) * 0.5f; float tan = Mathf.Tan(BlockFov * 0.5f * Mathf.Deg2Rad) * BlockFill, away = 0f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 q = back * (new Vector3((i & 1) == 0 ? -half : half, (i & 2) == 0 ? -down : half * BlockUp, (i & 4) == 0 ? -half : half) - aim);
                away = Mathf.Max(away, Mathf.Max(Mathf.Abs(q.x), Mathf.Abs(q.y)) / tan - q.z);
            }
            var cam = _minimapCamera; cam.orthographic = false; cam.fieldOfView = BlockFov; cam.aspect = 1f;
            cam.transform.SetPositionAndRotation(_blockAt + aim - look * Vector3.forward * away, look);
            cam.ResetProjectionMatrix(); cam.cullingMatrix = cam.projectionMatrix * cam.worldToCameraMatrix;
            Vector3 normal = cam.worldToCameraMatrix.MultiplyVector(Vector3.forward).normalized, on2 = cam.worldToCameraMatrix.MultiplyPoint(_blockAt + Vector3.back * _blockFront);
            cam.projectionMatrix = cam.CalculateObliqueMatrix(new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, on2)));
            Vector3 v = cam.WorldToViewportPoint(_blockAt); var size = _minimapRawImage.rectTransform.rect.size;
            _minimapHudArrow.anchoredPosition = new Vector2((v.x - 0.5f) * size.x, (v.y - 0.5f) * size.y);
            if (!_blockHooked) { _blockHooked = true; Camera.onPostRender += FinishBlock; }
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
            if (!cam || cam != _minimapCamera || !_blockOn) return;
            if (!_blockFace)
            {
                Material Make(string name, BlendMode from, BlendMode to, CompareFunction test, int write)
                {
                    var m = new Material(Shader.Find("Hidden/Internal-Colored")) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
                    m.SetInt("_SrcBlend", (int)from); m.SetInt("_DstBlend", (int)to); m.SetInt("_Cull", (int)CullMode.Off); m.SetInt("_ZWrite", write); m.SetInt("_ZTest", (int)test); return m;
                }
                _blockClear = Make("SecondChanceBlockClear", BlendMode.Zero, BlendMode.SrcColor, CompareFunction.Always, 0);
                _blockFace = Make("SecondChanceBlockFace", BlendMode.One, BlendMode.Zero, CompareFunction.LessEqual, 1);
                _blockMark = Make("SecondChanceBlockMark", BlendMode.One, BlendMode.One, CompareFunction.Greater, 0);
            }
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { GL.Vertex(_blockAt + a); GL.Vertex(_blockAt + b); GL.Vertex(_blockAt + c); GL.Vertex(_blockAt + d); }
            GL.PushMatrix(); GL.LoadOrtho(); _blockClear.SetPass(0); GL.Begin(GL.QUADS); GL.Color(new Color(1f, 1f, 1f, 0f));
            GL.Vertex3(0f, 0f, 0f); GL.Vertex3(0f, 1f, 0f); GL.Vertex3(1f, 1f, 0f); GL.Vertex3(1f, 0f, 0f); GL.End(); GL.PopMatrix();

            GL.PushMatrix(); GL.LoadProjectionMatrix(cam.projectionMatrix); GL.modelview = cam.worldToCameraMatrix;
            float h = _blockHalf, floor = -_blockDown, near = -_blockFront, z = near + h * 0.004f, metres = h / MinimapWorldScale;
            for (int i = 0; i <= BlockSteps; i++) _blockTop[i] = BlockGround(_blockFoot.x + (2f * i / BlockSteps - 1f) * metres * 0.999f, _blockFoot.z + z / MinimapWorldScale);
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
            for (int i = 0; i < BlockSteps; i++)
            {
                float a = _blockTop[i], b = _blockTop[i + 1]; if (float.IsNaN(a) || float.IsNaN(b) || Mathf.Max(a, b) <= floor) continue;
                float x0 = h * (2f * i / BlockSteps - 1f), x1 = h * (2f * (i + 1) / BlockSteps - 1f), line = h * 0.022f; a = Mathf.Max(a, floor); b = Mathf.Max(b, floor);
                Color ca = Tint(a, 0.55f), cb = Tint(b, 0.55f), low = Tint(floor, 0.22f);
                GL.Color(low); GL.Vertex(_blockAt + new Vector3(x0, floor, z)); GL.Color(ca); GL.Vertex(_blockAt + new Vector3(x0, a, z)); GL.Color(cb); GL.Vertex(_blockAt + new Vector3(x1, b, z)); GL.Color(low); GL.Vertex(_blockAt + new Vector3(x1, floor, z));
                GL.Color(Tint((a + b) * 0.5f, 1.1f)); Quad(new Vector3(x0, a - line, z), new Vector3(x0, a, z), new Vector3(x1, b, z), new Vector3(x1, b - line, z));
            }
            GL.End();
            _blockMark.SetPass(0); GL.Begin(GL.QUADS); GL.Color(new Color(0f, 0f, 0f, 1f)); float up = h * 3f;
            Quad(new Vector3(-h, floor, h), new Vector3(-h, up, h), new Vector3(h, up, h), new Vector3(h, floor, h));
            Quad(new Vector3(-h, floor, near), new Vector3(-h, up, near), new Vector3(-h, up, h), new Vector3(-h, floor, h));
            Quad(new Vector3(h, floor, near), new Vector3(h, up, near), new Vector3(h, up, h), new Vector3(h, floor, h));
            Quad(new Vector3(-h, floor, near), new Vector3(-h, floor, h), new Vector3(h, floor, h), new Vector3(h, floor, near));
            GL.End(); GL.PopMatrix();
        }
    }
}
