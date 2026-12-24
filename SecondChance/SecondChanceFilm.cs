using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
namespace SecondChance
{
    // Auto-check only: films the game window and presses real keys, so motion
    // and the M key are seen the way a player sees them (v0.7.301).
    public sealed partial class SecondChancePlugin
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
        private int _filming;

        private static void KeyEvent(char key, bool down)
        {
            byte code = key == '^' ? (byte)0x11 : key == '_' ? (byte)0x20 : (byte)char.ToUpperInvariant(key); // ^ is Ctrl, _ is Space
            keybd_event(code, (byte)MapVirtualKey(code, 0), down ? 0u : 2u, UIntPtr.Zero);
        }
        // Holds real keys while the mouse turns the view. Only while the game has
        // the keyboard: nothing may be typed into another window.
        private IEnumerator HoldKeys(string keys, float seconds, float turn)
        {
            if (!Application.isFocused) { AutoLog("keys " + keys + ": the game does not have the keyboard, NOT pressed"); yield break; }
            var body = LocalBody(); Vector3 from = body ? body.footPosition : Vector3.zero;
            foreach (char k in keys) KeyEvent(k, true);
            float until = Time.realtimeSinceStartup + seconds, owed = 0f;
            while (Time.realtimeSinceStartup < until && Application.isFocused)
            {
                owed += turn * Time.unscaledDeltaTime; int step = (int)owed; owed -= step;
                if (step != 0) mouse_event(1u, step, 0, 0u, UIntPtr.Zero);
                yield return null;
            }
            foreach (char k in keys) KeyEvent(k, false);
            body = LocalBody(); if (seconds > 0.3f) AutoLog("held " + keys + " " + seconds + "s, moved " + (body ? Vector3.Distance(from, body.footPosition) : 0f).ToString("F1") + "m");
        }

        // The whole window, 30 pictures a second, as raw pixels for ffmpeg.
        private IEnumerator Film(string name, float seconds)
        {
            const int rate = 30; int w = Screen.width & ~1, h = Screen.height & ~1, taken = 0, written = 0;
            var full = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32); full.Create();
            var bytes = new byte[Screen.width * Screen.height * 4]; w = Screen.width; h = Screen.height;
            string path = Path.Combine(_autoCheckOut ?? BepInEx.Paths.BepInExRootPath, name + "_" + w + "x" + h + "_" + rate + ".raw");
            var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
            _filming++; float start = Time.realtimeSinceStartup, worst = 0f; int slow = 0; var end = new WaitForEndOfFrame();
            while (Time.realtimeSinceStartup - start < seconds)
            {
                yield return end;
                float ms = Time.unscaledDeltaTime * 1000f; worst = Mathf.Max(worst, ms); if (ms > 33.3f) slow++;
                int due = (int)((Time.realtimeSinceStartup - start) * rate) + 1; if (due <= taken) continue;
                int times = due - taken; taken = due; // a slow frame stays on screen longer, in the film too
                ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
                AsyncGPUReadback.Request(full, 0, TextureFormat.RGBA32, r =>
                {
                    if (!r.hasError && file != null) { r.GetData<byte>().CopyTo(bytes); for (int i = 0; i < times; i++) file.Write(bytes, 0, bytes.Length); }
                    written += times;
                });
            }
            while (written < taken) yield return null;
            file.Dispose(); file = null; full.Release(); Destroy(full); _filming--;
            AutoLog("film " + name + ": " + taken + " pictures, worst frame " + worst.ToString("F0") + "ms, " + slow + " over 33ms");
        }
    }
}
