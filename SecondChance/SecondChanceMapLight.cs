using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace SecondChance
{
    // The map is lit by the stage's own light, so one height had another
    // colour on every stage: the survivor's level was cyan on Sundered Grove
    // and green on Sulfur Pools. A grey tile beside the map is photographed
    // under that light, and the minimap's own fill light (seen by no other
    // camera) is tuned until tile and light together come out neutral, so a
    // height looks the same everywhere (v0.7.202).
    public sealed partial class SecondChancePlugin
    {
        private const float LightProbeTarget = 0.9f, LightProbeGrey = 0.5f, LightProbeClose = 0.04f;
        internal bool LightProbeWanted = true;
        private Camera _lightProbeCamera; private RenderTexture _lightProbeTexture; private Material _lightProbeMaterial;
        private Vector3 _lightFill, _lightSeen; private float _lightProbeNext; private int _lightProbeSteps, _lightProbeStage; private bool _lightProbeBusy, _lightProbeFailed;
        private bool LightProbeRuns => LightProbeWanted && !_lightProbeFailed && _minimapFillLight && SystemInfo.supportsAsyncGPUReadback;
        private void StartLightProbe() { _lightFill = Vector3.zero; _lightProbeSteps = 0; _lightProbeNext = 0f; _lightProbeStage++; }

        private void ProbeMinimapLight()
        {
            if (_lightProbeBusy || Time.unscaledTime < _lightProbeNext || !_minimapCamera || !_minimapTexture) return;
            try
            {
                if (!_lightProbeCamera) MakeLightProbe();
                _lightProbeBusy = true;
                _lightProbeCamera.transform.position = _lightProbeCamera.transform.parent.position + new Vector3(0f, 20f, -16f);
                _lightProbeCamera.Render();
                int stage = _lightProbeStage;
                AsyncGPUReadback.Request(_lightProbeTexture, 0, TextureFormat.RGBA32, r => LightProbeSeen(r, stage));
            }
            catch (Exception e) { _lightProbeFailed = true; _lightProbeBusy = false; Logger.LogWarning("[MINIMAP] Light probe off: " + e.Message); }
        }
        private void MakeLightProbe()
        {
            var root = new GameObject("SecondChanceLightProbe").transform;
            root.SetParent(_minimapSceneRoot.transform, false);
            root.position = _minimapSceneRoot.transform.position + new Vector3(1000f, 0f, 0f);
            var tile = GameObject.CreatePrimitive(PrimitiveType.Plane); // 10x10, faces up
            Destroy(tile.GetComponent<Collider>());
            tile.transform.SetParent(root, false); tile.layer = _minimapSceneRoot.layer;
            _lightProbeMaterial = new Material(_minimapTerrainMaterials[MapElevation.FillMaterial + MapElevation.SurvivorBand]);
            float grey = Mathf.LinearToGammaSpace(LightProbeGrey);
            _lightProbeMaterial.color = new Color(grey, grey, grey, 1f);
            if (_lightProbeMaterial.HasProperty("_EmPower")) _lightProbeMaterial.SetFloat("_EmPower", 0f);
            var renderer = tile.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = _lightProbeMaterial; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            var d = _minimapTexture.descriptor; d.width = d.height = 16; d.msaaSamples = 1;
            _lightProbeTexture = new RenderTexture(d) { name = "SecondChanceLightProbe" };
            var go = new GameObject("Camera"); go.transform.SetParent(root, false); go.transform.rotation = Quaternion.Euler(51.34f, 0f, 0f);
            _lightProbeCamera = go.AddComponent<Camera>();
            _lightProbeCamera.CopyFrom(_minimapCamera);
            go.transform.rotation = Quaternion.Euler(51.34f, 0f, 0f);
            _lightProbeCamera.enabled = false; _lightProbeCamera.orthographic = true; _lightProbeCamera.orthographicSize = 1f;
            _lightProbeCamera.targetTexture = _lightProbeTexture; _lightProbeCamera.useOcclusionCulling = false;
        }
        private void LightProbeSeen(AsyncGPUReadbackRequest request, int stage)
        {
            _lightProbeBusy = false;
            if (stage != _lightProbeStage || !_minimapFillLight) return;
            if (request.hasError) { _lightProbeNext = Time.unscaledTime + 1f; return; }
            Color32 p = request.GetData<Color32>()[16 * 8 + 8];
            bool srgb = _lightProbeTexture.sRGB || !UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsHalfFormat(_lightProbeTexture.graphicsFormat);
            float Light(byte v) => (srgb ? Mathf.GammaToLinearSpace(v / 255f) : v / 255f) / LightProbeGrey;
            _lightSeen = new Vector3(Light(p.r), Light(p.g), Light(p.b));
            // A stage brighter than the target in one colour raises the target.
            float target = LightProbeTarget;
            for (int i = 0; i < 3; i++) if (_lightFill[i] <= 0f) target = Mathf.Max(target, _lightSeen[i]);
            float off = 0f; var fill = _lightFill;
            for (int i = 0; i < 3; i++)
            {
                float miss = target - _lightSeen[i];
                off = Mathf.Max(off, Mathf.Abs(miss));
                fill[i] = Mathf.Clamp(fill[i] + miss * 0.8f, 0f, 3f);
            }
            bool done = off < LightProbeClose || ++_lightProbeSteps > 25;
            _lightProbeNext = Time.unscaledTime + (done ? 3f : 0.05f);
            if (done) { _lightProbeSteps = 0; return; }
            _lightFill = fill;
            var g = new Vector3(Mathf.LinearToGammaSpace(fill.x), Mathf.LinearToGammaSpace(fill.y), Mathf.LinearToGammaSpace(fill.z));
            float power = Mathf.Max(g.x, Mathf.Max(g.y, g.z));
            _minimapLightBoost = power;
            if (power > 0f) { _minimapFillLight.color = new Color(g.x / power, g.y / power, g.z / power); _minimapFillLight.intensity = power; }
            _minimapSceneVersion++;
        }
        internal string LightProbeReport() => "light probe " + (LightProbeRuns ? "on" : "off") + " seen " + _lightSeen.ToString("F2") + " fill " + _lightFill.ToString("F2") + " steps " + _lightProbeSteps + " texture " + (_lightProbeTexture ? _lightProbeTexture.graphicsFormat.ToString() : "none");
    }
}
