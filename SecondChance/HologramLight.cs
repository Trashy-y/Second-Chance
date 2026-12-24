using System;
namespace SecondChance
{
    // How bright the hologram is while it starts up and while it dies.
    internal static class HologramLight
    {
        private static float Noise(float t, float seed)
        {
            // Smooth steps between random levels, the same for the same moment.
            float x = t + seed; int i = (int)Math.Floor(x); float f = x - i; f = f * f * (3 - 2 * f);
            return Hash(i) * (1 - f) + Hash(i + 1) * f;
        }
        private static float Hash(int i) { double s = Math.Sin(i * 127.1 + 311.7) * 43758.5453; return (float)(s - Math.Floor(s)); }
        public static float Opening(float part, float time, float seed)
        {
            if (part >= 1f) return 0.97f + 0.03f * Noise(time * 9f, seed);
            return part <= 0f ? 0f : part * (Noise(time * 28f, seed) > 0.35f ? 1f : 0.35f);
        }
        // Rare dips at first, then longer and longer gaps, one last flare, dark.
        public static float Dying(float part, float time, float seed)
        {
            if (part >= 1f) return 0f;
            if (part > 0.9f) return part < 0.94f ? 1.25f : 1.25f * (1f - part) / 0.06f * 0.5f;
            float off = 0.12f + 0.62f * part, steady = 1f - 0.45f * part;
            return Noise(time * 17f, seed) < off ? steady * 0.08f : steady * (0.85f + 0.15f * Noise(time * 40f, seed + 7f));
        }
    }
}
