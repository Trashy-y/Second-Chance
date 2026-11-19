namespace SecondChance
{
    // Decides whether the minimap cameras must redraw this frame. The map
    // RenderTextures keep their last image, so a frame in which the scene
    // pivot, zoom and scene contents are all unchanged can reuse it with no
    // visible difference. Any doubt redraws: scene mutations bump the
    // version, key presses invalidate, and a short ceiling bounds staleness
    // for any change that is not reported here.
    internal sealed class MinimapRenderGate
    {
        public const float MaxInterval = 0.25f;
        private float pivotX, pivotY, pivotZ, zoom, lastTime;
        private int version;
        private bool has;
        public int Rendered { get; private set; }
        public int Skipped { get; private set; }
        public void Invalidate() { has = false; }
        public void ResetCounters() { Rendered = 0; Skipped = 0; }

        // tolerance is in the same units as the pivot (scaled map space).
        public bool ShouldRender(float x, float y, float z, float viewZoom, int sceneVersion, float now, float tolerance)
        {
            float dx = x - pivotX, dy = y - pivotY, dz = z - pivotZ;
            bool same = has && sceneVersion == version && viewZoom == zoom &&
                dx * dx + dy * dy + dz * dz <= tolerance * tolerance &&
                now >= lastTime && now - lastTime < MaxInterval;
            if (same) { Skipped++; return false; }
            pivotX = x; pivotY = y; pivotZ = z; zoom = viewZoom; version = sceneVersion;
            lastTime = now; has = true; Rendered++;
            return true;
        }
    }
}
