using RoR2;
using UnityEngine;

namespace SecondChance
{
    // The open map makes way (v0.7.321): as soon as it stands between the camera
    // and the survivor it turns see-through, and when it still does a moment
    // later it glides to a spot where it does not, as if thrown anew.
    public sealed partial class SecondChancePlugin
    {
        private static bool _holoMakesWay = true; // off in the auto-check, to compare
        private const float HoloSeeThrough = 0.2f, HoloGlideTime = 0.45f, HoloPatience = 0.25f, HoloRest = 0.35f;
        private float _holoClear = 1f, _holoCovered, _holoGlide = -1f, _holoGlideRest, _holoBuilt = 1f, _holoFromWide, _holoToWide;
        private Vector3 _holoFromCentre, _holoToCentre, _holoFromHover, _holoToHover; private Quaternion _holoLastLook = Quaternion.identity; private int _holoGlides; private double _holoGlideMs; // the dearest search, for the auto-check

        private void ResetMakeWay() { _holoClear = 1f; _holoCovered = _holoGlideRest = 0f; _holoGlide = -1f; _holoGlides = 0; }
        // As it stands now, and with the hills and pins on it.
        private bool HoloCovers(CharacterBody body, Camera cam)
        {
            Quaternion turn = _holoTable.rotation; Vector3 eye = cam.transform.position;
            return Covers(_holoAt, turn, eye, body.footPosition, _holoWide) || Covers(_holoAt + turn * Vector3.up * (_holoWide * 0.15f), turn, eye, body.footPosition, _holoWide);
        }
        private static bool Covers(Vector3 at, Quaternion turn, Vector3 eye, Vector3 foot, float size)
        {
            var flat = Quaternion.Inverse(turn); Vector3 up = turn * Vector3.up, side = Vector3.Cross(Vector3.up, foot - eye).normalized * 0.35f;
            for (int i = 0; i < 5; i++)
            {
                Vector3 to = foot + (i < 3 ? Vector3.up * (0.2f + 0.8f * i) : Vector3.up + (i == 3 ? side : -side)) - eye; float along = Vector3.Dot(to, up); if (Mathf.Abs(along) < 1e-4f) continue;
                float t = Vector3.Dot(at - eye, up) / along; if (t > 0f && t < 1f && OutOfHex(flat * (eye + to * t - at), size) < 1.06f) return true;
            }
            return false;
        }
        private void MakeWay(CharacterBody body, Camera cam, float grow)
        {
            float dt = Time.deltaTime, turned = dt > 0f ? Quaternion.Angle(_holoLastLook, cam.transform.rotation) / dt : 0f; _holoLastLook = cam.transform.rotation;
            if (_holoGlide >= 0f)
            {
                _holoGlide += dt / HoloGlideTime; float t = Mathf.SmoothStep(0f, 1f, _holoGlide);
                _holoCentre = Vector3.Lerp(_holoFromCentre, _holoToCentre, t); _holoHover = Vector3.Lerp(_holoFromHover, _holoToHover, t); _holoWide = Mathf.Lerp(_holoFromWide, _holoToWide, t);
                if (_holoGlide >= 1f) { _holoGlide = -1f; _holoGlideRest = HoloRest; _holoCovered = 0f; HideGrass(); }
            }
            bool covers = _holoMakesWay && grow > 0.3f && _holoTable.gameObject.activeSelf && HoloCovers(body, cam);
            _holoClear = Mathf.MoveTowards(_holoClear, covers ? HoloSeeThrough : 1f, dt * 6f); _holoGlideRest -= dt;
            _holoCovered = !covers ? 0f : turned < 150f ? _holoCovered + dt : _holoCovered; // not in the middle of a turn
            if (_holoState == HoloState.Open && grow >= 1f && _holoGlide < 0f && _holoGlideRest <= 0f && _holoCovered > HoloPatience) StartGlide(body, cam);
        }
        private void StartGlide(CharacterBody body, Camera cam)
        {
            long lap = System.Diagnostics.Stopwatch.GetTimestamp(); const float ahead = HoloGlideTime + 0.6f;
            Vector3 land = _holoLand, at = _holoAt, face = _holoFace; _holoFromCentre = _holoCentre; _holoFromHover = _holoHover; _holoFromWide = _holoWide;
            AimHologram(body, cam, ahead); _holoToCentre = _holoCentre; _holoToHover = _holoHover; _holoToWide = _holoWide;
            Vector3 lead = RunLead(body, ahead); bool clear = !HidesSurvivor(_holoToCentre, cam.transform.position + lead, body.footPosition + lead, _holoToWide);
            _holoCentre = _holoFromCentre; _holoHover = _holoFromHover; _holoWide = _holoFromWide; _holoAt = at; _holoFace = face; _holoGlideMs = System.Math.Max(_holoGlideMs, (System.Diagnostics.Stopwatch.GetTimestamp() - lap) * 1000.0 / System.Diagnostics.Stopwatch.Frequency); OpenStep("glide", ref lap);
            if (!clear) { _holoLand = land; _holoGlideRest = 0.5f; return; } // nowhere better: it stays see-through
            ShowGrass(); _holoGlide = 0f; _holoGlides++;
        }
    }
}
