using System;
using System.IO;
using System.Threading;
using BepInEx.Configuration;
using RoR2;
using UnityEngine;
using Path = System.IO.Path;

namespace SecondChance
{
    // Map cache on disk (v0.7.124): the grid samples of every stage you have
    // mapped are saved under BepInEx/cache/SecondChance/Maps, one file per scene,
    // built from your own game only. On the next visit the map draws them at
    // once, before the stage scan has reached them; the scan then checks each
    // cell against its faces and resamples only cells that differ.
    public sealed partial class SecondChancePlugin
    {
        private readonly MapCellStore _mapCells = new MapCellStore();
        private ConfigEntry<bool> _minimapDiskCache;
        private bool MapCacheEnabled => _minimapDiskCache == null || _minimapDiskCache.Value;
        // One build may run before the stage scan finishes, to draw the cache.
        private bool _mapCacheEarlyBuild;
        private string _mapCacheStatus = "none";
        private static string MapCacheFolder => Path.Combine(BepInEx.Paths.CachePath, "SecondChance", "Maps");

        private void BindMapCacheConfig()
        {
            _minimapDiskCache = Config.Bind("Minimap", "DiskMapCache", true,
                "Grid map: remember mapped stages in BepInEx/cache/SecondChance/Maps so the map shows at once on your next visit. Built from your own game; checked against the stage as you play.");
        }

        private void LoadMapCache(string scene)
        {
            _mapCells.Clear(); _mapCacheEarlyBuild = false;
            if (!MapCacheEnabled || string.IsNullOrEmpty(scene)) return;
            _mapCells.Scene = scene;
            string path = Path.Combine(MapCacheFolder, MapCellStore.FileName(scene));
            if (!File.Exists(path)) { _mapCacheStatus = scene + ": no cache yet"; return; }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool ok;
            try { using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536)) ok = _mapCells.Read(stream, scene); }
            catch (Exception ex) { ok = false; Logger.LogWarning("[MINIMAP] Map cache read failed: " + ex.Message); _mapCells.Clear(); _mapCells.Scene = scene; }
            _mapCacheEarlyBuild = ok && _mapCells.Count > 0;
            _mapCacheStatus = scene + ": " + (ok ? "loaded " + _mapCells.Count + " cells" : "ignored (other version or unreadable)") + " in " + watch.Elapsed.TotalMilliseconds.ToString("F0") + "ms";
            Logger.LogInfo("[MINIMAP] Map cache " + _mapCacheStatus);
        }

        // Writes on a worker thread: the entries' arrays never change after
        // sampling, and the snapshot is a copy of the cell table.
        private void SaveMapCache(bool wait = false)
        {
            string scene = _mapCells.Scene;
            if (!MapCacheEnabled || string.IsNullOrEmpty(scene) || !_mapCells.Dirty || _mapCells.Count == 0) return;
            var entries = _mapCells.Snapshot();
            string folder = MapCacheFolder, path = Path.Combine(folder, MapCellStore.FileName(scene));
            WaitCallback write = _ =>
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    string temp = path + ".tmp";
                    using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 65536)) MapCellStore.Write(stream, entries);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(temp, path);
                    Debug.Log("[MINIMAP] Map cache saved " + scene + ": " + entries.Count + " cells");
                }
                catch (Exception ex) { Debug.LogWarning("[MINIMAP] Map cache save failed: " + ex.Message); }
            };
            // On quit the worker thread may not get to finish, so write here.
            if (wait) write(null); else ThreadPool.QueueUserWorkItem(write);
        }

        [ConCommand(commandName = "sc_map_cache", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Map cache on disk: sc_map_cache reports; sc_map_cache save writes this stage now; sc_map_cache forget deletes this stage's file and memory.")]
        private static void CCMapCache(ConCommandArgs args)
        {
            if (_instance == null) return;
            var p = _instance;
            string action = args.Count >= 1 ? args[0].ToLowerInvariant() : "";
            if (action == "save") p.SaveMapCache();
            else if (action == "forget" && !string.IsNullOrEmpty(p._mapCells.Scene))
            {
                string path = Path.Combine(MapCacheFolder, MapCellStore.FileName(p._mapCells.Scene));
                if (File.Exists(path)) File.Delete(path);
                string scene = p._mapCells.Scene; p._mapCells.Clear(); p._mapCells.Scene = scene;
            }
            Debug.Log("[MINIMAP] Map cache " + (p.MapCacheEnabled ? "on" : "off") + " | " + p._mapCacheStatus + " | scene " + (p._mapCells.Scene ?? "-") +
                " cells " + p._mapCells.Count + (p._mapCells.Dirty ? " (unsaved)" : "") + " | restored before scan " + p._mapCells.Imports + ", reused for same faces " + p._mapCells.Hits +
                ", sampled " + p._floorGrid.ResampledCells + " | " + MapCacheFolder);
        }
    }
}
