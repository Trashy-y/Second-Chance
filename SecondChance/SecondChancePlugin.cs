using BepInEx;
using BepInEx.Configuration;
using RoR2;
using RoR2.UI;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using ReviveLibrary = ReviveAPI.ReviveAPI;
[assembly: HG.Reflection.SearchableAttribute.OptIn]

namespace SecondChance
{

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(
        "com.brynzananas.reviveapi",
        BepInDependency.DependencyFlags.HardDependency)]

    [BepInDependency("com.KingEnderBrine.ProperSave", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("Gorakh.RespawnButton", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed partial class SecondChancePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.secondchance.ror2";
        public const string PluginName = "Second Chance";
        public const string PluginVersion = "0.7.296";

        // The user requested minimap ON by default as of v0.7.25.
        // Toggleable radar interactable markers are separate from the map.
        private ConfigEntry<KeyCode> _unstuckKey;
        private ConfigEntry<bool> _minimapEnabled;
        private ConfigEntry<float> _minimapRevealRadius;
        private ConfigEntry<KeyCode> _minimapRadiusDecreaseKey, _minimapRadiusIncreaseKey;
        private ConfigEntry<KeyCode> _minimapToggleKey;
        private ConfigEntry<bool> _radarRevealEnabled;
        private ConfigEntry<KeyCode> _radarToggleKey;
        private float _nextRadarRefreshTime;
        private readonly List<PositionIndicator> _ownedRadarMarkers =
            new List<PositionIndicator>();
        private GameObject _radarIndicatorPrefab;
        private System.Type _nativeRadarMarkerType;
        private readonly HashSet<int> _radarVisibleIds = new HashSet<int>();
        private const float RadarRevealRadius = 500f;
        private const float RadarRefreshInterval = 0.75f;
        private Stage _currentStage;
        private CharacterBody _currentBody;
        private Vector3 _stageSpawnFootPosition;
        private bool _hasSafeStageSpawn;
        private float _groundedTime;
        private float _stageFirstObservedTime;
        private CharacterMaster _playerMaster;
        private bool _waitingForRevivedBody;
        private const float RequiredGroundedTime = 0.30f;
        private const float SpawnCaptureWindow = 30f;
        private bool _reviveThisDeath;
        private HUD _cachedHud;
        private GameObject _retryHeartsObject;
        private TextMeshProUGUI _retryHeartsText;
        private ConfigEntry<int> _maxStageRetries;
        private ConfigEntry<int> _usedStageRetries;
        private ConfigEntry<string> _trackedRunSeed;
        private GameObject _minimapPanelObject;
        private RawImage _minimapRawImage;
        private RenderTexture _minimapTexture;
        private readonly MinimapRouteWindow _minimapRouteWindow = new MinimapRouteWindow();
        private bool _minimapRouteFailed;
        // Map cameras redraw only when the pivot, zoom or scene changed.
        private readonly MinimapRenderGate _minimapRenderGate = new MinimapRenderGate();
        private int _minimapSceneVersion;

        private GameObject _minimapSceneRoot;
        private Transform _minimapRotationPivot;
        private Transform _minimapTranslationPivot;
        private Transform _minimapPointsHolder;
        private GameObject _minimapPlayerMarker;
        private Camera _minimapCamera;


        // Map a discovered point to its stable index. Stable indices let us
        // remember verified neighbor connections without storing GameObjects.
        private readonly Dictionary<Vector3Int, int> _minimapPointIndices =
            new Dictionary<Vector3Int, int>();

        private readonly List<Vector3> _minimapWorldPoints =
            new List<Vector3>();
        private readonly List<Vector3> _minimapSurfaceNormals =
    new List<Vector3>();
        private Mesh _minimapMesh;
        // Submeshes: 0-5 dots; 6-8 links; 9-11 floors;
        // 12-14 wall surfaces; 15 exposed floor outlines; 16 wall rims;
        // 17-18 dim underlays for soft holographic contour highlights.
        // 0-14 retain the tested terrain materials; 15 and 16 are
        // bright surface boundary and cliff-rim overlays.
        // 0-16: proven terrain materials; 17-18: contour underlay.
        // 19 = recessed overhead slab; 20 = sheltered lower walking floor.
        // Every material uses the same known-working Hopoo shader.
        private readonly Material[] _minimapTerrainMaterials = new Material[MapElevation.MaterialCount];
        private readonly Color[] _minimapClassicPalette = new Color[MapElevation.MaterialCount];
        private static readonly Color[] MinimapHolographicPalette =
        {
            new Color(0.018f, 0.055f, 0.064f, 1f),
            new Color(0.020f, 0.070f, 0.074f, 1f),
            new Color(0.024f, 0.065f, 0.070f, 1f),
            new Color(0.010f, 0.034f, 0.043f, 1f),
            new Color(0.012f, 0.043f, 0.050f, 1f),
            new Color(0.014f, 0.048f, 0.052f, 1f),
            new Color(0.018f, 0.055f, 0.064f, 1f),
            new Color(0.020f, 0.070f, 0.074f, 1f),
            new Color(0.024f, 0.065f, 0.070f, 1f),
            new Color(0.09f, 0.25f, 0.32f, 1f), // Muted blue supporting terrain
            new Color(0.12f, 0.36f, 0.40f, 1f),
            new Color(0.20f, 0.39f, 0.41f, 1f),
            new Color(0.10f, 0.27f, 0.39f, 1f), // Legacy cliff solids below
            new Color(0.12f, 0.39f, 0.45f, 1f), // Legacy cliff solids level
            new Color(0.29f, 0.54f, 0.53f, 1f), // Legacy cliff solids above
            new Color(0.42f, 1.00f, 0.94f, 1f),  // Major contour core
            new Color(0.12f, 0.72f, 0.73f, 1f),  // Minor contour core
            new Color(0.025f, 0.23f, 0.24f, 1f), // Major contour soft underlay
            new Color(0.012f, 0.14f, 0.17f, 1f), // Minor contour soft underlay
            new Color(0.006f, 0.019f, 0.030f, 1f),
            new Color(0.13f, 0.39f, 0.37f, 1f)
        };
        private ConfigEntry<float> _minimapContourInterval;
        private readonly TerrainContours _terrainContours = new TerrainContours();
        private readonly NativeTerrainContours _nativeTerrainContours = new NativeTerrainContours();
        private readonly MinimapInteractables _minimapInteractables = new MinimapInteractables();
        private int _minimapStructureSegments;
        private readonly List<TerrainContours.Point> _smoothedContour = new List<TerrainContours.Point>();
        private readonly List<Vector3> _contourPositions = new List<Vector3>();
        private readonly List<Vector3> _contourSides = new List<Vector3>();
        private const int MaxContourRibbonSegments = 12000;
        private int _minimapContourPathsRendered;
        private bool _minimapHolographicStyle = true;
        private MinimapRadarPulse _minimapRadarPulse;
        private GameObject _minimapRadarObject;
        private Mesh _minimapRadarMesh;
        private Material _minimapRadarMaterial;
        private Material _minimapMarkerMaterial;
        private Mesh _minimapMarkerMesh;
        private int _minimapRenderedPointCount;

        // Cutaway is the only camera view. Keep back walls for 3D depth
        // while suppressing near-side wall fragments that obscure basins.
        private int _minimapHiddenWallPatches;
        private int _minimapHiddenWallStrips;
        private int _minimapHiddenWallDots;
        // Visible elevation bands every 12 world units; stronger tiers
        // every 24 units. The 16-unit levels in 0.7.6 missed most gentle
        // slopes, leaving flat-colored patches with almost no topography.
        private const float MinimapContourStepWorld = 12f;
        private const int MaxMinimapFloorElevationContours = 650;
        private const int MaxMinimapWallElevationContours = 320;
        private int _minimapRenderedFloorElevationContours;
        private int _minimapRenderedWallElevationContours;

        // Reuse mesh buffers every scan to avoid regular large allocations.
        private readonly List<Vector3> _minimapVertices = new List<Vector3>(24000);
        private readonly List<Vector3> _minimapNormals = new List<Vector3>(24000);
        private readonly List<Vector2> _minimapUVs = new List<Vector2>(24000);
        private readonly List<int>[] _minimapTriangles = CreateMinimapTriangleLists();

        private static List<int>[] CreateMinimapTriangleLists()
        {
            var lists = new List<int>[MapElevation.MaterialCount];
            for (int i = 0; i < lists.Length; i++)
                lists[i] = new List<int>(10000);
            return lists;
        }

        private readonly List<int> _minimapVisibleIndices = new List<int>(6000);
        private readonly HashSet<Vector3Int> _minimapVisibleCells =
            new HashSet<Vector3Int>();

        // A verified connection between adjacent samples of one ground scan.
        // Unlike a nearest-neighbor graph, these links cannot randomly join
        // separate platforms just because they overlap in map projection.
        private struct MinimapFloorLink
        {
            public int A;
            public int B;
            public MinimapFloorLink(int a, int b) { A = a; B = b; }
        }

        private readonly List<MinimapFloorLink> _minimapFloorLinks =
            new List<MinimapFloorLink>(6000);
        private readonly HashSet<ulong> _minimapFloorLinkKeys =
            new HashSet<ulong>();

        // A filled triangular patch is made only from three ground samples
        // in one validated 4-unit scan grid. Stable sorted indices prevent
        // duplicates as nearby scans overlap while the player moves.
        private struct MinimapFloorPatch : System.IEquatable<MinimapFloorPatch>
        {
            public readonly int A;
            public readonly int B;
            public readonly int C;
            public readonly bool IsWide;

            public MinimapFloorPatch(int a, int b, int c, bool isWide = false)
            {
                if (a > b) { int t = a; a = b; b = t; }
                if (b > c) { int t = b; b = c; c = t; }
                if (a > b) { int t = a; a = b; b = t; }
                A = a; B = b; C = c;
                IsWide = isWide;
            }

            public bool Equals(MinimapFloorPatch other) =>
                A == other.A && B == other.B && C == other.C;
            public override bool Equals(object obj) =>
                obj is MinimapFloorPatch && Equals((MinimapFloorPatch)obj);
            public override int GetHashCode()
            {
                unchecked { return (A * 73856093) ^ (B * 19349663) ^ (C * 83492791); }
            }
        }

        private readonly List<MinimapFloorPatch> _minimapFloorPatches =
            new List<MinimapFloorPatch>(8000);
        private readonly HashSet<MinimapFloorPatch> _minimapFloorPatchKeys =
            new HashSet<MinimapFloorPatch>();

        // Retain the scan-grid corner order for rendering while using a
        // sorted key to deduplicate the same wall quad across repeated scans.
        private struct MinimapWallPatch : System.IEquatable<MinimapWallPatch>
        {
            public readonly int A, B, C, D;
            private readonly int K0, K1, K2, K3;

            public MinimapWallPatch(int a, int b, int c, int d)
            {
                A = a; B = b; C = c; D = d;
                if (a > b) { int t = a; a = b; b = t; }
                if (c > d) { int t = c; c = d; d = t; }
                if (a > c) { int t = a; a = c; c = t; }
                if (b > d) { int t = b; b = d; d = t; }
                if (b > c) { int t = b; b = c; c = t; }
                K0 = a; K1 = b; K2 = c; K3 = d;
            }

            public bool Equals(MinimapWallPatch other) =>
                K0 == other.K0 && K1 == other.K1 &&
                K2 == other.K2 && K3 == other.K3;
            public override bool Equals(object obj) =>
                obj is MinimapWallPatch && Equals((MinimapWallPatch)obj);
            public override int GetHashCode()
            {
                unchecked
                {
                    return (K0 * 73856093) ^ (K1 * 19349663) ^
                           (K2 * 83492791) ^ (K3 * 26544357);
                }
            }
        }

        private readonly List<MinimapWallPatch> _minimapWallPatches =
            new List<MinimapWallPatch>(2500);
        private readonly HashSet<MinimapWallPatch> _minimapWallPatchKeys =
            new HashSet<MinimapWallPatch>();
        private readonly HashSet<int> _minimapPatchedWallPointIndices =
            new HashSet<int>();
        private const int MaxRenderedMinimapWallPatches = 2600;
        // Wall validation budgets use separate cursors so repeated scans
        // gradually inspect all angular/height combinations.
        // More densely sampled walls are scanned less often than nearby floors.
        // Validation is budgeted per scan to avoid large one-frame physics spikes.
        private const int WallCellsPerScan = 112;
        private const int WallStripCellsPerScan = 112;
        private const int MinimapWallDirections = 32;
        private const float MinimapWallScanInterval = 2.25f;
        private const float MinimapWallStripHalfWidth = 2.1f; // world units
        private int _wallCellCursor;
        private int _wallStripCursor;
        private int _minimapRenderedWallPatchCount;

        // Fallback for walls without all four sampled corners: a short
        // vertical band between two confirmed hit positions at one angle.
        // A midpoint and two lateral raycasts verify the band is solid wall.
        private struct MinimapWallStrip
        {
            public readonly int Bottom, Top;
            public MinimapWallStrip(int bottom, int top)
            {
                Bottom = bottom;
                Top = top;
            }
        }
        private readonly List<MinimapWallStrip> _minimapWallStrips =
            new List<MinimapWallStrip>(3000);
        private readonly HashSet<ulong> _minimapWallStripKeys =
            new HashSet<ulong>();
        // Vertical edges of rendered full quads; avoid drawing a duplicate
        // strip over the same area (which otherwise can flicker).
        private readonly HashSet<ulong> _minimapRenderedWallQuadEdges =
            new HashSet<ulong>();
        private const int MaxRenderedMinimapWallStrips = 3200;
        private int _minimapRenderedWallStripCount;
        // Rebuilt each mesh refresh: suppress dots ONLY where a floor patch
        // is actually included in the displayed mesh (not merely stored).
        private readonly HashSet<int> _minimapPatchedPointIndices =
            new HashSet<int>();

        private const int MaxRenderedMinimapLinks = 4500;
        private const int MaxRenderedMinimapPatches = 7500;
        // Evaluate at most this many 12-unit wide cells per 5-second scan.
        // Complete coverage cycles in four scans without a huge physics spike.
        private const int WideFloorCellsPerScan = 100;
        // Center-out order reveals the surrounding landscape first rather
        // than wasting the first scan on distant corner cells.
        private static readonly int[] WideFloorCellOrder = CreateWideFloorCellOrder();
        private static int[] CreateWideFloorCellOrder()
        {
            const int side = 20; // 21 sampled grid points -> 20 x 20 cells
            int[] indices = new int[side * side];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = i;
            System.Array.Sort(indices, (a, b) =>
            {
                float ax = a / side - 9.5f, az = a % side - 9.5f;
                float bx = b / side - 9.5f, bz = b % side - 9.5f;
                return (ax * ax + az * az).CompareTo(bx * bx + bz * bz);
            });
            return indices;
        }
        private int _wideFloorCellCursor;
        private int _minimapStoredWidePatchCount;
        private int _minimapRenderedWidePatchCount;
        private int _minimapRenderedLinkCount;
        private int _minimapRenderedPatchCount;
        // F10 compares original points against reconstructed terrain.
        // F7 independently switches between the proven classic palette and
        // holographic contours/guides without touching any geometry/scanning.
        private bool _minimapShowFloorLinks = true;

        // Rendered outlines must ALSO be true discovered-mesh boundaries.
        // A skipped (budgeted) triangle is not a cliff: counting only drawn
        // triangles used to create false internal grid lines.
        private readonly Dictionary<ulong, int> _minimapContourEdgeCounts =
            new Dictionary<ulong, int>(6000);
        private readonly Dictionary<ulong, int> _minimapStoredFloorEdgeCounts =
            new Dictionary<ulong, int>(12000);
        private readonly HashSet<ulong> _minimapWallRimEdges =
            new HashSet<ulong>();
        private const int MaxRenderedMinimapFloorContours = 600;
        private const int MaxRenderedMinimapWallContours = 250;
        // Holographic silhouettes are NOT the old link/rim wireframe.
        // Render only exposed, well-supported platform boundaries.
        private const int MaxMinimapHolographicSilhouettes = 150;
        private readonly HashSet<int> _minimapSupportedBoundaryVertices =
            new HashSet<int>();
        private int _minimapRenderedHolographicSilhouettes;

        // Avoid duplicate lines from overlapping validated scan cells.
        // Quantization is in WORLD coordinates, not moving player space.
        private struct MinimapElevationRibbonKey : System.IEquatable<MinimapElevationRibbonKey>
        {
            private readonly Vector3Int A, B;
            private readonly bool Wall;
            private static bool After(Vector3Int a, Vector3Int b)
            {
                if (a.x != b.x) return a.x > b.x;
                if (a.y != b.y) return a.y > b.y;
                return a.z > b.z;
            }
            public MinimapElevationRibbonKey(Vector3 a, Vector3 b, bool wall)
            {
                A = new Vector3Int(Mathf.RoundToInt(a.x * 0.5f),
                    Mathf.RoundToInt(a.y * 0.5f), Mathf.RoundToInt(a.z * 0.5f));
                B = new Vector3Int(Mathf.RoundToInt(b.x * 0.5f),
                    Mathf.RoundToInt(b.y * 0.5f), Mathf.RoundToInt(b.z * 0.5f));
                if (After(A, B)) { Vector3Int tmp = A; A = B; B = tmp; }
                Wall = wall;
            }
            public bool Equals(MinimapElevationRibbonKey other) =>
                A == other.A && B == other.B && Wall == other.Wall;
            public override bool Equals(object obj) =>
                obj is MinimapElevationRibbonKey &&
                    Equals((MinimapElevationRibbonKey)obj);
            public override int GetHashCode()
            {
                unchecked
                {
                    return ((A.GetHashCode() * 397) ^ B.GetHashCode()) *
                        397 ^ (Wall ? 1 : 0);
                }
            }
        }
        private readonly HashSet<MinimapElevationRibbonKey>
            _minimapElevationRibbonKeys =
                new HashSet<MinimapElevationRibbonKey>();
        private int _minimapRenderedFloorContourCount;
        private int _minimapRenderedWallContourCount;
        private bool _minimapExpanded;
        // Isolate future minimap failures so F8, revives, and retries still run.
        private bool _minimapDisabledAfterError;
        private bool _minimapRuntimeActive;
        private const float MinimapNormalSize = 220f;
        private const float MinimapExpandedSize = 336f;

        private const int MaxRenderedMinimapPoints = 6000;
        private const float MinimapRenderRadius = 240f;
        private static readonly float[] MinimapVerticalScanHeights =
            { 2f, 6f, 10f, 14f, 18f, 23f, 28f, 34f };


        // v0.7.6: stable sample grids and staged mesh rebuilds.
        // Avoid re-sampling an unchanged player position every half-second:
        // these casts and the full mesh rebuild are much more expensive than
        // moving the existing minimap mesh with the player each frame.
        private ConfigEntry<float> _minimapNearbyInterval;
        private const float MinimapWideScanInterval = 4.0f;
        // Full mesh rebuilding is more expensive than physics sampling. New
        // samples are retained as dirty until a later, non-scanning frame.
        private const float MinimapVisualRefreshInterval = 0.25f;
        private const float MinimapRescanWhenIdleInterval = 2.25f;
        private const float MinimapNearbyMoveThresholdSqr = 1.5f * 1.5f;
        private RectTransform _minimapHudArrow;
        private float _nextMinimapScanTime;
        private float _nextWideMinimapScanTime;
        private float _nextVerticalMinimapScanTime;
        private float _nextMinimapVisualRefreshTime;
        private bool _minimapMeshDirty;
        private IEnumerator<int> _minimapBuild;
        private MinimapSurfaceRenderer _minimapSurfaceRenderer;
        private float _minimapBuildCpuMs, _minimapWorstSliceMs;
        private Vector3 _minimapBuildPosition;
        private int _minimapMeshBuildCount;
        private float _minimapLastMeshBuildMs;
        private float _minimapWorstMeshBuildMs;
        private float _lastMinimapNearScanAt;
        private Vector3 _lastMinimapNearScanPosition;
        private bool _hasMinimapNearScanPosition;
        private Vector3 _lastMinimapMeshPosition;
        private bool _hasMinimapMeshPosition;
        private HUD _cachedMinimapHud;

        private const float MinimapWorldScale = 0.05f;
        private const float MinimapVerticalScale = 0.08f;
        private static SecondChancePlugin _instance;

        private Run _observedRun;
        private bool _hideRetryButtonForThisDefeat;

        private HGButton _guardedRetryButton;
        private Button.ButtonClickedEvent _originalRetryClick;
        private Button.ButtonClickedEvent _guardedRetryClick;
        private bool _watchRetryButtonForThisDefeat;
        private bool _pendingAutomaticRetry;
        private float _automaticRetryRequestedAt;

        private void Awake()
        {
            _instance = this;
            _unstuckKey = Config.Bind(
                "Unstuck",
                "Key",
                KeyCode.F8,
                "Teleport to your captured stage-start position (single player)."
            );
            Logger.LogInfo("Second Chance " + PluginVersion + " loaded. Minimap defaults on. F5 = interactable radar, F6 = minimap, F8 = unstuck.");
            SceneCatalog.onMostRecentSceneDefChanged += PreloadStageModel;
            StartModelCacheWarmup(); PrepareCode();

            // These toggles are independent. When Minimap/Enabled is false,
            // no minimap HUD, camera, raycasts or terrain mesh are created.
            _minimapEnabled = Config.Bind(
                "Minimap", "Enabled", true,
                "Enable the experimental 3D terrain minimap. On by default; existing saved preference is respected. Toggle with F6."
            );
            _minimapRevealRadius = Config.Bind("Minimap", "RevealRadiusMeters", 256f,
                new ConfigDescription("Persistent terrain and interactable reveal radius. [ decreases / ] increases by 64m while the map is enabled. F9 changes visible zoom.",
                    new AcceptableValueRange<float>(64f,512f)));
            BindWalkableLayerConfig();
            _minimapRadiusDecreaseKey = Config.Bind("Minimap","RadiusDecreaseKey",KeyCode.LeftBracket,"Decrease reveal radius by 64m.");
            _minimapRadiusIncreaseKey = Config.Bind("Minimap","RadiusIncreaseKey",KeyCode.RightBracket,"Increase reveal radius by 64m.");
            _minimapToggleKey = Config.Bind(
                "Minimap", "ToggleKey", KeyCode.F6,
                "Show or completely pause the experimental 3D terrain minimap."
            );
            _radarRevealEnabled = Config.Bind(
                "Interactable Radar", "Enabled", false,
                "Keep native Radar Scanner-style interactable icons visible while enabled (solo/host)."
            );
            _radarToggleKey = Config.Bind(
                "Interactable Radar", "ToggleKey", KeyCode.F5,
                "Toggle Radar Scanner-style interactable markers without using your equipment slot."
            );

            _minimapContourInterval = Config.Bind(
                "Minimap", "ContourInterval", 4f,
                new ConfigDescription("World-space height between contour lines. Every fourth level is a bright major contour.",
                    new AcceptableValueRange<float>(1f, 16f)));

            _minimapNearbyInterval = Config.Bind(
                "Minimap", "NearbyScanIntervalSeconds", 0.55f,
                "Seconds between nearby mapping checks; 0.35 is fastest, 1.25 matches v0.7.4. " +
                "Long-range scanning remains independently throttled."
            );

            _maxStageRetries = Config.Bind(
                "Stage Retry",
                "MaximumRetries",
                2,
                new ConfigDescription("Exactly two stage retries per run.", new AcceptableValueList<int>(2))
            );

            _usedStageRetries = Config.Bind(
                "Internal Retry State",
                "UsedRetries",
                0,
                "Internal counter. Do not edit during a run."
            );

            _trackedRunSeed = Config.Bind(
                "Internal Retry State",
                "RunSeed",
                "",
                "Identifies the run associated with the retry counter."
            );

            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.KingEnderBrine.ProperSave") ||
                !BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("Gorakh.RespawnButton"))
                Logger.LogWarning("[RETRY] ProperSave and RetryButton must both be loaded for stage retries.");

            GlobalEventManager.onCharacterDeathServer += OnCharacterDeath;

            ReviveLibrary.AddCustomRevive(
                CanReviveForTesting,
                OnReviveStarted,
                ReviveLibrary.defaultPendingOnRevives,
                100
            );

            Logger.LogInfo(
                "Second Chance revival test registered."
            );
            StartAutoCheck();
        }



        private void Update()
        {
            _modelWarmPaused = Run.instance != null;
            UpdateFrameCapture();
            if (Run.instance && (!NetworkServer.active || Run.instance.participatingPlayerCount != 1))
            {
                _pendingAutomaticRetry = false;
                _watchRetryButtonForThisDefeat = false;
                ClearStageState();
                return;
            }
            if (!Run.instance)
                _observedRun = null;

            if (Run.instance && Stage.instance &&
                _observedRun != Run.instance)
            {
                _observedRun = Run.instance;

                string currentSeed = Run.instance.seed.ToString();

                if (_trackedRunSeed.Value != currentSeed)
                {
                    _trackedRunSeed.Value = currentSeed;
                    _usedStageRetries.Value = 0;

                    Logger.LogInfo(
                        "[RETRY LIMIT] New run detected. Counter reset."
                    );
                }
                else
                {
                    Logger.LogInfo(
                        "[RETRY LIMIT] Existing run restored. " +
                        "Retries used: " + _usedStageRetries.Value
                    );
                }

                _hideRetryButtonForThisDefeat = false;
                _watchRetryButtonForThisDefeat = false;
                _pendingAutomaticRetry = false;
            }

            if (_watchRetryButtonForThisDefeat)
                GuardRetryButton();

            if (_pendingAutomaticRetry)
                TryAutomaticRetry();

            if (_hideRetryButtonForThisDefeat)
                HideRetryButton();

            // This early version is intentionally restricted to local solo play.
            if (!Run.instance || !Stage.instance)
            {
                ClearStageState();
                return;
            }



            // Stage.instance changes whenever a new stage is loaded.
            if (_currentStage != Stage.instance)
            {
                ClearStageState();
                _currentStage = Stage.instance;
                _stageFirstObservedTime = Time.time;
                LoadMapCache(SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : null);
                StageModelForNewStage(SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : null);
                Logger.LogInfo("New stage detected. Waiting for a safe starting position.");
            }

            LocalUser localUser = LocalUserManager.GetFirstLocalUser();
            if (localUser == null)
            {
                HideOptionalVisuals();
                return;
            }

            CharacterBody body = localUser.cachedBody;
            if (!body)
            {
                HideOptionalVisuals();
                return;
            }

            if (body.master)
                _playerMaster = body.master;

            // Recovery runs first, outside optional visual code and error paths.
            UpdateRecovery(localUser, body);
            long mapTimingStart=_frameCapture!=null && _frameCapture.Sampling?System.Diagnostics.Stopwatch.GetTimestamp():0;
            try
            {
                UpdateOptionalVisuals(localUser, body);
            }
            catch (System.Exception ex)
            {
                _radarRevealEnabled.Value = false;
                _minimapDisabledAfterError = true;
                HideOptionalVisuals();
                Logger.LogError("[VISUALS] Optional visuals disabled; recovery remains active. " + ex);
            }
            finally {RecordMapCpu(mapTimingStart);}
        }

        private void UpdateOptionalVisuals(LocalUser localUser, CharacterBody body)
        {
            EnsureRetryHeartsHud(localUser);
            RefreshRetryHeartsHud();
            SetRetryHeartsHudVisible(true);
            // Recovery input must remain outside the experimental minimap.
            // F5 uses RoR2's own revealed-interactable markers, not raycasts.
            if (!localUser.isUIFocused && Input.GetKeyDown(_radarToggleKey.Value))
            {
                _radarRevealEnabled.Value = !_radarRevealEnabled.Value;
                _nextRadarRefreshTime = 0f;
                if (!_radarRevealEnabled.Value)
                    ClearOwnedRadarMarkers();
                Chat.AddMessage("[Second Chance] Interactable radar: " +
                    (_radarRevealEnabled.Value ? "ON" : "OFF") +
                    " (F5; solo/host only).");
            }

            if (!localUser.isUIFocused && Input.GetKeyDown(_minimapToggleKey.Value))
            {
                _minimapEnabled.Value = !_minimapEnabled.Value;
                _minimapDisabledAfterError = false;
                ApplyMinimapRuntimeState(_minimapEnabled.Value);
                Chat.AddMessage("[Second Chance] Experimental minimap: " +
                    (_minimapEnabled.Value ? "ON" : "OFF") + " (F6).");
            }

            if (_radarRevealEnabled.Value && Time.time >= _nextRadarRefreshTime)
            {
                _nextRadarRefreshTime = Time.time + RadarRefreshInterval;
                try
                {
                    RefreshOwnedRadarMarkers(body);
                }
                catch (System.Exception ex)
                {
                    _radarRevealEnabled.Value = false;
                    ClearOwnedRadarMarkers();
                    Logger.LogError("[RADAR] Disabled after error; recovery controls remain active. " + ex);
                    Chat.AddMessage("[Second Chance] Radar disabled after an error; see BepInEx log.");
                }
            }
            else if (!_radarRevealEnabled.Value && _ownedRadarMarkers.Count > 0)
            {
                ClearOwnedRadarMarkers();
            }

            // Do not merely hide the panel: stop its camera and all scans.
            if (!_minimapEnabled.Value)
                ApplyMinimapRuntimeState(false);

            if (_minimapEnabled.Value && !_minimapDisabledAfterError)
            {
                try
                {
                    EnsureMinimapHud(localUser);
                    PositionMinimapAboveEquipment();
                    EnsureMinimapScene();
                    ApplyMinimapRuntimeState(true);
                    // Not under the stage model map: the grid's cached terrain
                    // pages lay at the model's own heights, and the two fought for
                    // the same pixels as dark stripes (live v0.7.163-0.7.170).
                    _minimapSurfaceRenderer?.Show(_minimapHolographicStyle && _minimapShowFloorLinks && !_modelMapShown);
                    UpdateMinimapLightBoost();

                    // Always use cutaway: no view-mode switching or F6 handler.

                    if (!localUser.isUIFocused)
                    {
                        int radiusStep=(Input.GetKeyDown(_minimapRadiusIncreaseKey.Value)?1:0)-
                            (Input.GetKeyDown(_minimapRadiusDecreaseKey.Value)?1:0);
                        if(radiusStep!=0)
                        {
                            _minimapRevealRadius.Value=Mathf.Clamp(_minimapRevealRadius.Value+radiusStep*64f,64f,512f);
                            _minimapMeshDirty=true;
                            Chat.AddMessage("[Second Chance] Reveal radius: "+_minimapRevealRadius.Value.ToString("F0")+"m. [ / ] adjust; F9/F11 expand and zoom.");
                        }
                    }

                    // F7 compares our stable classic rendering with the holographic
                    // palette, layered terrain outlines, and distance guides.
                    // Never change the scanner or recovery controls in this toggle.
                    if (!localUser.isUIFocused && Input.GetKeyDown(KeyCode.F7))
                    {
                        _minimapHolographicStyle = !_minimapHolographicStyle;
                        _nativeTerrainContours.PauseDiscovery();
                        ApplyMinimapVisualStyle();
                        UpdateMinimapCameraView();
                        RebuildMinimapMesh(body.footPosition);
                        Chat.AddMessage("[Second Chance] Map style: " +
                            (_minimapHolographicStyle ? "Terrain (floors + platform edges)" : "Classic (legacy outlines)"));
                    }

                    // Tilted 3D versus flat top-down map. Facing and layer views
                    // depend on the camera, so rebuild immediately.
                    if (!localUser.isUIFocused && Input.GetKeyDown(_minimapViewAngleKey.Value))
                    {
                        _minimapFlatView.Value = !_minimapFlatView.Value;
                        UpdateMinimapCameraView();
                        _minimapRenderGate.Invalidate();
                        RebuildMinimapMesh(body.footPosition);
                        Chat.AddMessage("[Second Chance] Map view: " + (_minimapFlatView.Value ? "Flat (top-down)" : "Tilted (3D)") +
                            ". Press " + _minimapViewAngleKey.Value + " to switch.");
                    }

                    if (!localUser.isUIFocused && Input.GetKeyDown(_wholeStageKey.Value)) ToggleWholeStage();

                    // Both shortcuts select the same coherent size/zoom state.
                    if (!localUser.isUIFocused && (Input.GetKeyDown(KeyCode.F9) || Input.GetKeyDown(KeyCode.F11)))
                    {
                        SetMinimapView(!_minimapExpanded,body.footPosition);
                        Chat.AddMessage("[Second Chance] Map: "+(_minimapExpanded?"Expanded overview":"Compact close-up"));
                    }
                    // Toggle validated filled floors + links versus the original dots.
                    if (!localUser.isUIFocused && Input.GetKeyDown(KeyCode.F10))
                    {
                        _minimapShowFloorLinks = !_minimapShowFloorLinks;
                        RebuildMinimapMesh(body.footPosition);
                        Chat.AddMessage("[Second Chance] Surfaces: " +
                            (_minimapShowFloorLinks ? "On" : "Off") +
                            " (" + _minimapRenderedPatchCount + " floor triangles, " +
                            _minimapRenderedWidePatchCount + " wide, " +
                            _minimapRenderedWallPatchCount + " wall quads, " +
                            _minimapRenderedWallStripCount + " wall strips)");
                    }

                    if (_minimapRawImage && _minimapTexture &&
                        _minimapRawImage.texture != _minimapTexture)
                    {
                        _minimapRawImage.texture = _minimapTexture;
                    }
                    if (_minimapTranslationPivot && _minimapRotationPivot)
                    {
                        _minimapTranslationPivot.localPosition =
                            -ScaleWorldPoint(body.footPosition);

                        // World north stays fixed; only the HUD arrow follows aim.
                        _minimapRotationPivot.localRotation=Quaternion.identity;
                    }

                    // A saved stage model replaces the whole scan-and-build map
                    // below (v0.7.151): none of it runs while the model draws.
                    PollStageModel();
                    bool stageModelMap = ModelMapActive && _minimapPointsHolder;
                    ShowModelMap(stageModelMap);
                    if (stageModelMap)
                        UpdateModelMap(body.footPosition,
                            !body.characterMotor || body.characterMotor.isGrounded);
                    else
                    {

                    // Wide and wall scans can be expensive. Run at most one of them
                    // this frame, on timers independent of the nearby ground scan.
                    // This spreads out physics work instead of executing all three
                    // scans and a large mesh build together every 1.25 seconds.
                    // A long jump (teleport, stage start) lets the disk cache draw
                    // the new spot before its scan finishes, like at stage load (v0.7.125).
                    if (_hasMapCacheFootPosition && (body.footPosition - _mapCacheFootPosition).sqrMagnitude >= 60f * 60f && _mapCells.Count > 0 && MapCacheEnabled)
                    {
                        _mapCacheEarlyBuild = true;
                        // A build for the old spot would hold the new one back by
                        // seconds (live v0.7.128, Siren's: 3s of the old area).
                        if (_minimapBuild != null) CancelMinimapBuild();
                        _minimapMeshDirty = true; _nextMinimapVisualRefreshTime = 0f;
                        _minimapCatchUpBuilds = MinimapCatchUpBuildCount; // 5ms slices, as after a stage load.
                        _nativeTerrainContours.QueryNow();
                        _mapCacheQuickBuild = true;
                        _mapCacheJumpAt = Time.realtimeSinceStartup;
                        Logger.LogInfo("[MINIMAP] Map cache jump at " + _mapCacheJumpAt.ToString("F2") + "s; cells stored " + _mapCells.Count);
                    }
                    _mapCacheFootPosition = body.footPosition; _hasMapCacheFootPosition = true;
                    // The scan stays at catch-up pace while the cache stands in for it:
                    // repeated early builds used up the catch-up count and left the
                    // Siren's scan loading 10s+ (live v0.7.136).
                    _nativeTerrainContours.CatchUp = _minimapCatchUpBuilds > 0 || (_mapCacheEarlyBuild && _nativeTerrainContours.ScanPending);
                    if (_minimapBuild == null && _minimapHolographicStyle && _nativeTerrainContours.Update(
                        body.footPosition, _minimapContourInterval.Value, _minimapRevealRadius.Value,
                        // Same half-cell margin as BuildGridSurfaces, so rim cells have source faces.
                        (_minimapCamera.orthographicSize>=9f ? MinimapRenderRadius : 145f)+TerrainExploration.CellSize*0.7072f))
                        _minimapMeshDirty = true;
                    bool meshNeedsRefresh = false;
                    // Count new discoveries, not just scan attempts. Repeated casts
                    // over already mapped ground must not trigger a mesh rebuild.
                    int storedBeforeScans = MinimapStorageCount();
                    bool scanThisFrame = false;
                    bool heavyScanThisFrame = false;
                    if (_minimapBuild == null && Time.time >= _nextWideMinimapScanTime)
                    {
                        ScanTerrainIntoMinimap(body.footPosition, 10, 12f, 90f, 500f);
                        _nextWideMinimapScanTime = Time.time + MinimapWideScanInterval * (LegacyScansIdle ? 3f : 1f);
                        // Don't perform a full vertical scan in the same frame.
                        if (_nextVerticalMinimapScanTime <= Time.time)
                            _nextVerticalMinimapScanTime = Time.time + 0.18f;
                        meshNeedsRefresh |= MinimapStorageCount() != storedBeforeScans;
                        scanThisFrame = true;
                        heavyScanThisFrame = true;
                    }
                    else if (_minimapBuild == null && Time.time >= _nextVerticalMinimapScanTime)
                    {
                        // Stable scan centers prevent repeated near-identical wall
                        // hit clouds as the player takes small steps.
                        Vector3 wallScanCenter = new Vector3(
                            Mathf.Round(body.footPosition.x / 8f) * 8f,
                            Mathf.Round(body.footPosition.y / 4f) * 4f,
                            Mathf.Round(body.footPosition.z / 8f) * 8f);
                        ScanVerticalTerrainIntoMinimap(wallScanCenter);
                        _nextVerticalMinimapScanTime = Time.time + MinimapWallScanInterval * (LegacyScansIdle ? 3f : 1f);
                        meshNeedsRefresh |= MinimapStorageCount() != storedBeforeScans;
                        scanThisFrame = true;
                        heavyScanThisFrame = true;
                    }

                    if (_minimapBuild == null && Time.time >= _nextMinimapScanTime)
                    {
                        // A 0.55-second default is >2x as responsive as v0.7.4.
                        // During idle periods, don't recast identical ground grids.
                        float interval = Mathf.Clamp(_minimapNearbyInterval.Value,
                            0.35f, 1.25f);
                        Vector3 scanDelta = body.footPosition - _lastMinimapNearScanPosition;
                        bool changedPosition = !_hasMinimapNearScanPosition ||
                            scanDelta.sqrMagnitude >= MinimapNearbyMoveThresholdSqr;
                        bool idleRescan = !_hasMinimapNearScanPosition ||
                            Time.time - _lastMinimapNearScanAt >=
                                MinimapRescanWhenIdleInterval;

                        if (!heavyScanThisFrame && (changedPosition || idleRescan))
                        {
                            ScanTerrainIntoMinimap(body.footPosition, 4, 4f, 45f, 180f);
                            _lastMinimapNearScanPosition = body.footPosition;
                            _lastMinimapNearScanAt = Time.time;
                            _hasMinimapNearScanPosition = true;
                            meshNeedsRefresh |= MinimapStorageCount() != storedBeforeScans;
                            scanThisFrame = true;
                        }
                        // If a long-range scan ran this frame, retry the nearby
                        // check shortly instead of adding a second physics spike.
                        _nextMinimapScanTime = Time.time +
                            (heavyScanThisFrame ? 0.18f : interval);
                    }

                    // Scans record new geometry immediately, but the expensive full
                    // mesh build is paced by its measured cost, never in a raycast
                    // frame. The translation and heading still update EVERY frame.
                    // Grid style draws ray-scan data only as a fallback where no
                    // collider floor exists. While the last build drew none, new
                    // ray hits cannot change the picture, so they don't trigger a
                    // full rebuild (v0.7.52 power saving).
                    if (meshNeedsRefresh && !LegacyScansIdle)
                        _minimapMeshDirty = true;
                    // Saved cells drawn during the scan are checked by one more
                    // build once it is done, even if nothing else changed.
                    if (_mapCacheDeferred.Count > 0 && _minimapBuild == null && !_nativeTerrainContours.ScanPending)
                        _minimapMeshDirty = true;

                    if (!_minimapMeshDirty &&
                        Time.time >= _nextMinimapVisualRefreshTime)
                    {
                        Vector3 meshDelta = body.footPosition - _lastMinimapMeshPosition;
                        if (_hasMinimapMeshPosition && meshDelta.x * meshDelta.x + meshDelta.z * meshDelta.z >= 60f * 60f)
                            _minimapCatchUpBuilds = MinimapCatchUpBuildCount; // Teleport.
                        _minimapMeshDirty = !_hasMinimapMeshPosition ||
                            meshDelta.x * meshDelta.x + meshDelta.z * meshDelta.z >= 12f * 12f ||
                            Mathf.Abs(meshDelta.y) >= 2f;
                        // Heading changes only the pivot, never world-aligned geometry.
                    }

                    if (_minimapBuild == null && _minimapMeshDirty &&
                        (!_minimapHolographicStyle || MapPresentation.ReadyForTerrain(_nativeTerrainContours.PendingMeshes,_nativeTerrainContours.SurfaceIndexPending,_nativeTerrainContours.PendingSurfaceCells,_nativeTerrainContours.SurfaceCacheWaiting) ||
                            // A saved map of this stage draws before the scan is done (v0.7.124).
                            (_mapCacheEarlyBuild && GridStyle)) &&
                        Time.time >= _nextMinimapVisualRefreshTime && !scanThisFrame)
                    {
                        if (_mapCacheJumpAt > 0f)
                        {
                            Logger.LogInfo("[MINIMAP] Map cache build start +" + (Time.realtimeSinceStartup - _mapCacheJumpAt).ToString("F2") + "s early=" + _mapCacheEarlyBuild +
                                " pending=" + _nativeTerrainContours.ScanPending + " imports=" + _mapCells.Imports);
                            _mapCacheBuildTimed = true;
                        }
                        // Early builds go on, at the normal refresh pace, until the
                        // scan is done: the radar reveal opens the cached cells over
                        // a second or so, and the first build saw none (live v0.7.131).
                        _minimapMeshDirty = false;
                        _minimapBuildPosition = body.footPosition;
                        _minimapBuildCpuMs = 0;
                        _minimapBuild = BuildMinimapMesh(_minimapBuildPosition).GetEnumerator();
                    }
                    AdvanceMinimapBuild();
                    } // end of the scan-and-build map (not used while a stage model draws)
                }
                catch (System.Exception ex)
                {
                    _minimapDisabledAfterError = true;
                    Logger.LogError("[MINIMAP] Disabled after rendering error; F8 and other recovery features remain active. " + ex);
                    ApplyMinimapRuntimeState(false);
                }
            }


        }

        private void LateUpdate()
        {
            if (_mapTestHidden && _minimapCamera) { _minimapCamera.enabled = false; return; }
            if(_minimapEnabled==null || !_minimapEnabled.Value || _minimapDisabledAfterError || !_minimapRawImage || !_minimapCamera) return;
            long mapTimingStart=_frameCapture!=null && _frameCapture.Sampling?System.Diagnostics.Stopwatch.GetTimestamp():0;
            long lateBegan=System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                LocalUser user=LocalUserManager.GetFirstLocalUser();
                if(user!=null && user.cachedBody && user.cachedBody.healthComponent && user.cachedBody.healthComponent.alive)
                {
                    bool sweep=_minimapHolographicStyle;
                    long lap=lateBegan;
                    UpdateFloatingMap(user.cachedBody);
                    UpdateMinimapHeading(user.cachedBody);
                    Lap(0,ref lap);
                    UpdateWholeStage(user.cachedBody);
                    Lap(1,ref lap);
                    // Terrain and routes stay continuous. Only interactable echoes fade.
                    ((MinimapSweepImage)_minimapRawImage).SweepEnabled=false;
                    if(_minimapRadarPulse) _minimapRadarPulse.gameObject.SetActive(sweep);
                    _minimapSurfaceRenderer?.UpdateSweep(_minimapCamera,false);
                    _minimapInteractables.Update(_minimapRawImage,_minimapCamera,_minimapPointsHolder,ScaleMarkerPoint,user.cachedBody,_minimapRevealRadius.Value,
                        _blockOn?InBlock:(System.Func<Vector3,bool>)null,sweep,sweep?_minimapRadarPulse:null);
                    Lap(2,ref lap);
                    // Terrain textures persist between renders. Icons, arrow and
                    // pulse are UI and still update every frame regardless.
                    if (Input.anyKeyDown) _minimapRenderGate.Invalidate();
                    Vector3 pivot = _minimapTranslationPivot ? _minimapTranslationPivot.localPosition : Vector3.zero;
                    bool redraw = _minimapRenderGate.ShouldRender(pivot.x, pivot.y, pivot.z,
                        _minimapCamera.orthographicSize, _minimapSceneVersion, Time.unscaledTime, 0.001f);
                    // Test: redraw only every MapRedrawEvery frames while it moves.
                    if (redraw && MapRedrawEvery > 1 && Time.frameCount % MapRedrawEvery != 0) { redraw = false; _minimapRenderGate.Invalidate(); }
                    // 60 pictures a second are enough: running moves the map a
                    // tenth of a pixel in that time (v0.7.247). Any key draws at once.
                    if (redraw && MapPictureLimit && Time.unscaledTime < _nextMapPicture && !Input.anyKeyDown) { redraw = false; _minimapRenderGate.Invalidate(); }
                    if (redraw && !MapTurn(false)) { redraw = false; _minimapRenderGate.Invalidate(); }
                    if (redraw) _nextMapPicture = Time.unscaledTime + 0.0155f;
                    _minimapCamera.enabled = redraw;
                    RenderPorthole(redraw);
                    Lap(3,ref lap);
                    if (!_minimapRouteFailed)
                    {
                        try { _minimapRouteWindow.Render(_minimapCamera, _minimapRawImage,
                            _minimapSceneRoot.transform, MapElevation.VerticalScale, _minimapHolographicStyle && CutawayWindow, redraw); }
                        catch (System.Exception ex)
                        {
                            _minimapRouteFailed = true;
                            _minimapRouteWindow.Clear();
                            Logger.LogWarning("[MINIMAP] Local route view unavailable; using ordinary map. " + ex);
                        }
                    }
                    _mapCpuLate+=System.Diagnostics.Stopwatch.GetTimestamp()-lateBegan;
                }
                else
                {
                    UpdateWholeStage(null);
                    // Without a living body nothing gates the map; keep the
                    // previous every-frame behavior.
                    _minimapCamera.enabled = true;
                    _minimapRenderGate.Invalidate();
                }
            }
            catch(System.Exception ex)
            {
                _minimapDisabledAfterError=true;
                Logger.LogError("[MINIMAP] Disabled after icon projection error; recovery remains active. "+ex);
                ApplyMinimapRuntimeState(false);
            }
            finally {RecordMapCpu(mapTimingStart);}
        }

        private void UpdateRecovery(LocalUser localUser, CharacterBody body)
        {
            if (_currentBody != body)
            {
                _currentBody = body;
                _groundedTime = 0f;
                _reviveThisDeath = false;

                if (_waitingForRevivedBody &&

                                body.healthComponent &&
                    body.healthComponent.alive)
                {
                    _waitingForRevivedBody = false;

                    body.AddTimedBuff(
                        RoR2Content.Buffs.HiddenInvincibility,
                        3f
                    );

                    Logger.LogInfo(
                        "[REVIVE COMPLETE] New body detected. " +
                        "Applied 3 seconds of invulnerability."
                    );
                }
            }


            // Save the FIRST safely grounded position near the stage start.
            // We never overwrite this point later as the survivor moves.
            if (!_hasSafeStageSpawn && Time.time - _stageFirstObservedTime <= SpawnCaptureWindow)
            {
                CharacterMotor motor = body.characterMotor;
                if (motor && motor.isGrounded)
                {
                    _groundedTime += Time.deltaTime;
                    if (_groundedTime >= RequiredGroundedTime)
                    {
                        _stageSpawnFootPosition = body.footPosition;
                        _hasSafeStageSpawn = true;
                        Logger.LogInfo("Stage starting position saved: " + _stageSpawnFootPosition);
                        Chat.AddMessage("[Second Chance] Safe stage-start position recorded. F8 = unstuck.");
                    }
                }
                else
                {
                    _groundedTime = 0f;
                }
            }

            if (!Input.GetKeyDown(_unstuckKey.Value))
                return;
            Logger.LogInfo(
    "[UNSTUCK INPUT] F8 detected at time " +
    Time.time +
    " | Player position: " + body.footPosition
);
            // Do not activate the shortcut while menus/chat have focus.
            if (localUser.isUIFocused)
                return;

            if (!_hasSafeStageSpawn)
            {
                Chat.AddMessage("[Second Chance] No safe stage-start position recorded yet.");
                return;
            }

            if (!body.healthComponent || !body.healthComponent.alive)
            {
                Chat.AddMessage("[Second Chance] F8 requires a living survivor.");
                return;
            }

            // TeleportHelper is RoR2's own teleport routine. Reposition the
            // survivor, rather than manipulating transform.position directly.
            TeleportHelper.TeleportBody(body, _stageSpawnFootPosition, false);

            // Cancel momentum so a clipped survivor won't immediately fly
            // through the floor again after reaching the spawn point.
            if (body.characterMotor)
                body.characterMotor.velocity = Vector3.zero;

            Chat.AddMessage("[Second Chance] Returned to the stage start.");
            Logger.LogInfo("Unstuck teleport completed.");
        }

        // The custom minimap remains allocated only after the player opts in.
        // Hiding it also turns off the isolated map camera; scanning is skipped
        // entirely by Update while Minimap/Enabled is false.
        private void ApplyMinimapRuntimeState(bool enabled)
        {
            // Called every frame while enabled; only a real transition invalidates.
            if (enabled != _minimapRuntimeActive) { _minimapSceneVersion++; _minimapRenderGate.Invalidate(); }
            if (!enabled) {CancelMinimapBuild();_nativeTerrainContours.PauseDiscovery();}
            if (!enabled && _wholePanel) _wholePanel.SetActive(false);
            if (_minimapPanelObject)
                _minimapPanelObject.SetActive(enabled);
            if (_minimapSceneRoot)
                _minimapSceneRoot.SetActive(enabled);
            if (_minimapCamera)
                _minimapCamera.enabled = enabled;
            if (enabled && !_minimapRuntimeActive)
            {
                _minimapDisabledAfterError = false;
                _minimapMeshDirty = true;
                _nextMinimapVisualRefreshTime = 0f;
                _nextMinimapScanTime = 0f;
            }
            _minimapRuntimeActive = enabled;
        }

        // Native scanner visuals, separately owned: never mutate the private
        // RevealedObject component shared by real equipment and other mods.
        private void RefreshOwnedRadarMarkers(CharacterBody body)
        {
            if (!NetworkServer.active || !body || !body.healthComponent ||
                !body.healthComponent.alive)
            {
                ClearOwnedRadarMarkers();
                return;
            }
            if (_nativeRadarMarkerType == null)
                _nativeRadarMarkerType = typeof(ChestRevealer).GetNestedType(
                    "RevealedObject", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Public) ??
                    throw new System.InvalidOperationException("Native scanner marker type not found.");
            if (!_radarIndicatorPrefab)
                _radarIndicatorPrefab = LegacyResourcesAPI.Load<GameObject>(
                    "Prefabs/PositionIndicators/PoiPositionIndicator");
            if (!_radarIndicatorPrefab)
                throw new System.InvalidOperationException("Native scanner indicator prefab not found.");

            _radarVisibleIds.Clear();
            List<IInteractable> interactables =
                InterfaceInstanceTracker<IInteractable>.GetInstancesList();
            if (interactables == null)
            {
                ClearOwnedRadarMarkers();
                return;
            }
            Vector3 origin = body.corePosition;
            float maxDistanceSq = RadarRevealRadius * RadarRevealRadius;
            for (int i = 0; i < interactables.Count; i++)
            {
                IInteractable interactable = interactables[i];
                MonoBehaviour component = interactable as MonoBehaviour;
                if (!component || !component.isActiveAndEnabled ||
                    !interactable.ShouldShowOnScanner())
                    continue;
                GameObject target = component.gameObject;
                if ((target.transform.position - origin).sqrMagnitude > maxDistanceSq)
                    continue;
                // Yield to native scanner markers without taking ownership.
                if (target.GetComponent(_nativeRadarMarkerType))
                    continue;
                if (!_radarVisibleIds.Add(target.GetInstanceID()))
                    continue;
                if (_ownedRadarMarkers.Exists(m => m && m.targetTransform == target.transform))
                    continue;

                GameObject indicatorObject = Instantiate(_radarIndicatorPrefab,
                    target.transform.position, target.transform.rotation);
                PositionIndicator marker = indicatorObject.GetComponent<PositionIndicator>();
                if (!marker)
                {
                    Destroy(indicatorObject);
                    throw new System.InvalidOperationException("Scanner prefab has no PositionIndicator.");
                }
                // Track before configuring so error cleanup owns partial creation too.
                _ownedRadarMarkers.Add(marker);
                marker.targetTransform = target.transform;
                marker.insideViewObject.GetComponent<SpriteRenderer>().sprite =
                    PingIndicator.GetInteractableIcon(target);
            }
            for (int i = _ownedRadarMarkers.Count - 1; i >= 0; i--)
            {
                PositionIndicator marker = _ownedRadarMarkers[i];
                if (!marker || !marker.targetTransform ||
                    !_radarVisibleIds.Contains(marker.targetTransform.gameObject.GetInstanceID()))
                {
                    DestroyOwnedRadarMarker(marker);
                    _ownedRadarMarkers.RemoveAt(i);
                }
            }
        }

        private void DestroyOwnedRadarMarker(PositionIndicator marker)
        {
            if (!marker)
                return;
            marker.gameObject.SetActive(false);
            Destroy(marker.gameObject);
        }

        private void ClearOwnedRadarMarkers()
        {
            foreach (PositionIndicator marker in _ownedRadarMarkers)
                DestroyOwnedRadarMarker(marker);
            _ownedRadarMarkers.Clear();
            _radarVisibleIds.Clear();
            _nextRadarRefreshTime = 0f;
        }

        private void ClearStageState()
        {
            HideOptionalVisuals();
            if (_mapCells.Scene != null) { SaveMapCache(); _mapCells.Clear(); _mapCacheEarlyBuild = false; }
            _hasMapCacheFootPosition = false;
            _currentStage = null;
            _currentBody = null;
            _hasSafeStageSpawn = false;
            _groundedTime = 0f;
            _stageFirstObservedTime = 0f;
            _stageSpawnFootPosition = Vector3.zero;
            _playerMaster = null;
            _waitingForRevivedBody = false;
            _reviveThisDeath = false;
            try { ClearMinimapPoints(); }
            catch (System.Exception ex) { Logger.LogError("[MINIMAP] Clear failed: " + ex); }
            _nextMinimapScanTime = 0f;
            // Start with close terrain; spread heavier scans out across
            // subsequent frames to avoid a large stage-entry frame spike.
            _nextWideMinimapScanTime = Time.time + 0.85f;
            _nextVerticalMinimapScanTime = Time.time + 1.55f;
            _nextMinimapVisualRefreshTime = 0f;
            _minimapMeshDirty = true;
            _minimapMeshBuildCount = 0;
            _minimapLastMeshBuildMs = 0f;
            _minimapWorstMeshBuildMs = 0f;
            _lastMinimapNearScanAt = 0f;
            _hasMinimapNearScanPosition = false;
            _hasMinimapMeshPosition = false;
            _minimapCatchUpBuilds = MinimapCatchUpBuildCount;
            _wideFloorCellCursor = 0;
        }


        private void OnCharacterDeath(DamageReport report)
        {
            // Only investigate deaths of our own survivor.
            if (!isActiveAndEnabled || !NetworkServer.active || !Run.instance ||
                Run.instance.participatingPlayerCount != 1 ||
                report == null || !_currentBody ||
                report.victimBody != _currentBody)
                return;

            // Read the fatal damage type.
            string damageType = report.damageInfo != null
                ? report.damageInfo.damageType.ToString()
                : "Unknown";

            // Health and shields immediately before the fatal hit.
            float healthBefore = report.combinedHealthBeforeDamage;

            float maxHealth = 0f;
            if (report.victimBody.healthComponent)
                maxHealth =
                    report.victimBody.healthComponent.fullCombinedHealth;

            float damage = report.damageDealt;
            Vector3 position = report.victimBody.footPosition;

            // Special instant-death flag, if exposed in the report.

            bool isVoidDeath = report.damageInfo != null &&
                (report.damageInfo.damageType.damageType
                    & DamageType.VoidDeath) != DamageType.Generic;


            // Possible one-shot: killed from at least 90% health.
            bool nearFullHealth = maxHealth > 0f &&
                healthBefore >= maxHealth * 0.90f;

            bool hugeHit = healthBefore > 0f &&
                damage >= healthBefore;

            string classification;

            if (isVoidDeath)
                classification = "VOID DEATH";
            else if (nearFullHealth && hugeHit)
                classification = "POSSIBLE ONE-SHOT";
            else
                classification = "ORDINARY / UNKNOWN";
            _reviveThisDeath = isVoidDeath ||
    (nearFullHealth && hugeHit);

            Logger.LogInfo(
                "[RECOVERY ROUTE] " +
                (_reviveThisDeath
                    ? "REVIVE IN PLACE"
                    : "RETRY STAGE")
            );


            _pendingAutomaticRetry = false;
            _hideRetryButtonForThisDefeat = false;

            _watchRetryButtonForThisDefeat = !_reviveThisDeath;
            if (!_reviveThisDeath)
            {
                if (_usedStageRetries.Value < _maxStageRetries.Value)
                {
                    _pendingAutomaticRetry = true;
                    _automaticRetryRequestedAt = Time.realtimeSinceStartup;

                    Logger.LogInfo(
                        "[AUTO RETRY] Waiting for RetryButton. " +
                        "Retries remaining: " +
                        (_maxStageRetries.Value - _usedStageRetries.Value)
                    );
                }
                else
                {
                    _hideRetryButtonForThisDefeat = true;

                    Logger.LogInfo(
                        "[RETRY LIMIT] No retries remaining. Run ends."
                    );
                }
            }


            Logger.LogInfo(
                "[DEATH CLASSIFIER] " +
                "Result: " + classification +
                " | Health before: " + healthBefore +
                " | Max health: " + maxHealth +
                " | Fatal damage: " + damage +
                " | Damage type: " + damageType +
                " | Position: " + position
            );


            string killerName = "Unknown / Environment";

            if (report.attackerBody)
            {
                killerName = Util.GetBestBodyName(
                    report.attackerBody.gameObject
                );
            }
            else if (report.attacker)
            {
                killerName = Util.GetBestBodyName(
                    report.attacker
                );
            }

            string inflictorName = "None";

            if (report.damageInfo != null &&
                report.damageInfo.inflictor)
            {
                inflictorName = report.damageInfo.inflictor.name;
            }

            Logger.LogInfo(
                "[DEATH SOURCE] " +
                "Killer: " + killerName +
                " | Inflictor: " + inflictorName +
                " | Void Death: " + isVoidDeath
            );
        }




        private void GuardRetryButton()
        {
            GameEndReportPanelController report =
                UnityEngine.Object.FindObjectOfType<GameEndReportPanelController>();
            if (!report)
                return;
            foreach (HGButton button in report.GetComponentsInChildren<HGButton>(true))
            {
                if (!button || button.name != "RespawnButton" || button == _guardedRetryButton)
                    continue;
                RestoreRetryButton();
                _guardedRetryButton = button;
                _originalRetryClick = button.onClick;
                Button.ButtonClickedEvent originalClick = _originalRetryClick;
                _guardedRetryClick = new Button.ButtonClickedEvent();
                _guardedRetryClick.AddListener(() =>
                {
                    if (!isActiveAndEnabled || !Run.instance || !NetworkServer.active ||
                        Run.instance.participatingPlayerCount != 1)
                        return;
                    if (GetRemainingStageRetries() <= 0)
                    {
                        _hideRetryButtonForThisDefeat = true;
                        HideRetryButton();
                        return;
                    }
                    // Persist before RetryButton replaces the run via ProperSave.
                    _usedStageRetries.Value++;
                    _pendingAutomaticRetry = false;
                    _hideRetryButtonForThisDefeat = GetRemainingStageRetries() == 0;
                    Logger.LogInfo("[RETRY LIMIT] Retry consumed: " + _usedStageRetries.Value + "/2");
                    originalClick.Invoke();
                });
                button.onClick = _guardedRetryClick;
            }
        }

        private void RestoreRetryButton()
        {
            if (_guardedRetryButton && _guardedRetryButton.onClick == _guardedRetryClick)
                _guardedRetryButton.onClick = _originalRetryClick;
            _guardedRetryButton = null;
            _originalRetryClick = null;
            _guardedRetryClick = null;
        }

        private void TryAutomaticRetry()
        {
            if (Time.realtimeSinceStartup -
                _automaticRetryRequestedAt > 15f)
            {
                _pendingAutomaticRetry = false;

                Logger.LogWarning(
                    "[AUTO RETRY] Timed out. Manual retry may be needed."
                );
                return;
            }

            GameEndReportPanelController report =
                UnityEngine.Object.FindObjectOfType<GameEndReportPanelController>();

            if (!report)
                return;

            HGButton[] buttons =
                report.GetComponentsInChildren<HGButton>(true);

            foreach (HGButton button in buttons)
            {
                if (button && button.name == "RespawnButton" &&
                    button.interactable)
                {
                    _pendingAutomaticRetry = false;

                    // The guarded click counts both automatic and manual retries.

                    Logger.LogInfo(
                        "[AUTO RETRY] Activating RetryButton. " +
                        "Retries used before this click: " + _usedStageRetries.Value +
                        "/" + _maxStageRetries.Value
                    );

                    // Invoke RetryButton through the counter guard.

                    button.onClick.Invoke();
                    return;

                }
            }
        }

        private void HideRetryButton()
        {
            GameEndReportPanelController report =
                UnityEngine.Object.FindObjectOfType<GameEndReportPanelController>();

            if (!report)
                return;

            HGButton[] buttons =
                report.GetComponentsInChildren<HGButton>(true);

            foreach (HGButton button in buttons)
            {
                if (button && button.name == "RespawnButton" && (button.interactable || button.gameObject.activeSelf))
                {
                    button.interactable = false;
                    button.gameObject.SetActive(false);

                    Logger.LogInfo(
                        "[RETRY LIMIT] Manual RetryButton disabled."
                    );

                    return;
                }
            }
        }
        private int GetRemainingStageRetries()
        {
            return Mathf.Max(0, _maxStageRetries.Value - _usedStageRetries.Value);
        }

        private void EnsureRetryHeartsHud(LocalUser localUser)
        {
            if (_retryHeartsText)
                return;

            if (!_cachedHud)
            {
                HUD[] huds = UnityEngine.Object.FindObjectsOfType<HUD>();
                foreach (HUD hud in huds)
                {
                    if (hud && hud.localUserViewer == localUser)
                    {
                        _cachedHud = hud;
                        break;
                    }
                }
            }

            if (!_cachedHud)
                return;


            if (!_cachedHud.mainContainer)
                return;

            _retryHeartsObject = new GameObject(
                "SecondChanceRetryHearts",
                typeof(RectTransform)
            );

            RectTransform rect =
                _retryHeartsObject.GetComponent<RectTransform>();

            rect.SetParent(
                _cachedHud.mainContainer.transform,
                false
            );



            // This should place it around the lower-left HUD area,
            // slightly above the health bar.

            // Anchor to the upper-right of the HUD.
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 0.5f);

            // Place just to the right of the stage info box.

            rect.anchoredPosition = new Vector2(-70f, -112f);


            // Small vertical stack area.
            rect.sizeDelta = new Vector2(30f, 70f);

            _retryHeartsText = _retryHeartsObject.AddComponent<TextMeshProUGUI>();

            _retryHeartsText.fontSize = 20f;
            _retryHeartsText.alignment = TextAlignmentOptions.Center;
            _retryHeartsText.enableWordWrapping = false;
            _retryHeartsText.raycastTarget = false;
            _retryHeartsText.lineSpacing = -20f;

        }


        private void RefreshRetryHeartsHud()
        {
            if (!_retryHeartsText)
                return;

            int remaining = GetRemainingStageRetries();
            int max = Mathf.Max(1, _maxStageRetries.Value);

            string hearts = "";

            for (int i = 0; i < max; i++)
            {
                if (i > 0)
                    hearts += "\n";

                if (i < remaining)
                    hearts += "<color=#ff5f7a>\u2665</color>";
                else
                    hearts += "<color=#555555>\u2665</color>";
            }

            _retryHeartsText.text = hearts;
        }


        private void SetRetryHeartsHudVisible(bool visible)
        {
            if (_retryHeartsObject)
                _retryHeartsObject.SetActive(visible);
        }
        private readonly Vector3[] _currencyCorners=new Vector3[4];
        private void IncludeCurrencyRect(RectTransform rect,RectTransform parent,ref float left,ref float right,ref float bottom)
        {
            if(!rect || !rect.gameObject.activeInHierarchy) return;
            Canvas sourceCanvas=rect.GetComponentInParent<Canvas>();
            Canvas targetCanvas=parent.GetComponentInParent<Canvas>();
            Camera sourceCamera=sourceCanvas && sourceCanvas.renderMode!=RenderMode.ScreenSpaceOverlay ? sourceCanvas.rootCanvas.worldCamera : null;
            Camera targetCamera=targetCanvas && targetCanvas.renderMode!=RenderMode.ScreenSpaceOverlay ? targetCanvas.rootCanvas.worldCamera : null;
            rect.GetWorldCorners(_currencyCorners);
            foreach(var corner in _currencyCorners)
            {
                // SpringCanvas tilts the currency row in depth. Project onto
                // the screen before finding the flat minimap parent's bounds.
                Vector2 local;
                if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent,
                    RectTransformUtility.WorldToScreenPoint(sourceCamera,corner),targetCamera,out local)) continue;
                left=Mathf.Min(left,local.x);right=Mathf.Max(right,local.x);bottom=Mathf.Min(bottom,local.y);
            }
        }
        private Transform _minimapSkillAnchorRoot;
        private SkillIcon[] _minimapSkillAnchors;
        private EquipmentIcon[] _minimapEquipmentAnchors;
        private float _nextMinimapAnchorLookup;
        private float _minimapEquipmentCentreError,_minimapEquipmentGap;
        private string _minimapEquipmentAnchor;
        private void PositionMinimapAboveEquipment()
        {
            if(!_minimapPanelObject || !_cachedMinimapHud || !_cachedMinimapHud.mainContainer) return;
            var panel=_minimapPanelObject.GetComponent<RectTransform>();
            var parent=panel.parent as RectTransform;
            if(!parent) return;
            Transform root=_cachedMinimapHud.mainContainer.transform;
            if(_minimapSkillAnchorRoot!=root || (_minimapSkillAnchors==null || _minimapSkillAnchors.Length==0 || _minimapEquipmentAnchors==null || _minimapEquipmentAnchors.Length==0) && Time.unscaledTime>=_nextMinimapAnchorLookup)
            {
                _minimapSkillAnchorRoot=root;
                _minimapSkillAnchors=root.GetComponentsInChildren<SkillIcon>(true);
                _minimapEquipmentAnchors=root.GetComponentsInChildren<EquipmentIcon>(true);
                _nextMinimapAnchorLookup=Time.unscaledTime+1f;
            }
            float right=float.MinValue,top=float.MinValue;
            Canvas targetCanvas=parent.GetComponentInParent<Canvas>();
            Camera targetCamera=targetCanvas && targetCanvas.renderMode!=RenderMode.ScreenSpaceOverlay?targetCanvas.rootCanvas.worldCamera:null;
            foreach(var skill in _minimapSkillAnchors)
            {
                if(!skill || !skill.gameObject.activeInHierarchy) continue;
                var rect=skill.transform as RectTransform;
                if(!rect) continue;
                Canvas sourceCanvas=rect.GetComponentInParent<Canvas>();
                Camera sourceCamera=sourceCanvas && sourceCanvas.renderMode!=RenderMode.ScreenSpaceOverlay?sourceCanvas.rootCanvas.worldCamera:null;
                rect.GetWorldCorners(_currencyCorners);
                foreach(var corner in _currencyCorners)
                {
                    Vector2 local;
                    if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent,
                        RectTransformUtility.WorldToScreenPoint(sourceCamera,corner),targetCamera,out local)) continue;
                    right=Mathf.Max(right,local.x);top=Mathf.Max(top,local.y);
                }
            }
            float equipmentCentre=float.MinValue,equipmentTop=float.MinValue;
            foreach(var equipment in _minimapEquipmentAnchors)
            {
                if(!equipment || !equipment.gameObject.activeInHierarchy || equipment.displayAlternateEquipment)continue;
                var rect=equipment.iconImage ? equipment.iconImage.rectTransform : equipment.asyncIconImage ? equipment.asyncIconImage.transform as RectTransform : equipment.transform as RectTransform;if(!rect)continue;
                Canvas sourceCanvas=rect.GetComponentInParent<Canvas>();
                Camera sourceCamera=sourceCanvas && sourceCanvas.renderMode!=RenderMode.ScreenSpaceOverlay?sourceCanvas.rootCanvas.worldCamera:null;
                rect.GetWorldCorners(_currencyCorners);float left=float.MaxValue,edge=float.MinValue,iconTop=float.MinValue;
                foreach(var corner in _currencyCorners)
                {
                    Vector2 local;
                    if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent,
                        RectTransformUtility.WorldToScreenPoint(sourceCamera,corner),targetCamera,out local))continue;
                    left=Mathf.Min(left,local.x);edge=Mathf.Max(edge,local.x);iconTop=Mathf.Max(iconTop,local.y);
                }
                if(edge!=float.MinValue && (left+edge)*0.5f>equipmentCentre){equipmentCentre=(left+edge)*0.5f;equipmentTop=iconTop;_minimapEquipmentAnchor=equipment.name;}
            }
            // Center over equipment when space permits; expanded maps stay
            // fully inside the right edge instead of extending off-screen.
            if(equipmentCentre!=float.MinValue){right=equipmentCentre+panel.rect.width*0.5f;top=equipmentTop;}
            // Right-side fallback also keeps the drone/teammate list clear while
            // the ability HUD is still constructing. Real skill bounds take over.
            if(right==float.MinValue){right=parent.rect.xMax-24f;top=parent.rect.yMin+116f;}
            float x=Mathf.Clamp(right-panel.rect.width,parent.rect.xMin+8f,Mathf.Max(parent.rect.xMin+8f,parent.rect.xMax-panel.rect.width-8f));
            float y=Mathf.Clamp(top+6f+panel.rect.height,parent.rect.yMin+panel.rect.height+8f,parent.rect.yMax-8f);
            panel.anchoredPosition=new Vector2(x-parent.rect.xMin,y-parent.rect.yMax);
            _minimapEquipmentCentreError=equipmentCentre==float.MinValue?float.NaN:x+panel.rect.width*0.5f-equipmentCentre;
            _minimapEquipmentGap=equipmentTop==float.MinValue?float.NaN:y-panel.rect.height-equipmentTop;
        }

        private void EnsureMinimapHud(LocalUser localUser)
        {
            if (_minimapRawImage)
                return;

            if (!_cachedMinimapHud)
            {
                HUD[] huds = UnityEngine.Object.FindObjectsOfType<HUD>();
                foreach (HUD hud in huds)
                {
                    if (hud && hud.localUserViewer == localUser)
                    {
                        _cachedMinimapHud = hud;
                        break;
                    }
                }
            }

            if (!_cachedMinimapHud || !_cachedMinimapHud.mainContainer)
                return;

            _minimapPanelObject = new GameObject(
                "SecondChanceMinimapPanel",
                typeof(RectTransform),
                typeof(MinimapRadarFrame)
            );

            RectTransform panelRect =
                _minimapPanelObject.GetComponent<RectTransform>();

            panelRect.SetParent(_cachedMinimapHud.mainContainer.transform, false);

            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);

            // Above the right-side abilities; projected live bounds refine this fallback.
            panelRect.anchoredPosition = new Vector2(0f, -170f);
            panelRect.sizeDelta = MinimapPanelSize(_minimapExpanded);

            _minimapPanelObject.GetComponent<MinimapRadarFrame>().raycastTarget=false;
            // A canvas of its own: the radar beam moves every frame, and each time
            // the game put its whole HUD together again (v0.7.291).
            var hudCanvas = panelRect.GetComponentInParent<Canvas>(); if (hudCanvas) _minimapPanelObject.layer = hudCanvas.gameObject.layer; // or the HUD's camera passes it by
            _minimapPanelObject.AddComponent<Canvas>();

            GameObject rawObject = new GameObject(
                "SecondChanceMinimapRawImage",
                typeof(RectTransform),
                typeof(MinimapSweepImage)
            );

            RectTransform rawRect =
                rawObject.GetComponent<RectTransform>();

            rawRect.SetParent(panelRect, false);
            rawRect.anchorMin = new Vector2(0f, 0f);
            rawRect.anchorMax = new Vector2(1f, 1f);
            rawRect.offsetMin = new Vector2(4f, 4f);
            rawRect.offsetMax = new Vector2(-4f, -4f);

            _minimapRawImage = rawObject.GetComponent<RawImage>();
            _minimapRawImage.raycastTarget = false;
            _minimapRawImage.color=new Color(1f,1f,1f,_minimapOpacity!=null?_minimapOpacity.Value:0.9f);
            var pulseMask=new GameObject("SecondChanceRadarPulseMask",typeof(RectTransform),typeof(RectMask2D),typeof(RawImage),typeof(Mask));
            _blockBeamMask=pulseMask.GetComponent<RawImage>();_blockBeamMask.raycastTarget=false;_blockBeamMask.enabled=false;
            var beamMask=pulseMask.GetComponent<Mask>();beamMask.showMaskGraphic=false;beamMask.enabled=false;
            var maskRect=pulseMask.GetComponent<RectTransform>();maskRect.SetParent(rawRect,false);
            maskRect.anchorMin=Vector2.zero;maskRect.anchorMax=Vector2.one;maskRect.offsetMin=Vector2.zero;maskRect.offsetMax=Vector2.zero;
            var pulseObject=new GameObject("SecondChanceRadarPulse",typeof(RectTransform),typeof(MinimapRadarPulse));
            var pulseRect=pulseObject.GetComponent<RectTransform>();pulseRect.SetParent(maskRect,false);
            pulseRect.anchorMin=Vector2.zero;pulseRect.anchorMax=Vector2.one;pulseRect.offsetMin=Vector2.zero;pulseRect.offsetMax=Vector2.zero;
            _minimapRadarPulse=pulseObject.GetComponent<MinimapRadarPulse>();_minimapRadarPulse.raycastTarget=false;
            var playerArrow=new GameObject("SecondChancePlayerHudArrow",typeof(RectTransform),typeof(MinimapPlayerArrow));
            var arrowRect=playerArrow.GetComponent<RectTransform>();_minimapHudArrow=arrowRect;arrowRect.SetParent(rawRect,false);
            arrowRect.anchorMin=arrowRect.anchorMax=new Vector2(0.5f,0.5f);arrowRect.anchoredPosition=Vector2.zero;
            arrowRect.sizeDelta=new Vector2(40,40);playerArrow.GetComponent<MinimapPlayerArrow>().raycastTarget=false;
        }
        private void SetMinimapView(bool expanded,Vector3 position)
        {
            _minimapExpanded=expanded;
            if(_minimapPanelObject){var rect=_minimapPanelObject.GetComponent<RectTransform>();if(rect)rect.sizeDelta=MinimapPanelSize(expanded);}
            if(_minimapCamera)_minimapCamera.orthographicSize=MapPresentation.ViewZoom(expanded);
            PositionMinimapAboveEquipment();
            RebuildMinimapMesh(position);
        }
        private Vector2 MinimapPanelSize(bool expanded)
        {
            float size=(expanded?MinimapExpandedSize:MinimapNormalSize)*(_blockOn?(expanded?1.32f:1.5f):1f);
            return new Vector2(size,size);
        }

        private void EnsureMinimapScene()
        {
            if (_minimapCamera)
                return;

            _minimapSceneRoot = new GameObject("SecondChanceMinimapSceneRoot");

            // Keep the miniature map far away from the playable level.
            _minimapSceneRoot.transform.position = new Vector3(0f, -10000f, 0f);

            // Preserve it between stage transitions.
            DontDestroyOnLoad(_minimapSceneRoot);

            _minimapRotationPivot = new GameObject(
                "SecondChanceMinimapRotationPivot"
            ).transform;
            _minimapRotationPivot.SetParent(_minimapSceneRoot.transform, false);

            _minimapTranslationPivot = new GameObject(
                "SecondChanceMinimapTranslationPivot"
            ).transform;
            _minimapTranslationPivot.SetParent(_minimapRotationPivot, false);

            _minimapPointsHolder = new GameObject(
                "SecondChanceMinimapPointsHolder"
            ).transform;
            _minimapPointsHolder.SetParent(_minimapTranslationPivot, false);

            _minimapMesh = new Mesh();
            _minimapMesh.name = "SecondChanceTerrainMesh";
            // 6,000 quads use fewer than 65,535 vertices, but this provides
            // headroom for future density increases without index overflows.
            _minimapMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            _minimapMesh.MarkDynamic();

            MeshFilter terrainFilter =
                _minimapPointsHolder.gameObject.AddComponent<MeshFilter>();

            terrainFilter.sharedMesh = _minimapMesh;

            MeshRenderer terrainRenderer =
                _minimapPointsHolder.gameObject.AddComponent<MeshRenderer>();

            Shader terrainShader = Shader.Find("Hopoo Games/Deferred/Standard");
            if (!terrainShader)
            {
                Logger.LogError("[MINIMAP] Could not find the terrain shader.");
                return;
            }

            // Each material is one elevation/terrain type. RoR2's shader
            // already renders material colors reliably (unlike untested vertex colors).
            Color[] terrainColors =
            {
                new Color(0.12f, 0.52f, 0.82f, 1f), // Ground below player
                new Color(0.23f, 0.90f, 0.94f, 1f), // Ground at player height
                new Color(0.63f, 0.91f, 0.88f, 1f), // Ground above player
                new Color(0.10f, 0.32f, 0.51f, 1f), // Wall below player
                new Color(0.13f, 0.53f, 0.59f, 1f), // Wall at player height
                new Color(0.36f, 0.68f, 0.68f, 1f), // Wall above player
                new Color(0.10f, 0.40f, 0.53f, 1f), // Linked floor below
                new Color(0.13f, 0.56f, 0.62f, 1f), // Linked floor level
                new Color(0.38f, 0.66f, 0.65f, 1f), // Linked floor above
                new Color(0.11f, 0.37f, 0.55f, 1f), // Filled floor below
                new Color(0.13f, 0.55f, 0.59f, 1f), // Filled floor level
                new Color(0.41f, 0.69f, 0.65f, 1f), // Filled floor above
                new Color(0.10f, 0.27f, 0.39f, 1f), // Wall surface below
                new Color(0.12f, 0.39f, 0.45f, 1f), // Wall surface level
                new Color(0.29f, 0.54f, 0.53f, 1f), // Wall surface above
                new Color(0.24f, 0.94f, 0.99f, 1f), // Exposed floor contours
                new Color(0.64f, 0.98f, 0.88f, 1f), // Wall upper rim contours
                new Color(0.24f, 0.94f, 0.99f, 1f), // Unused in classic mode
                new Color(0.64f, 0.98f, 0.88f, 1f), // Unused in classic mode
                new Color(0.18f, 0.35f, 0.45f, 1f), // Upper slab (not used in Classic)
                new Color(0.15f, 0.56f, 0.58f, 1f)  // Shelter (not used in Classic)
            };
            // RoR2's shader resolver throws when requesting the stripped
            // built-in "Unlit/Color" shader. Use the already-proven shader.
            for (int i = 0; i < _minimapTerrainMaterials.Length; i++)
            {
                _minimapClassicPalette[i] = i<terrainColors.Length?terrainColors[i]:ElevationColor(i);
                _minimapTerrainMaterials[i] = new Material(terrainShader);
            }
            terrainRenderer.sharedMaterials = _minimapTerrainMaterials;
            _minimapSurfaceRenderer=new MinimapSurfaceRenderer(_minimapPointsHolder,_minimapTerrainMaterials);
            ApplyMinimapVisualStyle();

            terrainRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;

            terrainRenderer.receiveShadows = false;

            // A flat arrow remains legible at either HUD size and points
            // toward screen-up regardless of terrain rotation. It uses the
            // same proven shader as the old yellow cube.
            _minimapPlayerMarker = new GameObject("SecondChanceMinimapPlayerArrow");
            _minimapPlayerMarker.transform.SetParent(
                _minimapSceneRoot.transform, false);
            _minimapPlayerMarker.transform.localPosition =
                new Vector3(0f, 0.85f, 0.35f);
            _minimapPlayerMarker.transform.localScale = Vector3.one * 0.90f;
            _minimapPlayerMarker.transform.localRotation =
                Quaternion.Euler(0f, -45f, 0f);

            _minimapMarkerMesh = new Mesh();
            _minimapMarkerMesh.name = "SecondChancePlayerArrowMesh";
            _minimapMarkerMesh.vertices = new Vector3[]
            {
                new Vector3(-0.14f, 0f, -0.62f), // shaft back left
                new Vector3( 0.14f, 0f, -0.62f), // shaft back right
                new Vector3(-0.14f, 0f,  0.18f), // shaft front left
                new Vector3( 0.14f, 0f,  0.18f), // shaft front right
                new Vector3(-0.48f, 0f,  0.18f), // arrowhead left
                new Vector3( 0.00f, 0f,  0.92f), // arrowhead tip
                new Vector3( 0.48f, 0f,  0.18f)  // arrowhead right
            };
            // Double-sided: the player's direction remains visible even
            // when the inspection camera is steeply tilted.
            _minimapMarkerMesh.triangles = new int[]
            {
                0, 1, 3, 0, 3, 2, 3, 1, 0, 2, 3, 0,
                4, 6, 5, 5, 6, 4
            };
            // Shared upward normals avoid cancellation between the two
            // triangle windings, which could otherwise make the arrow black.
            _minimapMarkerMesh.normals = new Vector3[]
            {
                Vector3.up, Vector3.up, Vector3.up, Vector3.up,
                Vector3.up, Vector3.up, Vector3.up
            };
            _minimapMarkerMesh.RecalculateBounds();
            MeshFilter markerFilter =
                _minimapPlayerMarker.AddComponent<MeshFilter>();
            markerFilter.sharedMesh = _minimapMarkerMesh;
            MeshRenderer markerRenderer =
                _minimapPlayerMarker.AddComponent<MeshRenderer>();
            markerRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            markerRenderer.receiveShadows = false;
            _minimapMarkerMaterial = new Material(terrainShader);
            _minimapMarkerMaterial.color = new Color(1f, 0.85f, 0.2f, 1f);
            markerRenderer.sharedMaterial = _minimapMarkerMaterial;
            _minimapPlayerMarker.SetActive(false); // The HUD arrow remains visible through upper layers.

            // Static world-unit distance rings give the hologram a readable
            // spatial reference. They are centered on the player, not on an
            // arbitrary scene position, and use the same verified shader.
            CreateMinimapRadarGuides(terrainShader);

            GameObject cameraObject = new GameObject("SecondChanceMinimapCamera");
            cameraObject.transform.SetParent(_minimapSceneRoot.transform, false);

            _minimapCamera = cameraObject.AddComponent<Camera>();
            _minimapCamera.orthographic = true;
            _minimapCamera.orthographicSize = MapPresentation.ViewZoom(_minimapExpanded);
            _minimapCamera.clearFlags = CameraClearFlags.SolidColor;
            _minimapCamera.backgroundColor = new Color(0.045f, 0.05f, 0.055f, 0.92f);
            _minimapCamera.nearClipPlane = 0.1f;
            _minimapCamera.farClipPlane = 200f;
            // The stage's baked occluders do not apply to the miniature: with them
            // whole pages next to the survivor went missing on Distant Roost (v0.7.195).
            _minimapCamera.useOcclusionCulling = false;
            _minimapCamera.allowHDR = false;
            _minimapCamera.allowMSAA = true;

            // Fixed cutaway view; scans retain all discovered terrain.
            UpdateMinimapCameraView();

            // Higher-resolution texture: sharper at the same HUD size and
            // still useful when the panel is expanded with F11.
            _minimapTexture = new RenderTexture(
                512, 512, 24, RenderTextureFormat.ARGB32);
            _minimapTexture.name = "SecondChanceMinimap512";
            _minimapTexture.filterMode = FilterMode.Bilinear;
            _minimapTexture.wrapMode = TextureWrapMode.Clamp;
            _minimapTexture.useMipMap = false;
            _minimapTexture.antiAliasing = 4;
            if (!_minimapTexture.Create())
            {
                Logger.LogWarning("[MINIMAP] MSAA unavailable, retrying without it.");
                _minimapTexture.antiAliasing = 1;
                if (!_minimapTexture.Create())
                    Logger.LogError("[MINIMAP] Failed to create render texture.");
            }

            _minimapCamera.targetTexture = _minimapTexture;

            if (_minimapRawImage)
                _minimapRawImage.texture = _minimapTexture;
        }
        // These are ordinary material colors, not shader-dependent alpha.
        // No Shader.Find calls happen when the style is changed at runtime.
        private float _minimapFloorEmission=0.25f;
        // The map is lit by the stage's own light: on Bazaar (light 0.03) and
        // Commencement's outer ring (0.05) it sank to near black, against
        // 0.4-1.05 on other stages. Light below MinimapLightTarget is made up
        // by a fill light of the minimap's own, switched on only while the
        // minimap camera draws (lights are gathered after onPreCull), so the
        // stage itself never sees it. (Material emission had no effect.)
        private const float MinimapLightTarget = 0.6f;
        private float _minimapLightBoost, _minimapStageLight = float.NaN, _nextMinimapLightCheck;
        private Light _minimapFillLight;
        private bool _minimapLightHooks;
        private string _minimapLightScene;
        private void UpdateMinimapLightBoost()
        {
            if (!_minimapLightHooks && _minimapCamera)
            {
                _minimapLightHooks = true;
                var go = new GameObject("SecondChanceMinimapFillLight");
                go.transform.SetParent(_minimapSceneRoot.transform, false);
                go.transform.rotation = Quaternion.Euler(60f, 30f, 0f);
                _minimapFillLight = go.AddComponent<Light>();
                _minimapFillLight.type = LightType.Directional;
                _minimapFillLight.shadows = LightShadows.None;
                _minimapFillLight.renderMode = LightRenderMode.ForcePixel;
                _minimapFillLight.color = Color.white;
                _minimapFillLight.enabled = false;
                Camera.onPreCull += MinimapFillLightOn;
                Camera.onPostRender += MinimapFillLightOff;
            }
            // A new stage is measured at once so the last stage's boost never carries over.
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (scene != _minimapLightScene) { _minimapLightScene = scene; _nextMinimapLightCheck = 0f; StartLightProbe(); }
            if (LightProbeRuns) { ProbeMinimapLight(); return; }
            if (Time.unscaledTime < _nextMinimapLightCheck) return;
            _nextMinimapLightCheck = Time.unscaledTime + 3f;
            _minimapStageLight = StageLightLevel();
            float boost = Mathf.Round(Mathf.Max(0f, MinimapLightTarget - _minimapStageLight) * 20f) / 20f;
            if (Mathf.Abs(boost - _minimapLightBoost) < 0.01f) return;
            _minimapLightBoost = boost;
            if (_minimapFillLight) _minimapFillLight.intensity = boost / Mathf.Sin(60f * Mathf.Deg2Rad);
            _minimapSceneVersion++;
        }
        private float _mapShadows = -1f; private long _mapCameraBegan; 
        // Below 50 frames a second every picture of the maps fell into every
        // frame, dearest just when a big fight needs the time. Then they take
        // turns: the big map one frame, the minimap the next (v0.7.285).
        private bool _mapTakeTurns = true;
        private bool MapTurn(bool big) => !_mapTakeTurns || Time.smoothDeltaTime < 0.02f || _holoState != HoloState.Open || Time.frameCount % 2 == 0 == big;
        private void MinimapFillLightOn(Camera cam)
        {
            if (cam && cam == _minimapCamera)
            {
                _mapCameraBegan = System.Diagnostics.Stopwatch.GetTimestamp();
                if (_mapTakeTurns) { _mapShadows = QualitySettings.shadowDistance; QualitySettings.shadowDistance = 0f; }
            }
            if (cam && (cam == _minimapCamera || cam == _lightProbeCamera || cam == _wholeCamera) && _minimapFillLight && _minimapLightBoost > 0f) _minimapFillLight.enabled = true;
            if (cam && cam == _wholeCamera)
            {
                // Cyan light from behind the model gives it its glowing edges.
                if (!_holoRimLight)
                {
                    var go = new GameObject("SecondChanceHoloRimLight"); go.transform.SetParent(_minimapSceneRoot.transform, false);
                    _holoRimLight = go.AddComponent<Light>(); _holoRimLight.type = LightType.Directional; _holoRimLight.shadows = LightShadows.None;
                    _holoRimLight.renderMode = LightRenderMode.ForceVertex; _holoRimLight.color = new Color(0.25f, 0.85f, 1f); _holoRimLight.intensity = 0.55f;
                }
                _holoRimLight.transform.rotation = Quaternion.LookRotation(-cam.transform.forward + Vector3.down * 0.2f); _holoRimLight.enabled = true;
            }
        }
        private void MinimapFillLightOff(Camera cam)
        {
            if (cam && cam == _minimapCamera)
            {
                if (_mapShadows >= 0f) { QualitySettings.shadowDistance = _mapShadows; _mapShadows = -1f; }
                if (_mapCameraBegan != 0) _mapCpuPart[6] += System.Diagnostics.Stopwatch.GetTimestamp() - _mapCameraBegan;
            }
            if (cam && (cam == _minimapCamera || cam == _lightProbeCamera || cam == _wholeCamera) && _minimapFillLight) _minimapFillLight.enabled = false;
            if (_holoRimLight) _holoRimLight.enabled = false;
        }
        // Ambient probe brightness plus each directional light on level ground.
        private static float StageLightLevel()
        {
            var sh = RenderSettings.ambientProbe;
            float light = Mathf.Max(0f, 0.2126f * sh[0, 0] + 0.7152f * sh[1, 0] + 0.0722f * sh[2, 0]);
            foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>())
                if (l && l.isActiveAndEnabled && l.type == LightType.Directional)
                    light += l.intensity * l.color.grayscale * Mathf.Max(0f, -l.transform.forward.y);
            return light;
        }
        private void ApplyMinimapVisualStyle()
        {
            _minimapSceneVersion++;
            Color[] colors = _minimapHolographicStyle
                ? MinimapHolographicPalette : _minimapClassicPalette;
            for (int i = 0; i < _minimapTerrainMaterials.Length; i++)
            {
                Material material = _minimapTerrainMaterials[i];
                if (material)
                {
                    Color tint=i<colors.Length?colors[i]:ElevationColor(i);
                    material.color = tint;
                    // Same proven shader; optional supported emission keeps contour
                    // cores readable without introducing another shader lookup.
                    bool contour = _minimapHolographicStyle && (i >= 15 && i <= 18 || MapElevation.IsContour(i));
                    bool floor = _minimapHolographicStyle && MapElevation.IsFill(i);
                    bool dim = _minimapHolographicStyle && MapElevation.IsDimFill(i);
                    if (material.HasProperty("_EmColor"))
                        material.SetColor("_EmColor", contour || floor || dim ? tint : Color.black);
                    // Fills glow most at the survivor's own height so "where am I"
                    // reads at a glance; other levels' fills barely glow.
                    float emphasis = floor || dim ? MapElevation.Emphasis(i - (floor ? MapElevation.FillMaterial : MapElevation.DimFillMaterial)).Emission : 1f;
                    if (material.HasProperty("_EmPower"))
                        material.SetFloat("_EmPower", contour ? 1f : floor ? _minimapFloorEmission * emphasis :
                            dim ? _minimapFloorEmission * 0.25f : 0f);
                }
            }
            if (_minimapRadarObject)
                _minimapRadarObject.SetActive(false);
        }

        private static Color ElevationColor(int material)
        {
            bool contour=MapElevation.IsContour(material);
            bool dim=MapElevation.IsDimFill(material);
            int band=material-(contour?MapElevation.ContourMaterial:dim?MapElevation.DimFillMaterial:MapElevation.FillMaterial);
            float t=band/(float)(MapElevation.Bands-1);
            var tint=MapElevation.Tint(t,contour);
            float value=(dim?MapElevation.DimValue:1f)*(contour?1f:MapElevation.Emphasis(band).Value);
            return new Color(Mathf.Min(1f,tint.R*value),Mathf.Min(1f,tint.G*value),Mathf.Min(1f,tint.B*value),1f);
        }

        // Range guides are a separate, tiny mesh; their vertices never get
        // added to our large terrain buffers, and they aren't raycast targets.
        // 30/60/105 world-unit rings -> 1.5/3/5.25 miniature-map units.
        private void CreateMinimapRadarGuides(Shader knownShader)
        {
            _minimapRadarObject = new GameObject("SecondChanceRadarGuides");
            _minimapRadarObject.transform.SetParent(
                _minimapSceneRoot.transform, false);

            MeshFilter filter = _minimapRadarObject.AddComponent<MeshFilter>();
            MeshRenderer renderer = _minimapRadarObject.AddComponent<MeshRenderer>();
            _minimapRadarMesh = new Mesh();
            _minimapRadarMesh.name = "SecondChanceRadarRings";
            var vertices = new List<Vector3>(3 * 72 * 4);
            var triangles = new List<int>(3 * 72 * 12);
            var normals = new List<Vector3>(3 * 72 * 4);

            float[] radii = { 1.5f, 3.0f, 5.25f };
            const int segments = 72;
            const float halfWidth = 0.008f;
            const float level = 0.025f;
            for (int ring = 0; ring < radii.Length; ring++)
            {
                float radius = radii[ring];
                for (int segment = 0; segment < segments; segment++)
                {
                    float a0 = segment * Mathf.PI * 2f / segments;
                    float a1 = (segment + 1) * Mathf.PI * 2f / segments;
                    int start = vertices.Count;
                    vertices.Add(new Vector3(
                        Mathf.Cos(a0) * (radius - halfWidth), level,
                        Mathf.Sin(a0) * (radius - halfWidth)));
                    vertices.Add(new Vector3(
                        Mathf.Cos(a0) * (radius + halfWidth), level,
                        Mathf.Sin(a0) * (radius + halfWidth)));
                    vertices.Add(new Vector3(
                        Mathf.Cos(a1) * (radius + halfWidth), level,
                        Mathf.Sin(a1) * (radius + halfWidth)));
                    vertices.Add(new Vector3(
                        Mathf.Cos(a1) * (radius - halfWidth), level,
                        Mathf.Sin(a1) * (radius - halfWidth)));
                    for (int n = 0; n < 4; n++)
                        normals.Add(Vector3.up);
                    triangles.Add(start); triangles.Add(start + 1);
                    triangles.Add(start + 2);
                    triangles.Add(start); triangles.Add(start + 2);
                    triangles.Add(start + 3);
                    triangles.Add(start + 2); triangles.Add(start + 1);
                    triangles.Add(start);
                    triangles.Add(start + 3); triangles.Add(start + 2);
                    triangles.Add(start);
                }
            }
            _minimapRadarMesh.SetVertices(vertices);
            _minimapRadarMesh.SetNormals(normals);
            _minimapRadarMesh.SetTriangles(triangles, 0);
            _minimapRadarMesh.RecalculateBounds();
            filter.sharedMesh = _minimapRadarMesh;
            _minimapRadarMaterial = new Material(knownShader);
            _minimapRadarMaterial.color =
                new Color(0.065f, 0.23f, 0.29f, 1f);
            renderer.sharedMaterial = _minimapRadarMaterial;
            renderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _minimapRadarObject.SetActive(false);
        }

        private void UpdateMinimapCameraView()
        {
            if (!_minimapCamera || !_minimapSceneRoot)
                return;
            // Keep world +Z (north) up and +X (east) right, either at a fixed
            // tilted pitch or straight down (same 36.9-unit distance and clip range).
            if (_minimapFlatView != null && _minimapFlatView.Value)
            {
                _minimapCamera.transform.localPosition = new Vector3(0f, 36.9f, 0f);
                _minimapCamera.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                return;
            }
            _minimapCamera.transform.localPosition =
                new Vector3(0f, 28f, -24f);
            _minimapCamera.transform.LookAt(_minimapSceneRoot.transform.position);
        }

        private void UpdateMinimapHeading(CharacterBody body)
        {
            if(!_minimapHudArrow || !_minimapCamera || !_minimapPointsHolder)return;
            Vector3 aim=body.inputBank?body.inputBank.aimDirection:body.transform.forward;aim.y=0;
            Matrix4x4 view=_minimapCamera.projectionMatrix*_minimapCamera.worldToCameraMatrix*_minimapPointsHolder.localToWorldMatrix;
            Vector3 screen=view.MultiplyVector(ScaleWorldPoint(aim));
            if(MapPresentation.TryHeading(screen.x,screen.y,out float degrees))
                _minimapHudArrow.localRotation=Quaternion.Euler(0,0,degrees);
        }
        private RadarRevealProjection MinimapRevealProjection()
        {
            Matrix4x4 view=_minimapCamera.projectionMatrix*_minimapCamera.worldToCameraMatrix*_minimapPointsHolder.localToWorldMatrix;
            Vector3 x=view.MultiplyVector(Vector3.right*MinimapWorldScale);
            Vector3 z=view.MultiplyVector(Vector3.forward*MinimapWorldScale);
            return new RadarRevealProjection(x.x,x.y,z.x,z.y,Time.unscaledTime);
        }

        // A cutaway removes reconstructed walls on the camera-facing
        // side of the player, leaving the far-side basin contours visible.
        // It does not erase fog-of-war discoveries or alter scanning.
        private bool HideMinimapWallAt(Vector3 worldCenter, Vector3 playerPosition)
        {
            if (!_minimapCamera || !_minimapRotationPivot)
                return false;
            Vector3 relative = ScaleWorldPoint(worldCenter - playerPosition);
            Vector3 rotated = _minimapRotationPivot.localRotation * relative;
            Vector3 cameraDirection = _minimapCamera.transform.localPosition;
            cameraDirection.y = 0f;
            cameraDirection.Normalize();
            // Small dead zone around the player prevents the entire nearby
            // wall network from blinking when crossing the center plane.
            return Vector3.Dot(rotated, cameraDirection) > 0.35f;
        }

        private Vector3 ScaleWorldPoint(Vector3 worldPoint)
        {
            return new Vector3(
                worldPoint.x * MinimapWorldScale,
                worldPoint.y * (_minimapHolographicStyle ? MapElevation.VerticalScale : MinimapVerticalScale),
                worldPoint.z * MinimapWorldScale
            );
        }

        private Vector3Int GetTerrainPointKey(Vector3 point)
        {
            return new Vector3Int(
                Mathf.RoundToInt(point.x * 2f),
                Mathf.RoundToInt(point.y * 2f),
                Mathf.RoundToInt(point.z * 2f)
            );
        }




        // The lowest confirmed walkable sample per 6m horizontal column.
        // Used ONLY for local overhang visibility; it never invents geometry.
        private const float MinimapColumnSize = 6f;
        private readonly Dictionary<Vector2Int, Vector3> _minimapLowestWalkableByColumn =
            new Dictionary<Vector2Int, Vector3>();
        private readonly Dictionary<Vector2Int, Vector3> _minimapHighestWalkableByColumn =
            new Dictionary<Vector2Int, Vector3>();
        private int _minimapMutedOverheadPatches;
        private int _minimapHighlightedUnderpassPatches;
        private int _minimapUnderpassSamples;
        private readonly HashSet<int> _minimapUnderpassPointIndices =
            new HashSet<int>();
        private int _minimapHiddenRoofPatches;
        private int _minimapHiddenRoofDots;

        private Vector2Int MinimapColumnKey(Vector3 point)
        {
            return new Vector2Int(
                Mathf.FloorToInt(point.x / MinimapColumnSize),
                Mathf.FloorToInt(point.z / MinimapColumnSize));
        }

        // Distinguish two REAL discovered walkable heights in the same
        // horizontal region. This only affects the display palette, never
        // creates geometry, modifies fog-of-war or changes physics scans.
        // Sampling both roof and ground in a column lets us draw the walkable
        // underpass in teal and the slab overhead as a quieter blue shape.
        private int GetMinimapOverhangLayer(Vector3 surface,
            float playerElevation)
        {
            Vector2Int column = MinimapColumnKey(surface);
            for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 1; z++)
                {
                    Vector2Int candidate = new Vector2Int(
                        column.x + x, column.y + z);
                    Vector3 lower, upper;
                    if (!_minimapLowestWalkableByColumn.TryGetValue(candidate,
                            out lower) ||
                        !_minimapHighestWalkableByColumn.TryGetValue(candidate,
                            out upper))
                        continue;
                    if (upper.y - lower.y < 10f ||
                        // Once the player climbs onto the upper walkway, it is
                        // no longer a ceiling; use ordinary elevation colors.
                        playerElevation > upper.y - 5f ||
                        playerElevation < lower.y - 16f)
                        continue;
                    float betweenX = upper.x - lower.x;
                    float betweenZ = upper.z - lower.z;
                    if (betweenX * betweenX + betweenZ * betweenZ > 7f * 7f)
                        continue;
                    float nearestX = surface.x - lower.x;
                    float nearestZ = surface.z - lower.z;
                    if (nearestX * nearestX + nearestZ * nearestZ > 7.5f * 7.5f)
                        continue;
                    if (Mathf.Abs(surface.y - lower.y) < 4.5f)
                        return 1; // Walkable lower path, beneath the roof.
                    if (Mathf.Abs(surface.y - upper.y) < 4.5f)
                        return 2; // Overhead structure, to be visually subdued.
                }
            return 0;
        }

        // Hide only the overhead surfaces close to the player, and only
        // after observing a distinct lower walkable surface underneath.
        // This prevents hiding a high platform just because it is elevated.
        private bool HideMinimapOverhangAt(Vector3 surface, Vector3 player)
        {
            float dx = surface.x - player.x;
            float dz = surface.z - player.z;
            if (dx * dx + dz * dz > 40f * 40f ||
                surface.y < player.y + 6f)
                return false;

            Vector2Int column = MinimapColumnKey(surface);
            for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 1; z++)
                {
                    Vector3 lower;
                    if (!_minimapLowestWalkableByColumn.TryGetValue(
                            new Vector2Int(column.x + x, column.y + z),
                            out lower))
                        continue;

                    float xDist = lower.x - surface.x;
                    float zDist = lower.z - surface.z;
                    if (xDist * xDist + zDist * zDist > 8f * 8f)
                        continue;
                    if (lower.y > player.y + 4f ||
                        lower.y < player.y - 16f ||
                        lower.y > surface.y - 5f)
                        continue;
                    return true;
                }
            return false;
        }

        // Validate expected floor elevation from just above its own level.
        // A second ray from higher up handles irregular slopes, while the
        // low ray allows verification under a separate overhead roof.
        private bool ConfirmMinimapFloor(Vector3 expected, float highY,
            float tolerance, float minNormalY, int worldMask,
            Vector3 referenceNormal)
        {
            RaycastHit hit;
            for (int pass = 0; pass < 2; pass++)
            {
                float originY = pass == 0 ? expected.y + 2.0f : highY;
                float length = pass == 0 ? 7f : 32f;
                Vector3 origin = new Vector3(expected.x, originY, expected.z);
                if (!Physics.Raycast(origin, Vector3.down, out hit, length,
                        worldMask, QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.normal.y < minNormalY ||
                    Vector3.Dot(hit.normal, referenceNormal) < 0.75f ||
                    Mathf.Abs(hit.point.y - expected.y) > tolerance)
                    continue;
                return true;
            }
            return false;
        }

        private int AddMinimapPoint(Vector3 worldPoint, Vector3 surfaceNormal)
        {
            Vector3Int key = GetTerrainPointKey(worldPoint);
            int existingIndex;
            if (_minimapPointIndices.TryGetValue(key, out existingIndex))
                return existingIndex;

            int index = _minimapWorldPoints.Count;
            _minimapPointIndices.Add(key, index);
            _minimapWorldPoints.Add(worldPoint);
            _minimapSurfaceNormals.Add(
                surfaceNormal.sqrMagnitude > 0.0001f
                    ? surfaceNormal.normalized
                    : Vector3.up
            );
            if (surfaceNormal.y >= 0.73f)
            {
                Vector2Int column = MinimapColumnKey(worldPoint);
                Vector3 lowest;
                if (!_minimapLowestWalkableByColumn.TryGetValue(column,
                        out lowest) || worldPoint.y < lowest.y)
                    _minimapLowestWalkableByColumn[column] = worldPoint;
                Vector3 highest;
                if (!_minimapHighestWalkableByColumn.TryGetValue(column,
                        out highest) || worldPoint.y > highest.y)
                    _minimapHighestWalkableByColumn[column] = worldPoint;
            }
            return index;
        }

        // Connect only immediate grid neighbors, with a physics check at
        // their midpoint to avoid drawing a false bridge over empty space.
        private void TryAddMinimapFloorLink(int a, int b, int worldMask)
        {
            if (a < 0 || b < 0 || a == b)
                return;

            int first = Mathf.Min(a, b);
            int second = Mathf.Max(a, b);
            ulong key = ((ulong)(uint)first << 32) | (uint)second;
            if (_minimapFloorLinkKeys.Contains(key))
                return;

            Vector3 p0 = _minimapWorldPoints[a];
            Vector3 p1 = _minimapWorldPoints[b];
            Vector3 n0 = _minimapSurfaceNormals[a];
            Vector3 n1 = _minimapSurfaceNormals[b];

            if (n0.y < 0.73f || n1.y < 0.73f ||
                Vector3.Dot(n0, n1) < 0.78f)
                return;

            float dx = p1.x - p0.x;
            float dz = p1.z - p0.z;
            float horizontalDistance = Mathf.Sqrt(dx * dx + dz * dz);
            if (horizontalDistance < 1f || horizontalDistance > 5.1f ||
                Mathf.Abs(p1.y - p0.y) > 3.5f)
                return;

            Vector3 midpoint = (p0 + p1) * 0.5f;
            if (!ConfirmMinimapFloor(midpoint,
                    Mathf.Max(p0.y, p1.y) + 7f,
                    1.7f, 0.7f, worldMask, (n0 + n1).normalized))
                return;

            _minimapFloorLinkKeys.Add(key);
            _minimapFloorLinks.Add(new MinimapFloorLink(first, second));
        }

        private bool HasMinimapFloorLink(int a, int b)
        {
            if (a < 0 || b < 0 || a == b)
                return false;
            int first = Mathf.Min(a, b);
            int second = Mathf.Max(a, b);
            ulong key = ((ulong)(uint)first << 32) | (uint)second;
            return _minimapFloorLinkKeys.Contains(key);
        }

        // A gap-free 4-corner cell provides two candidate floor triangles.
        // Test each triangle's center and diagonal using raycasts. If these
        // checks fail (cliff, overhead platform, hole), leave the cell open.
        private void TryAddMinimapFloorPatch(int a, int b, int c,
            int worldMask, Vector3 cellCenter)
        {
            if (a < 0 || b < 0 || c < 0 || a == b || b == c || a == c)
                return;

            MinimapFloorPatch patch = new MinimapFloorPatch(a, b, c);
            if (_minimapFloorPatchKeys.Contains(patch))
                return;

            Vector3 p0 = _minimapWorldPoints[a];
            Vector3 p1 = _minimapWorldPoints[b];
            Vector3 p2 = _minimapWorldPoints[c];
            Vector3 n0 = _minimapSurfaceNormals[a];
            Vector3 n1 = _minimapSurfaceNormals[b];
            Vector3 n2 = _minimapSurfaceNormals[c];

            if (n0.y < 0.73f || n1.y < 0.73f || n2.y < 0.73f ||
                Vector3.Dot(n0, n1) < 0.78f ||
                Vector3.Dot(n0, n2) < 0.78f ||
                Vector3.Dot(n1, n2) < 0.78f)
                return;

            float maxY = Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y));
            float minY = Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y));
            if (maxY - minY > 3.5f)
                return;

            Vector3 centroid = (p0 + p1 + p2) / 3f;
            for (int i = 0; i < 2; i++)
            {
                Vector3 position = i == 0 ? centroid : cellCenter;
                if (!ConfirmMinimapFloor(position, maxY + 7f,
                        1.5f, 0.70f, worldMask,
                        (n0 + n1 + n2).normalized))
                    return;
            }

            if (_minimapFloorPatchKeys.Add(patch))
            {
                _minimapFloorPatches.Add(patch);
                RegisterMinimapStoredFloorPatch(patch);
            }
        }

        // Check five support points across a coarse 12-unit cell. The world
        // raycast MUST match its interpolated elevation, or a hole, ledge,
        // second platform, or abrupt rock face is left unfilled.
        private bool ValidateWideFloorSample(Vector3 expected, float topY,
            Vector3 referenceNormal, int worldMask)
        {
            return ConfirmMinimapFloor(expected, topY + 12f,
                1.6f, 0.73f, worldMask, referenceNormal);
        }

        // World-aligned broad scans collect 12-unit cells at range.
        // Never join them based on corner proximity alone: four edge
        // midpoints and the center must actually be supported by terrain.
        private void TryAddWideMinimapFloorCell(int[,] grid,
            int x, int z, int worldMask)
        {
            int a = grid[x, z] - 1;
            int b = grid[x + 1, z] - 1;
            int c = grid[x + 1, z + 1] - 1;
            int d = grid[x, z + 1] - 1;
            if (a < 0 || b < 0 || c < 0 || d < 0 ||
                a == b || b == c || c == d || d == a || a == c || b == d)
                return;

            MinimapFloorPatch first = new MinimapFloorPatch(a, b, c, true);
            MinimapFloorPatch second = new MinimapFloorPatch(a, c, d, true);
            if (_minimapFloorPatchKeys.Contains(first) &&
                _minimapFloorPatchKeys.Contains(second))
                return;

            Vector3 p0 = _minimapWorldPoints[a];
            Vector3 p1 = _minimapWorldPoints[b];
            Vector3 p2 = _minimapWorldPoints[c];
            Vector3 p3 = _minimapWorldPoints[d];
            Vector3 n0 = _minimapSurfaceNormals[a];
            Vector3 n1 = _minimapSurfaceNormals[b];
            Vector3 n2 = _minimapSurfaceNormals[c];
            Vector3 n3 = _minimapSurfaceNormals[d];

            // A wide cell spanning a sudden elevation change is unsafe.
            if (n0.y < 0.78f || n1.y < 0.78f ||
                n2.y < 0.78f || n3.y < 0.78f)
                return;
            Vector3 avgNormal = (n0 + n1 + n2 + n3).normalized;
            if (Vector3.Dot(n0, avgNormal) < 0.86f ||
                Vector3.Dot(n1, avgNormal) < 0.86f ||
                Vector3.Dot(n2, avgNormal) < 0.86f ||
                Vector3.Dot(n3, avgNormal) < 0.86f)
                return;

            float top = Mathf.Max(Mathf.Max(p0.y, p1.y),
                                  Mathf.Max(p2.y, p3.y));
            float bottom = Mathf.Min(Mathf.Min(p0.y, p1.y),
                                     Mathf.Min(p2.y, p3.y));
            // Coarse cells cover 12m per edge. The old fixed 6m cap
            // rejected ordinary smooth hills and left isolated flat islands.
            // Scale the height span to this cell; all five independent support
            // raycasts below must still agree with the interpolated surface.
            float diagonalSpan = Mathf.Max(
                new Vector2(p2.x - p0.x, p2.z - p0.z).magnitude,
                new Vector2(p3.x - p1.x, p3.z - p1.z).magnitude);
            float heightLimit = _minimapHolographicStyle
                ? Mathf.Max(6f, diagonalSpan * 0.8f) : 6f;
            if (top - bottom > heightLimit)
                return;

            // Adjacent points are 12 world units apart. Each expected
            // point lies on an edge or in the center of that one cell.
            if (!ValidateWideFloorSample((p0 + p1) * 0.5f,
                    top, avgNormal, worldMask) ||
                !ValidateWideFloorSample((p1 + p2) * 0.5f,
                    top, avgNormal, worldMask) ||
                !ValidateWideFloorSample((p2 + p3) * 0.5f,
                    top, avgNormal, worldMask) ||
                !ValidateWideFloorSample((p3 + p0) * 0.5f,
                    top, avgNormal, worldMask) ||
                !ValidateWideFloorSample((p0 + p1 + p2 + p3) * 0.25f,
                    top, avgNormal, worldMask))
                return;

            if (_minimapFloorPatchKeys.Add(first))
            {
                _minimapFloorPatches.Add(first);
                RegisterMinimapStoredFloorPatch(first);
                _minimapStoredWidePatchCount++;
            }
            if (_minimapFloorPatchKeys.Add(second))
            {
                _minimapFloorPatches.Add(second);
                RegisterMinimapStoredFloorPatch(second);
                _minimapStoredWidePatchCount++;
            }
        }

        // Near and distant floor patches use separate depth offsets, so the
        // higher-resolution surface remains visible over an overlapping wide patch.
        // This is tinted, opaque geometry for now; shader transparency can
        // be tested separately after confirming in-game shape correctness.
        private void AppendMinimapFloorPatch(MinimapFloorPatch patch,
            int band, int specialMaterial = -1)
        {
            Vector3 offset = Vector3.down * (_minimapHolographicStyle ? 0.12f : (patch.IsWide ? 0.085f : 0.025f));
            Vector3 a = ScaleWorldPoint(_minimapWorldPoints[patch.A]) + offset;
            Vector3 b = ScaleWorldPoint(_minimapWorldPoints[patch.B]) + offset;
            Vector3 c = ScaleWorldPoint(_minimapWorldPoints[patch.C]) + offset;
            Vector3 faceNormal = Vector3.Cross(b - a, c - a);
            if (faceNormal.sqrMagnitude < 0.000001f)
                return;

            int start = _minimapVertices.Count;
            _minimapVertices.Add(a);
            _minimapVertices.Add(b);
            _minimapVertices.Add(c);

            Vector3 surfaceNormal =
                (_minimapSurfaceNormals[patch.A] +
                 _minimapSurfaceNormals[patch.B] +
                 _minimapSurfaceNormals[patch.C]).normalized;
            for (int i = 0; i < 3; i++)
                _minimapNormals.Add(surfaceNormal);
            _minimapUVs.Add(Vector2.zero);
            _minimapUVs.Add(Vector2.right);
            _minimapUVs.Add(Vector2.up);

            List<int> tris = _minimapTriangles[
                specialMaterial >= 0 ? specialMaterial : band + 9];
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start + 2); tris.Add(start + 1); tris.Add(start);
        }

        // Wall validation is performed in actual world coordinates.
        // Each quad connects two neighboring azimuths at adjacent scan heights.
        private bool ValidateMinimapWallSupport(Vector3 expected,
            Vector3 outwardNormal, int worldMask)
        {
            RaycastHit hit;
            if (!Physics.Raycast(expected + outwardNormal * 3.5f,
                    -outwardNormal, out hit, 7f, worldMask,
                    QueryTriggerInteraction.Ignore))
                return false;

            return Mathf.Abs(hit.normal.y) < 0.62f &&
                   Vector3.Dot(hit.normal, outwardNormal) >= 0.78f &&
                   Vector3.Distance(hit.point, expected) < 1.75f;
        }

        private void TryAddMinimapWallPatch(int a, int b, int c, int d,
            int worldMask)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0 ||
                a == b || a == c || a == d || b == c || b == d || c == d)
                return;

            MinimapWallPatch patch = new MinimapWallPatch(a, b, c, d);
            if (_minimapWallPatchKeys.Contains(patch))
                return;

            Vector3 p0 = _minimapWorldPoints[a];
            Vector3 p1 = _minimapWorldPoints[b];
            Vector3 p2 = _minimapWorldPoints[c];
            Vector3 p3 = _minimapWorldPoints[d];
            Vector3 n0 = _minimapSurfaceNormals[a];
            Vector3 n1 = _minimapSurfaceNormals[b];
            Vector3 n2 = _minimapSurfaceNormals[c];
            Vector3 n3 = _minimapSurfaceNormals[d];

            // Only genuine near-vertical, consistently oriented faces.
            if (Mathf.Abs(n0.y) > 0.55f || Mathf.Abs(n1.y) > 0.55f ||
                Mathf.Abs(n2.y) > 0.55f || Mathf.Abs(n3.y) > 0.55f)
                return;
            Vector3 normal = (n0 + n1 + n2 + n3).normalized;
            if (normal.sqrMagnitude < 0.5f ||
                Vector3.Dot(n0, normal) < 0.88f ||
                Vector3.Dot(n1, normal) < 0.88f ||
                Vector3.Dot(n2, normal) < 0.88f ||
                Vector3.Dot(n3, normal) < 0.88f)
                return;

            // Adjacent angles must land on the same wall, not opposite
            // sides of a canyon or unrelated pieces in the same direction.
            Vector2 p0xz = new Vector2(p0.x, p0.z);
            Vector2 p1xz = new Vector2(p1.x, p1.z);
            Vector2 p2xz = new Vector2(p2.x, p2.z);
            Vector2 p3xz = new Vector2(p3.x, p3.z);
            float bottomWidth = Vector2.Distance(p0xz, p1xz);
            float topWidth = Vector2.Distance(p3xz, p2xz);
            if (bottomWidth < 1f || topWidth < 1f ||
                bottomWidth > 13f || topWidth > 13f)
                return;

            float leftHeight = Mathf.Abs(p3.y - p0.y);
            float rightHeight = Mathf.Abs(p2.y - p1.y);
            if (leftHeight < 2f || rightHeight < 2f ||
                leftHeight > 16f || rightHeight > 16f ||
                Mathf.Abs(p1.y - p0.y) > 5f ||
                Mathf.Abs(p2.y - p3.y) > 5f)
                return;

            Vector3 center = (p0 + p1 + p2 + p3) * 0.25f;
            if (Mathf.Abs(Vector3.Dot(p0 - center, normal)) > 1.4f ||
                Mathf.Abs(Vector3.Dot(p1 - center, normal)) > 1.4f ||
                Mathf.Abs(Vector3.Dot(p2 - center, normal)) > 1.4f ||
                Mathf.Abs(Vector3.Dot(p3 - center, normal)) > 1.4f)
                return;

            // Verify the center and both horizontal edges are real wall,
            // rather than filling open space between valid endpoint hits.
            if (!ValidateMinimapWallSupport(center, normal, worldMask) ||
                !ValidateMinimapWallSupport((p0 + p1) * 0.5f,
                    normal, worldMask) ||
                !ValidateMinimapWallSupport((p3 + p2) * 0.5f,
                    normal, worldMask))
                return;

            if (_minimapWallPatchKeys.Add(patch))
                _minimapWallPatches.Add(patch);
        }

        private void AppendMinimapWallPatch(MinimapWallPatch patch, int band)
        {
            Vector3 n = (_minimapSurfaceNormals[patch.A] +
                         _minimapSurfaceNormals[patch.B] +
                         _minimapSurfaceNormals[patch.C] +
                         _minimapSurfaceNormals[patch.D]).normalized;
            Vector3 offset = n * 0.012f;
            int start = _minimapVertices.Count;
            _minimapVertices.Add(ScaleWorldPoint(_minimapWorldPoints[patch.A]) + offset);
            _minimapVertices.Add(ScaleWorldPoint(_minimapWorldPoints[patch.B]) + offset);
            _minimapVertices.Add(ScaleWorldPoint(_minimapWorldPoints[patch.C]) + offset);
            _minimapVertices.Add(ScaleWorldPoint(_minimapWorldPoints[patch.D]) + offset);
            for (int i = 0; i < 4; i++)
                _minimapNormals.Add(n);
            _minimapUVs.Add(Vector2.zero);
            _minimapUVs.Add(Vector2.right);
            _minimapUVs.Add(Vector2.one);
            _minimapUVs.Add(Vector2.up);

            List<int> tris = _minimapTriangles[12 + band];
            // Both windings: visible as the isometric view rotates.
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
            tris.Add(start + 2); tris.Add(start + 1); tris.Add(start);
            tris.Add(start + 3); tris.Add(start + 2); tris.Add(start);
        }

        // More resilient than a four-corner quad: reconstruct a narrow wall
        // segment between consecutive heights at the same angular sample.
        // Only use it if 3 independently cast rays confirm continuous wall.
        private static ulong MinimapWallEdgeKey(int a, int b)
        {
            int first = Mathf.Min(a, b);
            int second = Mathf.Max(a, b);
            return ((ulong)(uint)first << 32) | (uint)second;
        }

        // Counts edges from *rendered* floor patches, not all stored patches.
        // The perimeter edges occur once; interior shared edges occur twice.
        private void RegisterMinimapFloorContourEdge(int a, int b)
        {
            ulong key = MinimapWallEdgeKey(a, b);
            int count;
            _minimapContourEdgeCounts.TryGetValue(key, out count);
            _minimapContourEdgeCounts[key] = count + 1;
        }

        // Stored mesh topology persists across render-budget decisions.
        // Shared edges are interior even if one neighbor is omitted this frame.
        private void RegisterMinimapStoredFloorPatch(MinimapFloorPatch patch)
        {
            RegisterMinimapStoredFloorEdge(patch.A, patch.B);
            RegisterMinimapStoredFloorEdge(patch.B, patch.C);
            RegisterMinimapStoredFloorEdge(patch.C, patch.A);
        }

        private void RegisterMinimapStoredFloorEdge(int a, int b)
        {
            ulong key = MinimapWallEdgeKey(a, b);
            int count;
            _minimapStoredFloorEdgeCounts.TryGetValue(key, out count);
            _minimapStoredFloorEdgeCounts[key] = count + 1;
        }

        private bool IsValidMinimapSilhouetteEdge(ulong edgeKey, int renderedCount)
        {
            if (renderedCount != 1)
                return false;
            int storedCount;
            if (!_minimapStoredFloorEdgeCounts.TryGetValue(
                    edgeKey, out storedCount) || storedCount != 1)
                return false;
            int a = (int)(edgeKey >> 32);
            int b = (int)(edgeKey & 0xFFFFFFFFUL);
            if (!_minimapSupportedBoundaryVertices.Contains(a) &&
                !_minimapSupportedBoundaryVertices.Contains(b))
                return false;
            Vector3 delta = _minimapWorldPoints[a] - _minimapWorldPoints[b];
            // Never outline extremely short jitter edges or huge bridges.
            float lengthSquared = delta.sqrMagnitude;
            return lengthSquared >= 3.5f * 3.5f &&
                lengthSquared <= 18f * 18f;
        }

        // Render one small double-sided ribbon offset toward the map camera.
        // Only uses raycast-confirmed surface vertices; never joins arbitrary dots.
        private void AppendMinimapContour(int a, int b, int submesh,
            float width, float offset = 0.085f)
        {
            Vector3 p0 = ScaleWorldPoint(_minimapWorldPoints[a]);
            Vector3 p1 = ScaleWorldPoint(_minimapWorldPoints[b]);
            Vector3 delta = p1 - p0;
            if (delta.sqrMagnitude < 0.00005f)
                return;

            Vector3 direction = delta.normalized;
            Vector3 faceNormal = (_minimapSurfaceNormals[a] +
                                  _minimapSurfaceNormals[b]).normalized;
            if (faceNormal.sqrMagnitude < 0.2f)
                faceNormal = Vector3.up;
            Vector3 sideways = Vector3.Cross(direction, faceNormal);
            if (sideways.sqrMagnitude < 0.0001f)
                sideways = Vector3.Cross(direction, Vector3.up);
            if (sideways.sqrMagnitude < 0.0001f)
                return;
            sideways = sideways.normalized * width;

            // Offset after scaling so outlines sit just above opaque surfaces.
            Vector3 elevation = faceNormal * offset;
            p0 += elevation;
            p1 += elevation;
            int start = _minimapVertices.Count;
            _minimapVertices.Add(p0 - sideways);
            _minimapVertices.Add(p0 + sideways);
            _minimapVertices.Add(p1 + sideways);
            _minimapVertices.Add(p1 - sideways);
            for (int i = 0; i < 4; i++)
                _minimapNormals.Add(faceNormal);
            _minimapUVs.Add(Vector2.zero);
            _minimapUVs.Add(Vector2.right);
            _minimapUVs.Add(Vector2.one);
            _minimapUVs.Add(Vector2.up);
            List<int> triangles = _minimapTriangles[submesh];
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
            triangles.Add(start + 2); triangles.Add(start + 1); triangles.Add(start);
            triangles.Add(start + 3); triangles.Add(start + 2); triangles.Add(start);
        }

        // Layer contours are interpolated strictly INSIDE validated triangles
        // and wall faces. No nearest-neighbor connection or physics shortcut.
        // All elevations are absolute world multiples, so contours do not
        // crawl up/down the cliff while the survivor changes altitude.
        private static bool TryMinimapLevelCrossing(Vector3 a, Vector3 b,
            float level, out Vector3 point)
        {
            point = Vector3.zero;
            if (!((a.y < level && b.y >= level) ||
                  (b.y < level && a.y >= level)))
                return false;
            float difference = b.y - a.y;
            if (Mathf.Abs(difference) < 0.001f)
                return false;
            point = Vector3.Lerp(a, b, (level - a.y) / difference);
            return true;
        }

        // Build a small, double-sided topographic stripe, with offsets to
        // prevent z-fighting. Reuse the shaders/materials already proven in
        // 0.6.8.1; don't request Unity's stripped built-in shaders.
        private bool AppendMinimapElevationRibbon(Vector3 worldA,
            Vector3 worldB, Vector3 worldNormal, bool wall, bool major)
        {
            Vector3 p0 = ScaleWorldPoint(worldA);
            Vector3 p1 = ScaleWorldPoint(worldB);
            Vector3 delta = p1 - p0;
            // Very short strokes create shimmer/crosshatching without
            // communicating an actual elevation band.
            if ((worldA - worldB).sqrMagnitude < 2.25f ||
                delta.sqrMagnitude < 0.00008f)
                return false;
            MinimapElevationRibbonKey key =
                new MinimapElevationRibbonKey(worldA, worldB, wall);
            // Neighboring scans can contribute virtually identical strokes.
            // Keep only one copy of a line at a given world-space location.
            if (!_minimapElevationRibbonKeys.Add(key))
                return false;
            Vector3 normal = worldNormal.normalized;
            if (normal.sqrMagnitude < 0.25f)
                return false;
            Vector3 sideways = Vector3.Cross(delta.normalized, normal);
            if (sideways.sqrMagnitude < 0.0001f)
                return false;
            // Minor tiers are intentionally fine; major levels stand out.
            float width = wall
                ? (major ? 0.023f : 0.010f)
                : (major ? 0.021f : 0.009f);
            sideways = sideways.normalized * width;
            Vector3 offset = normal * (wall ? 0.095f : 0.125f);
            p0 += offset;
            p1 += offset;
            int start = _minimapVertices.Count;
            _minimapVertices.Add(p0 - sideways);
            _minimapVertices.Add(p0 + sideways);
            _minimapVertices.Add(p1 + sideways);
            _minimapVertices.Add(p1 - sideways);
            for (int j = 0; j < 4; j++)
                _minimapNormals.Add(normal);
            _minimapUVs.Add(Vector2.zero);
            _minimapUVs.Add(Vector2.right);
            _minimapUVs.Add(Vector2.one);
            _minimapUVs.Add(Vector2.up);
            // Major 32-unit layers are bright; minor 16-unit layers are dim.
            int materialIndex = wall ? (major ? 16 : 18) : (major ? 15 : 17);
            List<int> tris = _minimapTriangles[materialIndex];
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
            tris.Add(start + 2); tris.Add(start + 1); tris.Add(start);
            tris.Add(start + 3); tris.Add(start + 2); tris.Add(start);
            return true;
        }

        private void AppendMinimapFloorElevationLayers(MinimapFloorPatch patch)
        {
            if (!_minimapHolographicStyle ||
                _minimapRenderedFloorElevationContours >=
                    MaxMinimapFloorElevationContours)
                return;
            Vector3 a = _minimapWorldPoints[patch.A];
            Vector3 b = _minimapWorldPoints[patch.B];
            Vector3 c = _minimapWorldPoints[patch.C];
            float lowest = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
            float highest = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            Vector3 normal = (_minimapSurfaceNormals[patch.A] +
                _minimapSurfaceNormals[patch.B] +
                _minimapSurfaceNormals[patch.C]).normalized;
            int first = Mathf.CeilToInt((lowest + 0.05f) /
                MinimapContourStepWorld);
            int last = Mathf.FloorToInt((highest - 0.05f) /
                MinimapContourStepWorld);
            for (int levelIndex = first; levelIndex <= last &&
                 _minimapRenderedFloorElevationContours <
                    MaxMinimapFloorElevationContours; levelIndex++)
            {
                float height = levelIndex * MinimapContourStepWorld;
                Vector3 p0, p1, p2;
                int crosses = 0;
                Vector3 begin = Vector3.zero, end = Vector3.zero;
                if (TryMinimapLevelCrossing(a, b, height, out p0))
                { begin = p0; crosses++; }
                if (TryMinimapLevelCrossing(b, c, height, out p1))
                { if (crosses == 0) begin = p1; else end = p1; crosses++; }
                if (TryMinimapLevelCrossing(c, a, height, out p2))
                { if (crosses == 0) begin = p2; else end = p2; crosses++; }
                if (crosses != 2 ||
                    (begin - end).sqrMagnitude < 0.2f)
                    continue;
                if (AppendMinimapElevationRibbon(begin, end, normal,
                    false, levelIndex % 2 == 0))
                    _minimapRenderedFloorElevationContours++;
            }
        }

        private void AppendMinimapWallElevationLayers(MinimapWallPatch patch)
        {
            if (!_minimapHolographicStyle ||
                _minimapRenderedWallElevationContours >=
                    MaxMinimapWallElevationContours)
                return;
            // A->D and B->C are the two independently validated vertical
            // edges of a four-corner wall quad.
            Vector3 a = _minimapWorldPoints[patch.A];
            Vector3 b = _minimapWorldPoints[patch.B];
            Vector3 c = _minimapWorldPoints[patch.C];
            Vector3 d = _minimapWorldPoints[patch.D];
            float minY = Mathf.Max(Mathf.Min(a.y, d.y), Mathf.Min(b.y, c.y));
            float maxY = Mathf.Min(Mathf.Max(a.y, d.y), Mathf.Max(b.y, c.y));
            Vector3 normal = (_minimapSurfaceNormals[patch.A] +
                _minimapSurfaceNormals[patch.B] +
                _minimapSurfaceNormals[patch.C] +
                _minimapSurfaceNormals[patch.D]).normalized;
            int first = Mathf.CeilToInt((minY + 0.05f) /
                MinimapContourStepWorld);
            int last = Mathf.FloorToInt((maxY - 0.05f) /
                MinimapContourStepWorld);
            for (int levelIndex = first; levelIndex <= last &&
                 _minimapRenderedWallElevationContours <
                    MaxMinimapWallElevationContours; levelIndex++)
            {
                Vector3 left, right;
                float level = levelIndex * MinimapContourStepWorld;
                if (!TryMinimapLevelCrossing(a, d, level, out left) ||
                    !TryMinimapLevelCrossing(b, c, level, out right))
                    continue;
                if (AppendMinimapElevationRibbon(left, right, normal,
                    true, levelIndex % 2 == 0))
                    _minimapRenderedWallElevationContours++;
            }
        }

        private void AppendMinimapWallStripElevationLayers(MinimapWallStrip strip)
        {
            if (!_minimapHolographicStyle ||
                _minimapRenderedWallElevationContours >=
                    MaxMinimapWallElevationContours)
                return;
            Vector3 a = _minimapWorldPoints[strip.Bottom];
            Vector3 b = _minimapWorldPoints[strip.Top];
            Vector3 normal = (_minimapSurfaceNormals[strip.Bottom] +
                _minimapSurfaceNormals[strip.Top]).normalized;
            Vector3 tangent = Vector3.Cross(Vector3.up, normal);
            if (tangent.sqrMagnitude < 0.2f)
                return;
            tangent = tangent.normalized * (MinimapWallStripHalfWidth * 0.85f);
            int first = Mathf.CeilToInt((Mathf.Min(a.y, b.y) + 0.05f) /
                MinimapContourStepWorld);
            int last = Mathf.FloorToInt((Mathf.Max(a.y, b.y) - 0.05f) /
                MinimapContourStepWorld);
            for (int levelIndex = first; levelIndex <= last &&
                 _minimapRenderedWallElevationContours <
                    MaxMinimapWallElevationContours; levelIndex++)
            {
                Vector3 center;
                if (!TryMinimapLevelCrossing(a, b,
                    levelIndex * MinimapContourStepWorld, out center))
                    continue;
                if (AppendMinimapElevationRibbon(center - tangent,
                    center + tangent, normal, true, levelIndex % 2 == 0))
                    _minimapRenderedWallElevationContours++;
            }
        }

        private void TryAddMinimapWallStrip(int bottom, int top, int worldMask)
        {
            if (bottom < 0 || top < 0 || bottom == top)
                return;

            ulong key = MinimapWallEdgeKey(bottom, top);
            if (_minimapWallStripKeys.Contains(key))
                return;

            Vector3 a = _minimapWorldPoints[bottom];
            Vector3 b = _minimapWorldPoints[top];
            Vector3 n0 = _minimapSurfaceNormals[bottom];
            Vector3 n1 = _minimapSurfaceNormals[top];
            if (Mathf.Abs(n0.y) > 0.55f || Mathf.Abs(n1.y) > 0.55f ||
                Vector3.Dot(n0, n1) < 0.88f)
                return;

            Vector3 normal = (n0 + n1).normalized;
            Vector3 mid = (a + b) * 0.5f;
            float height = Mathf.Abs(a.y - b.y);
            float dx = a.x - b.x, dz = a.z - b.z;
            if (height < 1.8f || height > 8.5f ||
                dx * dx + dz * dz > 9f ||
                Mathf.Abs(Vector3.Dot(b - a, normal)) > 1.4f)
                return;

            // Tangent across the face, perpendicular to its outward normal.
            Vector3 tangent = Vector3.Cross(Vector3.up, normal);
            if (tangent.sqrMagnitude < 0.2f)
                return;
            tangent.Normalize();

            // The midpoint catches vertical holes; lateral probes avoid
            // making a wide ribbon across narrow posts or wall boundaries.
            if (!ValidateMinimapWallSupport(mid, normal, worldMask) ||
                !ValidateMinimapWallSupport(
                    mid + tangent * MinimapWallStripHalfWidth, normal, worldMask) ||
                !ValidateMinimapWallSupport(
                    mid - tangent * MinimapWallStripHalfWidth, normal, worldMask))
                return;

            _minimapWallStripKeys.Add(key);
            _minimapWallStrips.Add(new MinimapWallStrip(bottom, top));
        }

        private void AppendMinimapWallStrip(MinimapWallStrip strip, int band)
        {
            Vector3 normal = (_minimapSurfaceNormals[strip.Bottom] +
                              _minimapSurfaceNormals[strip.Top]).normalized;
            Vector3 tangent = Vector3.Cross(Vector3.up, normal).normalized *
                              MinimapWallStripHalfWidth;
            Vector3 a = _minimapWorldPoints[strip.Bottom];
            Vector3 b = _minimapWorldPoints[strip.Top];
            // In front of the point-cloud dots, avoiding depth fighting.
            Vector3 offset = normal * 0.5f;
            int start = _minimapVertices.Count;
            _minimapVertices.Add(ScaleWorldPoint(a - tangent + offset));
            _minimapVertices.Add(ScaleWorldPoint(a + tangent + offset));
            _minimapVertices.Add(ScaleWorldPoint(b + tangent + offset));
            _minimapVertices.Add(ScaleWorldPoint(b - tangent + offset));
            for (int j = 0; j < 4; j++)
                _minimapNormals.Add(normal);
            _minimapUVs.Add(Vector2.zero);
            _minimapUVs.Add(Vector2.right);
            _minimapUVs.Add(Vector2.one);
            _minimapUVs.Add(Vector2.up);
            List<int> tris = _minimapTriangles[12 + band];
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
            tris.Add(start + 2); tris.Add(start + 1); tris.Add(start);
            tris.Add(start + 3); tris.Add(start + 2); tris.Add(start);
        }

        // One narrow, double-sided ribbon representing a connected floor edge.
        // Its geometry stays 3D: both endpoints retain their actual heights.
        private void AppendMinimapFloorRibbon(int a, int b, int materialIndex)
        {
            Vector3 p0 = ScaleWorldPoint(_minimapWorldPoints[a]);
            Vector3 p1 = ScaleWorldPoint(_minimapWorldPoints[b]);
            Vector3 direction = p1 - p0;
            if (direction.sqrMagnitude < 0.000001f)
                return;

            Vector3 surfaceNormal =
                (_minimapSurfaceNormals[a] + _minimapSurfaceNormals[b]).normalized;
            Vector3 sideways = Vector3.Cross(direction.normalized, surfaceNormal);
            if (sideways.sqrMagnitude < 0.0001f)
                sideways = Vector3.Cross(direction.normalized, Vector3.up);
            if (sideways.sqrMagnitude < 0.0001f)
                return;

            // ~1 pixel wide in normal view, thinner than the floor dots.
            sideways = sideways.normalized * 0.045f;
            int start = _minimapVertices.Count;
            _minimapVertices.Add(p0 + sideways);
            _minimapVertices.Add(p0 - sideways);
            _minimapVertices.Add(p1 - sideways);
            _minimapVertices.Add(p1 + sideways);

            for (int i = 0; i < 4; i++)
                _minimapNormals.Add(surfaceNormal);
            _minimapUVs.Add(new Vector2(0f, 0f));
            _minimapUVs.Add(new Vector2(0f, 1f));
            _minimapUVs.Add(new Vector2(1f, 1f));
            _minimapUVs.Add(new Vector2(1f, 0f));

            List<int> tris = _minimapTriangles[materialIndex];
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
            tris.Add(start + 2); tris.Add(start + 1); tris.Add(start);
            tris.Add(start + 3); tris.Add(start + 2); tris.Add(start);
        }


        // Monotonic per-stage geometry counts provide a cheap dirty check.
        // All collections are already deduplicated; no additional storage.
        private int MinimapStorageCount()
        {
            return _minimapWorldPoints.Count + _minimapFloorLinks.Count +
                _minimapFloorPatches.Count + _minimapWallPatches.Count +
                _minimapWallStrips.Count + _minimapUnderpassPointIndices.Count;
        }

        private void ClearMinimapPoints()
        {
            CancelMinimapBuild();
            _minimapSurfaceRenderer?.Clear();
            // The grid starts empty on each stage (v0.7.124): before, cells of the
            // last stage could stay where the new scan had not published yet, and
            // the disk cache now fills exactly those cells.
            _floorGrid.Clear(); _gridSubmitted.Clear(); _gridSignatures.Clear(); _gridSourceFaces.Clear(); _mapCacheImported.Clear(); _mapCacheDeferred.Clear(); _gridOutlineKey = (-1, 0f); _gridStepWallVersion = -1;
            ClearWalkableLayers();
            _minimapInteractables.Clear();
            _minimapRouteWindow.Clear();
            _minimapStructureSegments = 0;
            _terrainContours.Clear(_minimapContourInterval != null ? _minimapContourInterval.Value : 4f);
            _nativeTerrainContours.Clear(_minimapContourInterval != null ? _minimapContourInterval.Value : 4f);
            _minimapContourPathsRendered = 0;
            _minimapPointIndices.Clear();
            _minimapLowestWalkableByColumn.Clear();
            _minimapHighestWalkableByColumn.Clear();
            _minimapMutedOverheadPatches = 0;
            _minimapHighlightedUnderpassPatches = 0;
            _minimapUnderpassSamples = 0;
            _minimapUnderpassPointIndices.Clear();
            _minimapHiddenRoofPatches = 0;
            _minimapHiddenRoofDots = 0;
            _minimapWorldPoints.Clear();
            _minimapSurfaceNormals.Clear();
            _minimapFloorLinks.Clear();
            _minimapFloorLinkKeys.Clear();
            _minimapFloorPatches.Clear();
            _minimapFloorPatchKeys.Clear();
            _minimapWallPatches.Clear();
            _minimapWallPatchKeys.Clear();
            _minimapWallStrips.Clear();
            _minimapWallStripKeys.Clear();
            _minimapRenderedWallQuadEdges.Clear();
            _minimapPatchedWallPointIndices.Clear();
            _wallCellCursor = 0;
            _wallStripCursor = 0;
            _minimapRenderedWallPatchCount = 0;
            _minimapRenderedWallStripCount = 0;
            _minimapPatchedPointIndices.Clear();
            _minimapContourEdgeCounts.Clear();
            _minimapStoredFloorEdgeCounts.Clear();
            _minimapElevationRibbonKeys.Clear();
            _minimapWallRimEdges.Clear();
            _minimapRenderedFloorContourCount = 0;
            _minimapRenderedWallContourCount = 0;
            _minimapRenderedFloorElevationContours = 0;
            _minimapRenderedWallElevationContours = 0;
            _minimapStoredWidePatchCount = 0;
            _minimapRenderedWidePatchCount = 0;
            _wideFloorCellCursor = 0;
            _minimapRenderedPatchCount = 0;
            _minimapRenderedPointCount = 0;
            _minimapRenderedLinkCount = 0;

            if (_minimapMesh)
                _minimapMesh.Clear();
        }

        private static TerrainContours.Point ToContourPoint(Vector3 point) =>
            new TerrainContours.Point(point.x, point.y, point.z);

        private void AddContourTriangle(int a, int b, int c)
        {
            _terrainContours.AddTriangle(ToContourPoint(_minimapWorldPoints[a]),
                ToContourPoint(_minimapWorldPoints[b]), ToContourPoint(_minimapWorldPoints[c]));
        }

        // Height contours are not drawn (compact view, or turned off in config).
        private bool HeightContoursHidden =>
            _minimapCamera && _minimapCamera.orthographicSize < 9f ||
            _minimapHeightContours != null && !_minimapHeightContours.Value;
        private IEnumerable<int> AppendContinuousTerrainContours(Vector3 playerPosition, float visibleRadius)
        {
            // Floor-edge outlines carry the stage's shape in every view.
            // Grid style gets its own smooth outlines (phase 3); the triangle-traced
            // ones would only reintroduce the sawtooth over the smooth fill.
            if (!GridStyle)
                foreach (int step in AppendFloorOutline(playerPosition, visibleRadius)) yield return step;
            else
                foreach (int step in AppendGridOutline(playerPosition, visibleRadius)) yield return step;
            // Height contours scribbled across rough ground; colour already carries
            // elevation. Compact never draws them; expanded only when configured.
            if (HeightContoursHidden)
            {
                _minimapRenderedFloorElevationContours = 0; _minimapRenderedWallElevationContours = 0;
                yield break;
            }
            _terrainContours.Stitch(_nativeTerrainContours.SegmentCount==0);
            yield return 0;
            // Draw complete paths. A line budget must never slice a closed loop
            // halfway through as the former per-triangle stripe budget did.
            _terrainContours.Paths.Sort((a, b) =>
            {
                // Long connected shapes carry more terrain information than specks.
                int major = (b.Level % 4 == 0).CompareTo(a.Level % 4 == 0);
                return major != 0 ? major : b.Length.CompareTo(a.Length);
            });
            // Height contours lie on horizontal planes. A stable up-facing ribbon
            // remains visible as the map rotates, without rebuilding on heading changes.
            Vector3 facing = Vector3.up;
            int segmentsLeft = MaxContourRibbonSegments;
            _minimapRenderedFloorElevationContours = 0;
            _minimapRenderedWallElevationContours = 0;
            foreach (TerrainContours.Path path in _terrainContours.Paths)
            {
                yield return 0;
                // Solid floors and cliff silhouettes carry the shape; retain only major height contours.
                if (path.Level % 4 != 0 || path.Length < 10f || path.Points.Count < 2)
                    continue;
                TerrainContours.Simplify(path, 0.3f);
                if (path.Points.Count < 2) continue;
                TerrainContours.Smooth(path, _smoothedContour);
                int segmentCount = _smoothedContour.Count - (path.Closed ? 0 : 1);
                if (segmentCount > segmentsLeft)
                    continue;
                _contourPositions.Clear(); _contourSides.Clear();
                foreach (TerrainContours.Point point in _smoothedContour)
                    _contourPositions.Add(ScaleWorldPoint(new Vector3(point.X, point.Y, point.Z)));
                for (int i = 0; i < _contourPositions.Count; i++)
                {
                    int last = _contourPositions.Count - 1;
                    Vector3 previous = _contourPositions[i == 0 ? (path.Closed ? last : 0) : i - 1];
                    Vector3 current = _contourPositions[i];
                    Vector3 next = _contourPositions[i == last ? (path.Closed ? 0 : last) : i + 1];
                    Vector3 incoming = (current - previous).normalized;
                    Vector3 outgoing = (next - current).normalized;
                    if (incoming.sqrMagnitude < 0.001f) incoming = outgoing;
                    if (outgoing.sqrMagnitude < 0.001f) outgoing = incoming;
                    Vector3 sideIn = Vector3.Cross(incoming, facing).normalized;
                    Vector3 sideOut = Vector3.Cross(outgoing, facing).normalized;
                    Vector3 miter = (sideIn + sideOut).normalized;
                    if (miter.sqrMagnitude < 0.001f) miter = sideOut;
                    float divisor = Mathf.Max(0.5f, Mathf.Abs(Vector3.Dot(miter, sideOut)));
                    _contourSides.Add(miter / divisor);
                }
                AppendContourRibbon(path.Closed, facing, 0.020f,
                    MapElevation.ContourMaterial+MapElevation.Band(path.Level*_minimapContourInterval.Value-playerPosition.y), 0.025f);
                segmentsLeft -= segmentCount;
                _minimapContourPathsRendered++;
                _minimapRenderedFloorElevationContours += segmentCount;
            }
        }

        private int _minimapFallbackMaterial;
        private void AppendMinimapFallbackSurface(Vector3 a,Vector3 b,Vector3 c)
        {
            AppendMinimapSurface(a,b,c,_minimapFallbackMaterial,0.012f);
        }
        private void AppendMinimapSurface(Vector3 a,Vector3 b,Vector3 c,int material,float lower,bool wall=false)
        {
            Vector3 normal=Vector3.Cross(b-a,c-a).normalized;
            // Grid walls (v0.7.86): the lit map shader left vertical faces almost
            // unlit, so ledge walls drew near-black in the tilted view. Shade
            // them as a slightly tilted floor of their own band instead.
            if(wall) normal=(Vector3.up+0.4f*new Vector3(normal.x,0f,normal.z)).normalized;
            Vector3 offset=Vector3.down*lower;
            int start=_minimapVertices.Count;
            _minimapVertices.Add(ScaleWorldPoint(a)+offset);
            _minimapVertices.Add(ScaleWorldPoint(b)+offset);
            _minimapVertices.Add(ScaleWorldPoint(c)+offset);
            for(int i=0;i<3;i++) {_minimapNormals.Add(normal);_minimapUVs.Add(Vector2.zero);}
            var tris=_minimapTriangles[material];
            tris.Add(start);tris.Add(start+1);tris.Add(start+2);
            tris.Add(start+2);tris.Add(start+1);tris.Add(start);
        }
        private void AppendMinimapNativeSurface(Vector3 a,Vector3 b,Vector3 c)
        {
            float y=(a.y+b.y+c.y)/3f-_minimapPlayerPosition.y;
            AppendMinimapSurface(a,b,c,y<-12f?9:y>12f?11:10,0);
        }
        private Vector3 _minimapPlayerPosition;

        private void AppendMinimapStructureEdge(Vector3 a, Vector3 b)
        {
            // Crossed world-aligned ribbons retain structure edges from every
            // heading. A camera-facing ribbon baked at the last rebuild can turn
            // edge-on and disappear while the pivot rotates.
            Vector3 p0 = ScaleWorldPoint(a), p1 = ScaleWorldPoint(b);
            Vector3 direction=(p1-p0).normalized;
            Vector3 side=Vector3.Cross(direction,Vector3.up);
            if(side.sqrMagnitude<0.001f) side=Vector3.Cross(direction,Vector3.right);
            if(side.sqrMagnitude<0.001f) return;
            side.Normalize();
            _contourPositions.Clear(); _contourSides.Clear();
            _contourPositions.Add(p0); _contourPositions.Add(p1);
            for(int plane=0;plane<2;plane++)
            {
                Vector3 normal=Vector3.Cross(direction,side).normalized;
                _contourSides.Clear();_contourSides.Add(side);_contourSides.Add(side);
                AppendContourRibbon(false,normal,0.043f,17,0.03f);
                AppendContourRibbon(false,normal,0.018f,15,0.035f);
                side=normal;
            }
            _minimapStructureSegments++;
        }

        private void AppendContourRibbon(bool closed, Vector3 normal,
            float halfWidth, int material, float lift)
        {
            int start = _minimapVertices.Count;
            for (int i = 0; i < _contourPositions.Count; i++)
            {
                Vector3 center = _contourPositions[i] + normal * lift;
                Vector3 side = _contourSides[i] * halfWidth;
                _minimapVertices.Add(center - side); _minimapVertices.Add(center + side);
                _minimapNormals.Add(normal); _minimapNormals.Add(normal);
                _minimapUVs.Add(Vector2.zero); _minimapUVs.Add(Vector2.right);
            }
            int segments = _contourPositions.Count - (closed ? 0 : 1);
            List<int> triangles = _minimapTriangles[material];
            for (int i = 0; i < segments; i++)
            {
                int a = start + i * 2, b = a + 1;
                int c = start + ((i + 1) % _contourPositions.Count) * 2, d = c + 1;
                triangles.Add(a); triangles.Add(b); triangles.Add(d);
                triangles.Add(a); triangles.Add(d); triangles.Add(c);
                triangles.Add(d); triangles.Add(b); triangles.Add(a);
                triangles.Add(c); triangles.Add(d); triangles.Add(a);
            }
        }

        // Keep the published Unity mesh intact while CPU geometry is staged.
        // Only this job touches the staging lists; scans pause until it completes.
        private void CancelMinimapBuild()
        {
            if (_minimapBuild == null) return;
            _minimapBuild.Dispose(); _minimapBuild = null;
            _minimapMeshDirty = true;
        }

        // Which part of the build ran the longest single step (diagnostics).
        private readonly System.Diagnostics.Stopwatch _minimapSliceWatch = new System.Diagnostics.Stopwatch();
        private string _minimapBuildStage = "idle", _minimapWorstStepStage = "none";
        private double _minimapWorstStepMs;
        private readonly Dictionary<string, double> _minimapStageCpu = new Dictionary<string, double>();
        // Bytes allocated per build stage, from steps without a collection
        // (v0.7.122): build garbage triggers GCs that land in random stages.
        private readonly Dictionary<string, long> _minimapStageAlloc = new Dictionary<string, long>();
        private int _minimapBuildGcs;
        private int _minimapBuildsCompleted;
        // After a stage load or a long teleport the map is empty or wrong, so the
        // first builds get a bigger slice per frame (v0.7.102): at 1.5ms the
        // first Siren's Call map took ~18s of real time to finish.
        private const double MinimapSliceBudgetMs = 1.5, MinimapCatchUpBudgetMs = 5.0;
        private const int MinimapCatchUpBuildCount = 3;
        private int _minimapCatchUpBuilds;
        private void AdvanceMinimapBuild()
        {
            if (_minimapBuild == null) return;
            _minimapSceneVersion++; // A build step may change any map mesh.
            // Stopwatch, not realtimeSinceStartup: that float has ~1ms
            // resolution after a few hours, which skewed both the budget and
            // the worst-slice figure (v0.7.77).
            _minimapSliceWatch.Restart();
            bool more;
            do
            {
                string from = _minimapBuildStage;
                long before = _minimapSliceWatch.ElapsedTicks;
                int gcBefore = System.GC.CollectionCount(0);
                long memBefore = System.GC.GetTotalMemory(false);
                more = _minimapBuild.MoveNext();
                if (System.GC.CollectionCount(0) != gcBefore) _minimapBuildGcs++;
                else
                {
                    long grown = System.GC.GetTotalMemory(false) - memBefore;
                    if (grown > 0) { _minimapStageAlloc.TryGetValue(from ?? "?", out long had); _minimapStageAlloc[from ?? "?"] = had + grown; }
                }
                double stepMs = (_minimapSliceWatch.ElapsedTicks - before) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                // "(GC)" marks a step that contained a collection (v0.7.121): the
                // 23-49ms "grid ribbons+walls" steps came with no slow code in sight.
                if (stepMs > _minimapWorstStepMs) { _minimapWorstStepMs = stepMs; _minimapWorstStepStage = (from == _minimapBuildStage ? from : from + ">" + _minimapBuildStage) + (System.GC.CollectionCount(0) != gcBefore ? " (GC)" : ""); }
                // CPU per build stage (v0.7.101), for the auto-check's mapready report.
                _minimapStageCpu.TryGetValue(from ?? "?", out double spent);
                _minimapStageCpu[from ?? "?"] = spent + stepMs;
            }
            while (more && _minimapSliceWatch.Elapsed.TotalMilliseconds < (_minimapCatchUpBuilds > 0 ? MinimapCatchUpBudgetMs : MinimapSliceBudgetMs));
            float elapsed = (float)_minimapSliceWatch.Elapsed.TotalMilliseconds;
            _minimapBuildCpuMs += elapsed;
            _minimapWorstSliceMs = Mathf.Max(_minimapWorstSliceMs, elapsed);
            if (more) return;
            _minimapBuild.Dispose(); _minimapBuild = null;
            _minimapBuildsCompleted++;
            if (_mapCacheEarlyBuild && !_nativeTerrainContours.ScanPending) _mapCacheEarlyBuild = false;
            if (_mapCacheBuildTimed)
            {
                Logger.LogInfo("[MINIMAP] Map cache build done +" + (Time.realtimeSinceStartup - _mapCacheJumpAt).ToString("F2") + "s cpu " + _minimapBuildCpuMs.ToString("F0") +
                    "ms imports=" + _mapCells.Imports + " hits=" + _mapCells.Hits + " cells=" + _floorGrid.CellCount + " seen=" + _gridCellsSeen.Count +
                    " radar=" + _nativeTerrainContours.RadarRevealedCells + " stage=" + _minimapBuildStage);
                _mapCacheBuildTimed = false;
                if (++_mapCacheTimedBuilds >= 3) { _mapCacheJumpAt = 0f; _mapCacheTimedBuilds = 0; }
            }
            if (_minimapCatchUpBuilds > 0) _minimapCatchUpBuilds--;
            if(_minimapRadarPulse) _minimapRadarPulse.Trigger();
            _minimapLastMeshBuildMs = _minimapBuildCpuMs;
            _minimapWorstMeshBuildMs = Mathf.Max(_minimapWorstMeshBuildMs,_minimapBuildCpuMs);
            _lastMinimapMeshPosition = _minimapBuildPosition;
            _hasMinimapMeshPosition = true;
            _nextMinimapVisualRefreshTime = Time.time + MinimapVisualRefreshInterval;
            if (_mapCacheQuickFollow) { _mapCacheQuickFollow = false; _minimapMeshDirty = true; _nextMinimapVisualRefreshTime = 0f; }
        }

        // Explicit debug/view changes can still request an immediate rebuild.
        private void RebuildMinimapMesh(Vector3 playerPosition)
        {
            CancelMinimapBuild();
            _minimapBuildPosition = playerPosition; _minimapBuildCpuMs = 0;
            _minimapBuild = BuildMinimapMesh(playerPosition).GetEnumerator();
            while (_minimapBuild != null) AdvanceMinimapBuild();
        }

        private IEnumerable<int> BuildMinimapMesh(Vector3 playerPosition)
        {
            if (!_minimapMesh || !_minimapCamera)
                yield break;
            _minimapBuildStage = "points";

            _terrainContours.Clear(_minimapContourInterval.Value);
            _minimapContourPathsRendered = 0;
            _minimapVertices.Clear();
            _minimapNormals.Clear();
            _minimapUVs.Clear();
            for (int j = 0; j < _minimapTriangles.Length; j++)
                _minimapTriangles[j].Clear();

            bool overview = _minimapCamera.orthographicSize >= 9f;
            // Preserve detail near the player in close-up mode; the larger
            // radius is for overview, not a reason to crowd out close points.
            float visibleRadius = overview ? MinimapRenderRadius : 145f;
            // After a stage load or long jump with a saved map, the first build
            // draws only the ground around the survivor, then the full view follows
            // at once (v0.7.135): the centre shows in about a third of the time.
            if (_mapCacheQuickBuild && GridStyle && _mapCells.Count > 0)
            {
                visibleRadius = Mathf.Min(visibleRadius, MapCacheQuickRadius);
                _mapCacheQuickFollow = true;
            }
            _mapCacheQuickBuild = false;
            float radiusSquared = visibleRadius * visibleRadius;

            // Spatial sampling prevents recent dense scans from hiding
            // previously explored areas. A 3D cell keeps stacked paths distinct.
            float cellSize = overview ? 4f : 1.5f;
            for (int attempt = 0; attempt < 9; attempt++)
            {
                _minimapVisibleIndices.Clear();
                _minimapVisibleCells.Clear();

                // Newest sample wins when a cell contains several points.
                for (int i = _minimapWorldPoints.Count - 1; i >= 0; i--)
                {
                    if ((i & 63) == 0) yield return 0;
                    Vector3 point = _minimapWorldPoints[i];
                    float dx = point.x - playerPosition.x;
                    float dz = point.z - playerPosition.z;
                    if (dx * dx + dz * dz > radiusSquared)
                        continue;

                    Vector3Int cell = new Vector3Int(
                        Mathf.FloorToInt(point.x / cellSize),
                        Mathf.FloorToInt(point.y / (cellSize * 1.25f)),
                        Mathf.FloorToInt(point.z / cellSize)
                    );
                    if (_minimapVisibleCells.Add(cell))
                        _minimapVisibleIndices.Add(i);
                }

                if (_minimapVisibleIndices.Count <= MaxRenderedMinimapPoints)
                    break;

                // Adapt cell size rather than discarding entire old map regions.
                cellSize *= 1.5f;
            }

            yield return 0;
            _minimapContourEdgeCounts.Clear();
            _minimapSupportedBoundaryVertices.Clear();
            _minimapRenderedHolographicSilhouettes = 0;
            _minimapElevationRibbonKeys.Clear();
            _minimapWallRimEdges.Clear();
            _minimapRenderedFloorContourCount = 0;
            _minimapRenderedWallContourCount = 0;
            _minimapRenderedFloorElevationContours = 0;
            _minimapRenderedWallElevationContours = 0;
            _minimapHiddenWallPatches = 0;
            _minimapHiddenWallStrips = 0;
            _minimapHiddenWallDots = 0;
            _minimapHiddenRoofPatches = 0;
            _minimapHiddenRoofDots = 0;
            _minimapMutedOverheadPatches = 0;
            _minimapHighlightedUnderpassPatches = 0;

            _minimapBuildStage = "prepare";
            _minimapPlayerPosition=playerPosition;
            if (_minimapHolographicStyle && _minimapShowFloorLinks)
            {
                foreach (int step in _nativeTerrainContours.PrepareDiscoverySteps(_minimapWorldPoints,_minimapSurfaceNormals)) yield return step;
                yield return 0;
                _minimapBuildStage = "layers";
                _minimapSurfaceRenderer.SetView(_minimapCamera);
                foreach (int step in UpdateWalkableLayersSteps(playerPosition)) yield return step;
                yield return 0;
                _minimapBuildStage = "begin";
                _minimapSurfaceRenderer.Begin();
                yield return 0;
                // Grid dims only stacked levels within 10m; Triangles keeps the old look.
                _minimapSurfaceRenderer.DimWithin = GridStyle ? 10f : float.PositiveInfinity;
                _nativeTerrainContours.RetainUnchanged = GridStyle;
                if (_nativeTerrainContours.HasConsumerCell == null) _nativeTerrainContours.HasConsumerCell = (x, z) => _floorGrid.HasCell(x, z);
                if (GridStyle)
                    foreach (int step in BuildGridSurfaces(playerPosition, visibleRadius)) yield return step;
                else
                foreach (int step in _nativeTerrainContours.BuildVisibleSurfaces(playerPosition,visibleRadius,
                    (x,z,faces)=>_minimapSurfaceRenderer.Submit(x,z,faces,playerPosition.y,MinimapWorldScale,MapElevation.VerticalScale)))
                    yield return step;
                _minimapBuildStage = "endbuild";
                foreach(int step in _minimapSurfaceRenderer.EndBuild()) yield return step;
            }

            _minimapBuildStage = "patches";
            yield return 0;
            // Draw actual 3D triangles only where an entire scan cell
            // passed its physics checks. Sample across all discovered patches
            // so late-game scans do not erase older explored floor areas.
            _minimapPatchedPointIndices.Clear();
            _minimapRenderedPatchCount = 0;
            _minimapRenderedWidePatchCount = 0;
            if (_minimapShowFloorLinks && _minimapFloorPatches.Count > 0 &&
                (!_minimapHolographicStyle || _nativeTerrainContours.PendingMeshes==0 && !_nativeTerrainContours.SurfaceIndexPending && _nativeTerrainContours.PendingSurfaceCells==0))
            {
                int visiblePatchCount = 0;
                _nativeTerrainContours.FallbackCellsSkipped = _nativeTerrainContours.FallbackCellsDrawn = 0;
                for (int i = 0; i < _minimapFloorPatches.Count; i++)
                {
                    if ((i & 63) == 0) yield return 0;
                    MinimapFloorPatch patch = _minimapFloorPatches[i];
                    Vector3 center = (_minimapWorldPoints[patch.A] +
                        _minimapWorldPoints[patch.B] +
                        _minimapWorldPoints[patch.C]) / 3f;
                    float dx = center.x - playerPosition.x;
                    float dz = center.z - playerPosition.z;
                    if (dx * dx + dz * dz <= radiusSquared &&
                        !HideMinimapOverhangAt(center, playerPosition))
                    {
                        visiblePatchCount++;
                        // Slice every visible validated face BEFORE fill sampling;
                        // striding triangles must never punch gaps in a contour.
                        if (_minimapHolographicStyle &&
                            _nativeTerrainContours.SegmentCount == 0 &&
                            GetMinimapOverhangLayer(center, playerPosition.y) != 2)
                            AddContourTriangle(patch.A, patch.B, patch.C);
                    }
                }

                int stride = Mathf.Max(1, Mathf.CeilToInt(
                    (float)visiblePatchCount / MaxRenderedMinimapPatches));
                int visibleIndex = 0;
                for (int i = 0; i < _minimapFloorPatches.Count &&
                        _minimapRenderedPatchCount < MaxRenderedMinimapPatches; i++)
                {
                    if ((i & 63) == 0) yield return 0;
                    MinimapFloorPatch patch = _minimapFloorPatches[i];
                    Vector3 center = (_minimapWorldPoints[patch.A] +
                        _minimapWorldPoints[patch.B] +
                        _minimapWorldPoints[patch.C]) / 3f;
                    float dx = center.x - playerPosition.x;
                    float dz = center.z - playerPosition.z;
                    if (dx * dx + dz * dz > radiusSquared)
                        continue;
                    if (HideMinimapOverhangAt(center, playerPosition))
                    {
                        _minimapHiddenRoofPatches++;
                        continue;
                    }
                    if (visibleIndex++ % stride != 0)
                        continue;

                    float elevation = center.y - playerPosition.y;
                    int band = elevation < -12f ? 0 :
                        elevation > 12f ? 2 : 1;
                    int stackLayer = _minimapHolographicStyle
                        ? GetMinimapOverhangLayer(center, playerPosition.y) : 0;
                    // A ceiling should not compete with the LOWER walkable
                    // passage. It stays in the discovery model, but is given
                    // a dark roof material; the sheltered path gets teal.
                    int material = stackLayer == 2 ? 19 :
                        stackLayer == 1 ? 20 : -1;
                    if (!_minimapHolographicStyle) AppendMinimapFloorPatch(patch,band,material);
                    else if(stackLayer!=2)
                    {
                        _minimapFallbackMaterial=material>=0?material:band+9;
                        _nativeTerrainContours.VisitFallback(_minimapWorldPoints[patch.A],_minimapWorldPoints[patch.B],
                            _minimapWorldPoints[patch.C],playerPosition,visibleRadius,AppendMinimapFallbackSurface);
                    }
                    if (stackLayer == 2)
                        _minimapMutedOverheadPatches++;
                    else
                    {
                        if (stackLayer == 1)
                            _minimapHighlightedUnderpassPatches++;
                        // Continuous contours are stitched after all visible faces.
                        RegisterMinimapFloorContourEdge(patch.A, patch.B);
                        RegisterMinimapFloorContourEdge(patch.B, patch.C);
                        RegisterMinimapFloorContourEdge(patch.C, patch.A);
                    }
                    _minimapPatchedPointIndices.Add(patch.A);
                    _minimapPatchedPointIndices.Add(patch.B);
                    _minimapPatchedPointIndices.Add(patch.C);
                    _minimapRenderedPatchCount++;
                    if (patch.IsWide)
                        _minimapRenderedWidePatchCount++;
                }
            }

            // Filled wall quads share the F10 surface toggle. Only corners
            // of quads actually drawn get their underlying dots suppressed.
            _minimapPatchedWallPointIndices.Clear();
            _minimapRenderedWallQuadEdges.Clear();
            _minimapRenderedWallPatchCount = 0;
            if (!_minimapHolographicStyle && _minimapShowFloorLinks && _minimapWallPatches.Count > 0)
            {
                int visibleWalls = 0;
                for (int i = 0; i < _minimapWallPatches.Count; i++)
                {
                    if ((i & 63) == 0) yield return 0;
                    MinimapWallPatch patch = _minimapWallPatches[i];
                    Vector3 center = (_minimapWorldPoints[patch.A] +
                        _minimapWorldPoints[patch.B] +
                        _minimapWorldPoints[patch.C] +
                        _minimapWorldPoints[patch.D]) * 0.25f;
                    float dx = center.x - playerPosition.x;
                    float dz = center.z - playerPosition.z;
                    if (dx * dx + dz * dz <= radiusSquared)
                    {
                        if (HideMinimapWallAt(center, playerPosition))
                            _minimapHiddenWallPatches++;
                        else
                        {
                            visibleWalls++;
                            if (_minimapHolographicStyle && _nativeTerrainContours.SegmentCount == 0)
                            {
                                AddContourTriangle(patch.A, patch.B, patch.C);
                                AddContourTriangle(patch.A, patch.C, patch.D);
                            }
                        }
                    }
                }
                int stride = Mathf.Max(1, Mathf.CeilToInt(
                    (float)visibleWalls / MaxRenderedMinimapWallPatches));
                int visibleIndex = 0;
                for (int i = 0; i < _minimapWallPatches.Count &&
                        _minimapRenderedWallPatchCount < MaxRenderedMinimapWallPatches; i++)
                {
                    if ((i & 63) == 0) yield return 0;
                    MinimapWallPatch patch = _minimapWallPatches[i];
                    Vector3 center = (_minimapWorldPoints[patch.A] +
                        _minimapWorldPoints[patch.B] +
                        _minimapWorldPoints[patch.C] +
                        _minimapWorldPoints[patch.D]) * 0.25f;
                    float dx = center.x - playerPosition.x;
                    float dz = center.z - playerPosition.z;
                    if (dx * dx + dz * dz > radiusSquared ||
                        HideMinimapWallAt(center, playerPosition) ||
                        visibleIndex++ % stride != 0)
                        continue;

                    float elevation = center.y - playerPosition.y;
                    int band = elevation < -12f ? 0 : elevation > 12f ? 2 : 1;
                    if (!_minimapHolographicStyle || _nativeTerrainContours.IsExplored(center))
                        AppendMinimapWallPatch(patch, band);
                    // Wall triangles share the same world-height contour graph.
                    _minimapWallRimEdges.Add(
                        MinimapWallEdgeKey(patch.C, patch.D));
                    _minimapRenderedWallQuadEdges.Add(
                        MinimapWallEdgeKey(patch.A, patch.D));
                    _minimapRenderedWallQuadEdges.Add(
                        MinimapWallEdgeKey(patch.B, patch.C));
                    _minimapPatchedWallPointIndices.Add(patch.A);
                    _minimapPatchedWallPointIndices.Add(patch.B);
                    _minimapPatchedWallPointIndices.Add(patch.C);
                    _minimapPatchedWallPointIndices.Add(patch.D);
                    _minimapRenderedWallPatchCount++;
                }
            }

            // Draw the short vertical bands as a fallback where four-corner
            // wall quads are unavailable. Reuse the same wall material bands.
            _minimapRenderedWallStripCount = 0;
            if (!_minimapHolographicStyle && _minimapShowFloorLinks && _minimapWallStrips.Count > 0)
            {
                int visibleStrips = 0;
                for (int i = 0; i < _minimapWallStrips.Count; i++)
                {
                    if ((i & 63) == 0) yield return 0;
                    MinimapWallStrip strip = _minimapWallStrips[i];
                    Vector3 center = (_minimapWorldPoints[strip.Bottom] +
                                      _minimapWorldPoints[strip.Top]) * 0.5f;
                    float dx = center.x - playerPosition.x;
                    float dz = center.z - playerPosition.z;
                    if (dx * dx + dz * dz <= radiusSquared)
                    {
                        if (HideMinimapWallAt(center, playerPosition))
                            _minimapHiddenWallStrips++;
                        else
                            visibleStrips++;
                    }
                }
                int stride = Mathf.Max(1, Mathf.CeilToInt(
                    (float)visibleStrips / MaxRenderedMinimapWallStrips));
                int visibleIndex = 0;
                for (int i = 0; i < _minimapWallStrips.Count &&
                        _minimapRenderedWallStripCount < MaxRenderedMinimapWallStrips; i++)
                {
                    if ((i & 63) == 0) yield return 0;
                    MinimapWallStrip strip = _minimapWallStrips[i];
                    Vector3 center = (_minimapWorldPoints[strip.Bottom] +
                                      _minimapWorldPoints[strip.Top]) * 0.5f;
                    float dx = center.x - playerPosition.x;
                    float dz = center.z - playerPosition.z;
                    if (dx * dx + dz * dz > radiusSquared ||
                        HideMinimapWallAt(center, playerPosition) ||
                        visibleIndex++ % stride != 0 ||
                        _minimapRenderedWallQuadEdges.Contains(
                            MinimapWallEdgeKey(strip.Bottom, strip.Top)))
                        continue;

                    float elevation = center.y - playerPosition.y;
                    int band = elevation < -12f ? 0 : elevation > 12f ? 2 : 1;
                    if (!_minimapHolographicStyle || _nativeTerrainContours.IsExplored(center))
                        AppendMinimapWallStrip(strip, band);
                    // Strips are narrow fallback geometry. Their independent
                    // height ticks create an especially cluttered crosshatch;
                    // draw elevation tiers on full wall quads only.
                    _minimapPatchedWallPointIndices.Add(strip.Bottom);
                    _minimapPatchedWallPointIndices.Add(strip.Top);
                    _minimapRenderedWallStripCount++;
                }
            }

            if (_minimapHolographicStyle && _minimapShowFloorLinks)
            {
                // Keep the solid legacy wall faces and their upper rim. Height
                // contours alone cannot communicate the side of a flat cliff.
                foreach(ulong edge in _minimapWallRimEdges)
                {
                    if(_minimapRenderedWallContourCount>=MaxRenderedMinimapWallContours)break;
                    int a=(int)(edge>>32),b=(int)(edge&0xFFFFFFFFUL);
                    if(!_nativeTerrainContours.IsExplored(_minimapWorldPoints[a]) || !_nativeTerrainContours.IsExplored(_minimapWorldPoints[b]))continue;
                    AppendMinimapContour(a,b,16,0.042f);
                    _minimapRenderedWallContourCount++;
                    if((_minimapRenderedWallContourCount&63)==0)yield return 0;
                }
                _minimapBuildStage = "contours";
                // v0.7.113: the contour paths are only read when height contours
                // are drawn; this walk over every cached segment (up to 240k) was
                // ~130ms per stage load for nothing in the compact view.
                if (_nativeTerrainContours.SegmentCount > 0 && !HeightContoursHidden)
                    foreach (int step in _nativeTerrainContours.BuildVisibleContours(_terrainContours, playerPosition, visibleRadius))
                        yield return step;
                foreach(int step in AppendContinuousTerrainContours(playerPosition, visibleRadius)) yield return step;
                _minimapBuildStage = "structures";
                _minimapStructureSegments = 0;
                // Grid style draws its own outlines and walls from the same meshes.
                // Structure edges there were long straight cyan lines with no
                // floor around them (live v0.7.68-77: the "thin teal line").
                if (!GridStyle)
                    _nativeTerrainContours.VisitVisibleStructures(playerPosition, visibleRadius,
                        AppendMinimapStructureEdge);
            }

            yield return 0;
            _minimapBuildStage = "silhouettes";
            // Keep validated raycast platform rims even when native terrain is
            // available: many shipped bridge meshes are CPU-unreadable.
            // Restore sparse platform silhouettes in Holographic style.
            // Fixed-Y elevation contours alone omit entire flat platforms,
            // since a level surface cannot cross an elevation plane.
            // An edge is highlighted only when:
            //   1) exactly one VALIDATED stored triangle owns it (true rim),
            //   2) it belongs to a rendered triangle in the active view,
            //   3) at least one endpoint connects to a shared interior edge,
            //      excluding standalone triangles and random scan islands,
            //   4) its physical length is plausible for our 4m/12m grids.
            // The former floor-link mesh remains OFF in Holographic style.
            if (_minimapShowFloorLinks && _minimapHolographicStyle && _nativeTerrainContours.SourceFaces==0)
            {
                // Track endpoints of edges shared by two rendered triangles.
                foreach (KeyValuePair<ulong, int> edge in _minimapContourEdgeCounts)
                {
                    if (edge.Value < 2)
                        continue;
                    _minimapSupportedBoundaryVertices.Add((int)(edge.Key >> 32));
                    _minimapSupportedBoundaryVertices.Add((int)(edge.Key & 0xFFFFFFFFUL));
                }

                int eligibleSilhouettes = 0;
                foreach (KeyValuePair<ulong, int> edge in _minimapContourEdgeCounts)
                    if (_nativeTerrainContours.IsExplored(_minimapWorldPoints[(int)(edge.Key >> 32)]) &&
                        _nativeTerrainContours.IsExplored(_minimapWorldPoints[(int)(edge.Key & 0xFFFFFFFFUL)]) &&
                        IsValidMinimapSilhouetteEdge(edge.Key, edge.Value))
                        eligibleSilhouettes++;

                int silhouetteStride = Mathf.Max(1, Mathf.CeilToInt(
                    (float)eligibleSilhouettes / MaxMinimapHolographicSilhouettes));
                int silhouetteSequence = 0;
                foreach (KeyValuePair<ulong, int> edge in _minimapContourEdgeCounts)
                {
                    if (!_nativeTerrainContours.IsExplored(_minimapWorldPoints[(int)(edge.Key >> 32)]) ||
                        !_nativeTerrainContours.IsExplored(_minimapWorldPoints[(int)(edge.Key & 0xFFFFFFFFUL)]) ||
                        !IsValidMinimapSilhouetteEdge(edge.Key, edge.Value))
                        continue;
                    if (silhouetteSequence++ % silhouetteStride != 0 ||
                        _minimapRenderedHolographicSilhouettes >=
                            MaxMinimapHolographicSilhouettes)
                        continue;
                    int a = (int)(edge.Key >> 32);
                    int b = (int)(edge.Key & 0xFFFFFFFFUL);
                    // Modest glow-like underlay and narrow silhouette crest.
                    // Less visually dominant than 0.7.5's exposed edges.
                    AppendMinimapContour(a, b, 17, 0.035f, 0.024f);
                    AppendMinimapContour(a, b, 16, 0.017f, 0.035f);
                    _minimapRenderedHolographicSilhouettes++;
                }
            }

            yield return 0;
            _minimapBuildStage = "classic";
            // Classic mode retains the legacy boundary and cliff-rim
            // display so F7 can still be used for direct comparison.
            if (_minimapShowFloorLinks && !_minimapHolographicStyle)
            {
                int eligible = 0;
                foreach (KeyValuePair<ulong, int> edge in _minimapContourEdgeCounts)
                {
                    int storedCount;
                    if (edge.Value == 1 &&
                        _minimapStoredFloorEdgeCounts.TryGetValue(
                            edge.Key, out storedCount) && storedCount == 1)
                        eligible++;
                }
                int stride = Mathf.Max(1, Mathf.CeilToInt(
                    (float)eligible / MaxRenderedMinimapFloorContours));
                int sequence = 0;
                foreach (KeyValuePair<ulong, int> edge in _minimapContourEdgeCounts)
                {
                    int storedCount;
                    if (edge.Value != 1 ||
                        !_minimapStoredFloorEdgeCounts.TryGetValue(
                            edge.Key, out storedCount) || storedCount != 1)
                        continue;
                    if (sequence++ % stride != 0 ||
                        _minimapRenderedFloorContourCount >= MaxRenderedMinimapFloorContours)
                        continue;
                    int a = (int)(edge.Key >> 32);
                    int b = (int)(edge.Key & 0xFFFFFFFFUL);
                    if (_minimapHolographicStyle)
                    {
                        // Wide, dim underlay plus thin bright crest mimics
                        // a soft glow using only the proven opaque shader.
                        AppendMinimapContour(a, b, 17, 0.083f, 0.074f);
                        AppendMinimapContour(a, b, 15, 0.032f, 0.102f);
                    }
                    else
                        AppendMinimapContour(a, b, 15, 0.038f);
                    _minimapRenderedFloorContourCount++;
                }

                int wallStride = Mathf.Max(1, Mathf.CeilToInt(
                    (float)_minimapWallRimEdges.Count /
                    MaxRenderedMinimapWallContours));
                sequence = 0;
                foreach (ulong edge in _minimapWallRimEdges)
                {
                    if (sequence++ % wallStride != 0 ||
                        _minimapRenderedWallContourCount >= MaxRenderedMinimapWallContours)
                        continue;
                    int a = (int)(edge >> 32);
                    int b = (int)(edge & 0xFFFFFFFFUL);
                    if (_minimapHolographicStyle)
                    {
                        AppendMinimapContour(a, b, 18, 0.100f, 0.072f);
                        AppendMinimapContour(a, b, 16, 0.037f, 0.104f);
                    }
                    else
                        AppendMinimapContour(a, b, 16, 0.042f);
                    _minimapRenderedWallContourCount++;
                }
            }

            int drawCount = Mathf.Min(MaxRenderedMinimapPoints,
                                      _minimapVisibleIndices.Count);
            int actualRenderedDots = 0;

            // F10 dots remain available for scanner debugging; default contour
            // mode omits unconnected samples instead of drawing visual noise.
            if (_minimapHolographicStyle && _minimapShowFloorLinks)
                drawCount = 0;
            for (int n = 0; n < drawCount; n++)
            {
                // In the unlikely event we're still over capacity, sample
                // evenly across the candidate list, not just its newest end.
                int chosen = (int)((long)n * _minimapVisibleIndices.Count / drawCount);
                int i = _minimapVisibleIndices[chosen];
                Vector3 worldPoint = _minimapWorldPoints[i];
                Vector3 surfaceNormal = _minimapSurfaceNormals[i];

                float elevation = worldPoint.y - playerPosition.y;
                int elevationBand = elevation < -12f ? 0 :
                                    elevation > 12f ? 2 : 1;
                bool wall = surfaceNormal.y < 0.7f;
                if (HideMinimapOverhangAt(worldPoint, playerPosition))
                {
                    _minimapHiddenRoofDots++;
                    continue;
                }
                if (wall && (_minimapHolographicStyle || HideMinimapWallAt(worldPoint, playerPosition)))
                {
                    _minimapHiddenWallDots++;
                    continue;
                }
                // In F10-on mode, let the verified floor surface show through
                // instead of hiding each 3-4px triangle beneath a bright dot.
                // Unconnected ground and vertical walls remain dotted.
                if (_minimapShowFloorLinks &&
                    (wall ? _minimapPatchedWallPointIndices.Contains(i) :
                            _minimapPatchedPointIndices.Contains(i)))
                    continue;

                int materialIndex = elevationBand + (wall ? 3 : 0);
                int stackLayer = _minimapHolographicStyle && !wall &&
                    _minimapShowFloorLinks
                    ? GetMinimapOverhangLayer(worldPoint, playerPosition.y) : 0;
                if (stackLayer == 2) materialIndex = 19;
                else if (stackLayer == 1) materialIndex = 20;
                // In surface mode, isolated samples should read as fine
                // discovery detail, not opaque squares hiding filled floors.
                float halfSize = wall
                    ? (_minimapHolographicStyle && _minimapShowFloorLinks
                        ? 0.036f : 0.07f)
                    : (_minimapHolographicStyle && _minimapShowFloorLinks
                        ? (stackLayer == 2 ? 0.032f : 0.039f) : 0.12f);
                Vector3 p = ScaleWorldPoint(worldPoint);
                Quaternion alignment =
                    Quaternion.FromToRotation(Vector3.up, surfaceNormal);
                Vector3 right = alignment * Vector3.right * halfSize;
                Vector3 forward = alignment * Vector3.forward * halfSize;

                int start = _minimapVertices.Count;
                _minimapVertices.Add(p - right - forward);
                _minimapVertices.Add(p - right + forward);
                _minimapVertices.Add(p + right + forward);
                _minimapVertices.Add(p + right - forward);

                for (int j = 0; j < 4; j++)
                    _minimapNormals.Add(surfaceNormal);

                _minimapUVs.Add(new Vector2(0f, 0f));
                _minimapUVs.Add(new Vector2(0f, 1f));
                _minimapUVs.Add(new Vector2(1f, 1f));
                _minimapUVs.Add(new Vector2(1f, 0f));

                List<int> triangles = _minimapTriangles[materialIndex];
                // Two-sided square, so walls and floors don't vanish from
                // different camera angles.
                triangles.Add(start);
                triangles.Add(start + 1);
                triangles.Add(start + 2);
                triangles.Add(start);
                triangles.Add(start + 2);
                triangles.Add(start + 3);
                triangles.Add(start + 2);
                triangles.Add(start + 1);
                triangles.Add(start);
                triangles.Add(start + 3);
                triangles.Add(start + 2);
                triangles.Add(start);
                actualRenderedDots++;
            }

            yield return 0;
            // Draw a subset of verified floor connections. For large maps,
            // sample links across the entire discovery history, not only
            // the newest part, so old paths do not disappear in overview.
            // In holographic mode, verified SURFACES already represent the
            // links. Drawing thousands of link ribbons on top is what made
            // floors look like a bright rectangular wireframe.
            yield return 0;
            // Classic mode retains the original ribbon presentation.
            int linkCount = (_minimapShowFloorLinks &&
                !_minimapHolographicStyle) ? _minimapFloorLinks.Count : 0;
            int linkStride = Mathf.Max(1,
                Mathf.CeilToInt((float)linkCount / MaxRenderedMinimapLinks));
            int drawnLinks = 0;
            for (int l = 0; l < linkCount &&
                 drawnLinks < MaxRenderedMinimapLinks; l += linkStride)
            {
                MinimapFloorLink link = _minimapFloorLinks[l];
                Vector3 a = _minimapWorldPoints[link.A];
                Vector3 b = _minimapWorldPoints[link.B];
                Vector3 center = (a + b) * 0.5f;
                float dx = center.x - playerPosition.x;
                float dz = center.z - playerPosition.z;
                if (dx * dx + dz * dz > radiusSquared)
                    continue;

                float elevation = center.y - playerPosition.y;
                int band = elevation < -12f ? 0 : elevation > 12f ? 2 : 1;
                AppendMinimapFloorRibbon(link.A, link.B, band + 6);
                drawnLinks++;
            }
            _minimapRenderedLinkCount = drawnLinks;

            _minimapBuildStage = "upload";
            yield return 0;
            _minimapMesh.Clear();
            _minimapMesh.SetVertices(_minimapVertices);
            _minimapMesh.SetNormals(_minimapNormals);
            _minimapMesh.SetUVs(0, _minimapUVs);
            _minimapMesh.subMeshCount = _minimapTriangles.Length;
            for (int j = 0; j < _minimapTriangles.Length; j++)
                _minimapMesh.SetTriangles(_minimapTriangles[j], j, false);
            _minimapMesh.RecalculateBounds();

            _minimapRenderedPointCount = actualRenderedDots;
            _minimapMeshBuildCount++;
            _minimapBuildStage = "idle";
        }


        // Two independently validated height layers prevent overhead rock,
        // bridges and platforms from swallowing the path beneath them.
        // A near-player ray is only needed where the elevated pass is not
        // already sampling the player's current level.
        // v0.7.8: Prefer the reachable ground around player height as the
        // PRIMARY layer. Roof hits from the high ray are kept as an additional
        // layer only when genuinely above that ground. The old scanner split
        // the SAME continuous path between its upper and lower grids at a
        // roof boundary, preventing its triangles from joining.
        private void ScanTerrainIntoMinimap(
            Vector3 center, int radiusSteps, float spacing,
            float rayHeight, float rayDistance)
        {
            int worldMask = LayerMask.GetMask("World");
            if (worldMask == 0)
                return;

            bool wide = spacing > 4.1f;
            int side = radiusSteps * 2 + 1;
            int[,] groundGrid = new int[side, side];
            int[,] roofGrid = new int[side, side];

            // Re-use fixed positions: no new near-duplicate point cloud
            // every time the player walks a few centimeters.
            float anchorX = Mathf.Round(center.x / spacing) * spacing;
            float anchorZ = Mathf.Round(center.z / spacing) * spacing;

            for (int x = -radiusSteps; x <= radiusSteps; x++)
                for (int z = -radiusSteps; z <= radiusSteps; z++)
                {
                    float worldX = anchorX + x * spacing;
                    float worldZ = anchorZ + z * spacing;
                    RaycastHit upper;
                    Vector3 highOrigin = new Vector3(
                        worldX, center.y + rayHeight, worldZ);
                    bool upperValid = Physics.Raycast(highOrigin, Vector3.down,
                        out upper, rayDistance, worldMask,
                        QueryTriggerInteraction.Ignore) &&
                        upper.normal.y >= 0.35f;

                    // A ray starting just above the PLAYER is not blocked by
                    // ceilings farther overhead. This is the level we want to
                    // connect across roof edges and open-air path segments.
                    RaycastHit near;
                    Vector3 nearOrigin = new Vector3(
                        worldX, center.y + 1.75f, worldZ);
                    float nearReach = Mathf.Min(rayDistance, 210f);
                    bool nearValid;
                    // A high ray already proves the near ray's first hit when
                    // that hit lies BELOW the near ray origin. Avoid a second
                    // physics query in ordinary open-air terrain; pay for two
                    // rays only when a roof may block the higher one.
                    if (upperValid && upper.point.y < nearOrigin.y - 0.02f &&
                        nearOrigin.y - upper.point.y < nearReach - 0.1f)
                    {
                        near = upper;
                        nearValid = true;
                    }
                    else
                    {
                        nearValid = Physics.Raycast(nearOrigin, Vector3.down,
                            out near, nearReach, worldMask,
                            QueryTriggerInteraction.Ignore) &&
                            near.normal.y >= 0.35f;
                    }

                    int ix = x + radiusSteps;
                    int iz = z + radiusSteps;
                    if (nearValid)
                    {
                        int ground = AddMinimapPoint(near.point, near.normal);
                        groundGrid[ix, iz] = ground + 1;

                        // Retain a different roof, without stealing this
                        // column from the ground path under it.
                        if (upperValid && upper.point.y > near.point.y + 2.5f)
                        {
                            int roof = AddMinimapPoint(upper.point, upper.normal);
                            roofGrid[ix, iz] = roof + 1;
                            if (_minimapUnderpassPointIndices.Add(ground))
                                _minimapUnderpassSamples++;
                        }
                    }
                    else if (upperValid)
                    {
                        // No near-level ground was reached. Still discover the
                        // distant ledge or raised platform seen by the high ray.
                        groundGrid[ix, iz] =
                            AddMinimapPoint(upper.point, upper.normal) + 1;
                    }
                }

            // Do not bridge two DIFFERENT elevations. Connecting the near
            // grid independently ensures a walkable path keeps its triangles
            // when the roof abruptly ends above it.
            BuildMinimapFloorScanGrid(groundGrid, wide, worldMask);
            BuildMinimapFloorScanGrid(roofGrid, wide, worldMask);
            if (wide)
            {
                int count = (side - 1) * (side - 1);
                _wideFloorCellCursor = (_wideFloorCellCursor +
                    Mathf.Min(WideFloorCellsPerScan, count)) % count;
            }
        }

        private void BuildMinimapFloorScanGrid(
            int[,] grid, bool wide, int worldMask)
        {
            int side = grid.GetLength(0);
            if (wide)
            {
                int cellsPerSide = side - 1;
                int cellCount = cellsPerSide * cellsPerSide;
                int checks = Mathf.Min(WideFloorCellsPerScan, cellCount);
                // Reuse the cursor for both layers, then advance once.
                for (int i = 0; i < checks; i++)
                {
                    int sequence = (_wideFloorCellCursor + i) % cellCount;
                    int cellIndex = cellCount == WideFloorCellOrder.Length
                        ? WideFloorCellOrder[sequence] : sequence;
                    int cellX = cellIndex / cellsPerSide;
                    int cellZ = cellIndex % cellsPerSide;
                    TryAddWideMinimapFloorCell(grid,
                        cellX, cellZ, worldMask);
                }
                // Upper and lower calls share a cursor. Advance once after
                // the second grid, coordinated by the caller.
                return;
            }

            for (int x = 0; x < side; x++)
                for (int z = 0; z < side; z++)
                {
                    int index = grid[x, z] - 1;
                    if (index < 0)
                        continue;
                    if (x + 1 < side)
                        TryAddMinimapFloorLink(index,
                            grid[x + 1, z] - 1, worldMask);
                    if (z + 1 < side)
                        TryAddMinimapFloorLink(index,
                            grid[x, z + 1] - 1, worldMask);
                }

            for (int x = 0; x < side - 1; x++)
                for (int z = 0; z < side - 1; z++)
                {
                    int a = grid[x, z] - 1;
                    int b = grid[x + 1, z] - 1;
                    int c = grid[x + 1, z + 1] - 1;
                    int d = grid[x, z + 1] - 1;
                    // v0.7.8: Validate each half independently. Previously ONE
                    // missing corner discarded BOTH triangles of the cell. This
                    // caused checkerboard gaps under overhangs and around cliffs.
                    // Any triangle still passes the original center raycasts,
                    // normal and 3.5m vertical-difference checks.
                    if (a >= 0 && b >= 0 && c >= 0 &&
                        HasMinimapFloorLink(a, b) && HasMinimapFloorLink(b, c))
                    {
                        Vector3 centerABC =
                            (_minimapWorldPoints[a] + _minimapWorldPoints[c]) * 0.5f;
                        TryAddMinimapFloorPatch(a, b, c, worldMask, centerABC);
                    }
                    if (a >= 0 && c >= 0 && d >= 0 &&
                        HasMinimapFloorLink(c, d) && HasMinimapFloorLink(d, a))
                    {
                        Vector3 centerACD =
                            (_minimapWorldPoints[a] + _minimapWorldPoints[c]) * 0.5f;
                        TryAddMinimapFloorPatch(a, c, d, worldMask, centerACD);
                    }

                    // If the usual diagonal has an absent corner, the OTHER
                    // three corners may still form a supported half-cell.
                    // Validate its long diagonal at the midpoint as well.
                    if (c < 0 && a >= 0 && b >= 0 && d >= 0 &&
                        HasMinimapFloorLink(a, b) && HasMinimapFloorLink(a, d))
                    {
                        Vector3 centerBD =
                            (_minimapWorldPoints[b] + _minimapWorldPoints[d]) * 0.5f;
                        TryAddMinimapFloorPatch(a, b, d, worldMask, centerBD);
                    }
                    if (a < 0 && b >= 0 && c >= 0 && d >= 0 &&
                        HasMinimapFloorLink(b, c) && HasMinimapFloorLink(c, d))
                    {
                        Vector3 centerBD =
                            (_minimapWorldPoints[b] + _minimapWorldPoints[d]) * 0.5f;
                        TryAddMinimapFloorPatch(b, c, d, worldMask, centerBD);
                    }
                }
        }

        private void ScanVerticalTerrainIntoMinimap(Vector3 center)
        {
            int worldMask = LayerMask.GetMask("World");

            if (worldMask == 0)
                return;

            const int directions = MinimapWallDirections;
            const float scanDistance = 60f;
            int heightCount = MinimapVerticalScanHeights.Length;
            int[,,] wallHits = new int[2, directions, heightCount];

            // Scan at multiple elevations around the player.
            // Reuse a shared array rather than allocating every scan.

            for (int angleIndex = 0;
                 angleIndex < directions;
                 angleIndex++)
            {
                float angle =
                    angleIndex * Mathf.PI * 2f / directions;

                Vector3 horizontalDirection = new Vector3(
                    Mathf.Cos(angle),
                    0f,
                    Mathf.Sin(angle)
                );

                for (int heightIndex = 0; heightIndex < heightCount; heightIndex++)
                {
                    float height = MinimapVerticalScanHeights[heightIndex];
                    Vector3 origin =
                        center + Vector3.up * height;

                    // One horizontal ray and one angled downward.
                    for (int pitch = 0; pitch < 2; pitch++)
                    {
                        Vector3 direction = horizontalDirection;

                        if (pitch == 1)
                        {
                            direction = (
                                horizontalDirection +
                                Vector3.down * 0.4f
                            ).normalized;
                        }

                        RaycastHit hit;

                        if (Physics.Raycast(
                            origin,
                            direction,
                            out hit,
                            scanDistance,
                            worldMask,
                            QueryTriggerInteraction.Ignore))
                        {
                            // Floors are already handled by our
                            // downward scanner. Focus on steeper
                            // surfaces and undersides here.
                            if (hit.normal.y > 0.7f)
                                continue;

                            int index = AddMinimapPoint(hit.point, hit.normal);
                            if (Mathf.Abs(hit.normal.y) <= 0.55f)
                                wallHits[pitch, angleIndex, heightIndex] = index + 1;
                        }
                    }
                }
            }

            // Join only neighbors measured in this same scan, never random
            // points that happen to project near each other on the minimap.
            int cellsPerPitch = directions * (heightCount - 1);
            int cellCount = cellsPerPitch * 2;
            int checks = Mathf.Min(WallCellsPerScan, cellCount);
            for (int i = 0; i < checks; i++)
            {
                int cell = (_wallCellCursor + i) % cellCount;
                int pitch = cell / cellsPerPitch;
                int local = cell % cellsPerPitch;
                int angleIndex = local / (heightCount - 1);
                int heightIndex = local % (heightCount - 1);
                int nextAngle = (angleIndex + 1) % directions;

                TryAddMinimapWallPatch(
                    wallHits[pitch, angleIndex, heightIndex] - 1,
                    wallHits[pitch, nextAngle, heightIndex] - 1,
                    wallHits[pitch, nextAngle, heightIndex + 1] - 1,
                    wallHits[pitch, angleIndex, heightIndex + 1] - 1,
                    worldMask);
            }
            _wallCellCursor = (_wallCellCursor + checks) % cellCount;

            // Fewer samples are required to build a narrow vertical strip
            // than an entire four-corner quad. Prioritize horizontal rays:
            // their height rows are less distorted than downward-pitched rays.
            int stripCells = directions * (heightCount - 1);
            int stripChecks = Mathf.Min(WallStripCellsPerScan, stripCells);
            for (int i = 0; i < stripChecks; i++)
            {
                int cell = (_wallStripCursor + i) % stripCells;
                int angle = cell / (heightCount - 1);
                int height = cell % (heightCount - 1);
                TryAddMinimapWallStrip(
                    wallHits[0, angle, height] - 1,
                    wallHits[0, angle, height + 1] - 1,
                    worldMask);
            }
            _wallStripCursor = (_wallStripCursor + stripChecks) % stripCells;
        }

        private bool CanReviveForTesting(
            CharacterMaster master,
            out ReviveLibrary.CanReviveInfo info)
        {
            info = new ReviveLibrary.CanReviveInfo();

            return isActiveAndEnabled && _instance == this && NetworkServer.active &&
                   Run.instance != null && Run.instance.participatingPlayerCount == 1 &&
                   Stage.instance != null &&
                   _playerMaster != null &&
                   master == _playerMaster &&
                   _reviveThisDeath;
        }



        private void OnReviveStarted(
            CharacterMaster master,
            ReviveLibrary.CanReviveInfo info)
        {
            _waitingForRevivedBody = true;

            Logger.LogInfo(
                "[REVIVE] Custom revival accepted for player."
            );
        }
        [ConCommand(
    commandName = "sc_clear_minimap",
    flags = ConVarFlags.SenderMustBeServer,
    helpText = "Debug: clear stored minimap terrain points."
)]
        private static void CCClearMinimap(ConCommandArgs args)
        {
            if (_instance == null)
                return;

            _instance.ClearMinimapPoints();
            Debug.Log("[Second Chance] Minimap points cleared.");
            Chat.AddMessage("[Second Chance] Minimap cleared.");
        }

        [ConCommand(
            commandName = "sc_scan_terrain",
            flags = ConVarFlags.SenderMustBeServer,
            helpText = "Debug: scan nearby terrain for the 3D minimap."
        )]
        private static void CCScanTerrain(ConCommandArgs args)
        {
            // Never accidentally wake the resource-heavy terrain mapper
            // while the user is running Second Chance in recovery-only mode.
            if (_instance != null && !_instance._minimapEnabled.Value)
            {
                Chat.AddMessage("[Second Chance] Minimap is off. Press F6 to enable terrain scanning.");
                return;
            }
            if (_instance == null || !Run.instance || !Stage.instance)
            {
                Debug.Log("[Second Chance] No active stage to scan.");
                return;
            }

            LocalUser user = LocalUserManager.GetFirstLocalUser();
            CharacterBody body = user != null ? user.cachedBody : null;

            if (!body)
            {
                Debug.Log("[Second Chance] No player body found.");
                return;
            }

            int worldMask = LayerMask.GetMask("World");

            if (worldMask == 0)
            {
                Debug.Log("[Second Chance] World collision layer not found.");
                return;
            }

            Vector3 center = body.footPosition;

            int hitCount = 0;
            float lowest = float.PositiveInfinity;
            float highest = float.NegativeInfinity;

            // Scan a 9 x 9 grid at 6-meter intervals.
            for (int x = -4; x <= 4; x++)
            {
                for (int z = -4; z <= 4; z++)
                {
                    Vector3 origin = center +
                        new Vector3(x * 6f, 35f, z * 6f);

                    RaycastHit hit;

                    if (Physics.Raycast(
                        origin,
                        Vector3.down,
                        out hit,
                        90f,
                        worldMask,
                        QueryTriggerInteraction.Ignore))
                    {
                        // Skip nearly vertical walls.
                        if (hit.normal.y < 0.35f)
                            continue;

                        hitCount++;
                        _instance.AddMinimapPoint(hit.point, hit.normal);
                        lowest = Mathf.Min(lowest, hit.point.y);
                        highest = Mathf.Max(highest, hit.point.y);

                        // Log a few actual 3D positions.
                        if (hitCount <= 5)
                        {
                            Debug.Log(
                                "[TERRAIN POINT] " + hit.point
                            );
                        }
                    }
                }
            }

            string result =
                "[TERRAIN SCAN] Found " + hitCount +
                " ground points out of 81.";


            if (hitCount > 0)
            {
                result += " Height range: " +
                    lowest.ToString("F1") + " to " +
                    highest.ToString("F1");
            }

            // Update the minimap with newly scanned terrain.
            _instance.RebuildMinimapMesh(body.footPosition);
            _instance._minimapMeshDirty = false;

            // Add the stored and rendered point counts.
            result += " | Stored: " +
                _instance._minimapWorldPoints.Count +
                " | Rendered: " +
                _instance._minimapRenderedPointCount +
                " | Floor links: " + _instance._minimapFloorLinks.Count +
                " (" + _instance._minimapRenderedLinkCount + " drawn)" +
                " | Floor patches: " + _instance._minimapFloorPatches.Count +
                " (" + _instance._minimapRenderedPatchCount + " drawn)" +
                " | Wide floor patches: " + _instance._minimapStoredWidePatchCount +
                " (" + _instance._minimapRenderedWidePatchCount + " drawn)" +
                " | Wall patches: " + _instance._minimapWallPatches.Count +
                " (" + _instance._minimapRenderedWallPatchCount + " drawn)" +
                " | Wall strips: " + _instance._minimapWallStrips.Count +
                " (" + _instance._minimapRenderedWallStripCount + " drawn)" +
                " | Contours: " + _instance._minimapRenderedFloorContourCount +
                " floor, " + _instance._minimapRenderedWallContourCount + " wall" +
                " | Continuous paths: " + _instance._minimapContourPathsRendered +
                " | Contour interval: " + _instance._minimapContourInterval.Value + "m" +
                " | Height tiers: " + _instance._minimapRenderedFloorElevationContours +
                " floor, " + _instance._minimapRenderedWallElevationContours + " wall" +
                " | Silhouettes: " + _instance._minimapRenderedHolographicSilhouettes +
                " | Style: " + (_instance._minimapHolographicStyle ?
                    "Holographic" : "Classic (legacy outlines)") +
                " | Mesh: " + _instance._minimapLastMeshBuildMs.ToString("F1") +
                "ms (worst " + _instance._minimapWorstMeshBuildMs.ToString("F1") +
                "ms, builds " + _instance._minimapMeshBuildCount + ")" +
                " | Worst mesh slice: " + _instance._minimapWorstSliceMs.ToString("F1") + "ms" +
                " | View: Cutaway" +
                " | Underpass hits: " + _instance._minimapUnderpassSamples +
                " | Hidden roofs: " + _instance._minimapHiddenRoofPatches +
                " patches, " + _instance._minimapHiddenRoofDots + " dots" +
                " | Muted roofs: " + _instance._minimapMutedOverheadPatches +
                " | Sheltered floor: " + _instance._minimapHighlightedUnderpassPatches +
                " | Hidden walls: " + _instance._minimapHiddenWallPatches +
                " patches, " + _instance._minimapHiddenWallStrips +
                " strips, " + _instance._minimapHiddenWallDots + " dots";

            Debug.Log(result);
            Chat.AddMessage(result);

        } // Closes CCScanTerrain()

        [ConCommand(
            commandName = "sc_reset_retries",
            flags = ConVarFlags.SenderMustBeServer,
            helpText = "Debug: reset Second Chance stage retries."
        )]
        private static void CCResetRetries(ConCommandArgs args)
        {
            if (_instance == null || !Run.instance || !Stage.instance)
            {
                Debug.Log("[Second Chance] No active run to reset.");
                return;
            }

            // Reset the number of retries consumed.
            _instance._usedStageRetries.Value = 0;

            // Keep the current run's identity unchanged.
            // Otherwise checkpoint loading could reset it again.

            // Immediately update the heart counter.
            _instance.RefreshRetryHeartsHud();

            int remaining = _instance.GetRemainingStageRetries();

            Debug.Log(
                "[Second Chance] DEBUG: Stage retries restored to " +
                remaining + "/" + _instance._maxStageRetries.Value
            );

            Chat.AddMessage(
                "[Second Chance] Debug: Stage retries restored (" +
                remaining + " remaining)."
            );
        }

        [System.Serializable]
        private sealed class ContourSnapshot
        {
            public NativeTerrainContours.SourceDiagnostic[] terrainSources;
            public int sourceFaces,sourceEvictions,pendingSourceMeshes;
            public int cachedSurfaceFaces,publishedSurfaceEvictions,pendingSurfaceCells,radarRevealedCells;
            public bool surfaceIndexPending,surfaceCacheWaiting;
            public int terrainRenderPages,pendingTerrainRenderPages,sweepVisiblePages;
            public float sweepPeriod,sweepTrail;
            public float equipmentCentreError,equipmentGap;
            public string equipmentAnchor;
            public float routeProjectionError;
            public double routeAverageRenderMilliseconds;
            public int mapRendersGated, mapRendersSkipped, routeRendersSkipped;
            public int floorLayerNodes, floorLayerStackedColumns, floorLayerDimmedFaces;
            public FloorProbe[] floorProbes;
            public string[] currencyHierarchy;
            public Vector3[] points;
            public MinimapInteractables.MarkerSnapshot[] markers;
            public float maximumIconErrorPixels;
            public int completedSurfaceChunks;
            public int exploredTerrainCells;
            public int nativeSurfaceFaces;
            public int[] floorTriangles;
            public int[] wallTriangles;
            public float interval;
            public Vector3 player;
            public int nativeMeshes;
            public int nativeSegments;
            public int structureSegments;
            public int knownInteractables;
            public int visibleInteractables;
            public int discoveredVolumes;
            public int readableMeshes;
            public int unreadableMeshes;
        }

        [System.Serializable]
        private sealed class FloorProbe
        {
            public Vector3 point;
            public int colliderId;
            public string name;
            public float physicsNormalY,windingNormalY,determinant;
            public bool visibleFloor;
        }

        private FloorProbe[] ProbeMinimapFloors(Vector3 player)
        {
            var result=new List<FloorProbe>();
            for(int x=-4;x<=4;x++) for(int z=-4;z<=4;z++)
            {
                if(!Physics.Raycast(player+new Vector3(x*20,12,z*20),Vector3.down,out RaycastHit hit,1000,
                    LayerMask.GetMask("World"),QueryTriggerInteraction.Ignore)) continue;
                var probe=new FloorProbe {point=hit.point,colliderId=hit.collider.GetInstanceID(),name=hit.collider.name,
                    physicsNormalY=hit.normal.y,visibleFloor=_nativeTerrainContours.HasVisibleFloor(hit.point)};
                var collider=hit.collider as MeshCollider;
                if(collider && collider.sharedMesh && collider.sharedMesh.isReadable && hit.triangleIndex>=0)
                {
                    var mesh=collider.sharedMesh;var v=mesh.vertices;var t=mesh.triangles;int i=hit.triangleIndex*3;
                    if(i+2<t.Length)
                    {
                        var m=collider.transform.localToWorldMatrix;probe.determinant=m.determinant;
                        var a=m.MultiplyPoint3x4(v[t[i]]);var b=m.MultiplyPoint3x4(v[t[i+1]]);var c=m.MultiplyPoint3x4(v[t[i+2]]);
                        probe.windingNormalY=Vector3.Cross(b-a,c-a).normalized.y;
                    }
                }
                result.Add(probe);
            }
            return result.ToArray();
        }

        private string[] CurrencyHierarchy()
        {
            var result=new List<string>();
            if(_cachedMinimapHud && _cachedMinimapHud.moneyText)
                for(Transform t=_cachedMinimapHud.moneyText.transform;t && result.Count<5;t=t.parent)
                {
                    var rect=t as RectTransform;
                    result.Add(t.name+" "+(rect?rect.rect.ToString():""));
                }
            if(_cachedMinimapHud && _cachedMinimapHud.moneyText && _cachedMinimapHud.mainContainer)
                foreach(var rect in _cachedMinimapHud.moneyText.transform.parent.GetComponentsInChildren<RectTransform>(true))
                {
                    if(result.Count>=40) break;
                    rect.GetWorldCorners(_currencyCorners);
                    var a=_cachedMinimapHud.mainContainer.transform.InverseTransformPoint(_currencyCorners[0]);
                    var b=_cachedMinimapHud.mainContainer.transform.InverseTransformPoint(_currencyCorners[2]);
                    result.Add(rect.name+" active="+rect.gameObject.activeInHierarchy+" corners="+a+" / "+b);
                }
            return result.ToArray();
        }

        [ConCommand(commandName="sc_test_position",flags=ConVarFlags.SenderMustBeServer,
            helpText="Debug: move the solo test survivor to world x y z for repeatable map comparisons.")]
        private static void CCTestPosition(ConCommandArgs args)
        {
            if(!Run.instance || Run.instance.participatingPlayerCount!=1 || args.Count!=3) return;
            var body=LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if(!body) return;
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            var style=System.Globalization.NumberStyles.Float;
            if(!float.TryParse(args[0],style,culture,out float x) ||
                !float.TryParse(args[1],style,culture,out float y) ||
                !float.TryParse(args[2],style,culture,out float z) ||
                float.IsNaN(x+y+z) || float.IsInfinity(x+y+z)) return;
            TeleportHelper.TeleportBody(body,new Vector3(x,y,z),false);
            if(body.characterMotor) body.characterMotor.velocity=Vector3.zero;
        }

        // Live checks used DebugToolkit's next_stage/god, which broke on game
        // build 1.5.1 (v0.7.75 check). These solo-only stand-ins keep map
        // comparisons repeatable without it.
        [ConCommand(commandName="sc_test_stage",flags=ConVarFlags.SenderMustBeServer,
            helpText="Debug: solo test run only. Advance to the named stage, e.g. sc_test_stage dampcavesimple.")]
        private static void CCTestStage(ConCommandArgs args)
        {
            if(!Run.instance || !UnityEngine.Networking.NetworkServer.active || Run.instance.participatingPlayerCount!=1 || args.Count!=1) return;
            var scene=SceneCatalog.FindSceneDef(args[0]);
            if(!scene){Debug.Log("[MINIMAP] sc_test_stage: no scene named "+args[0]);return;}
            Run.instance.AdvanceStage(scene);
        }

        [ConCommand(commandName="sc_test_god",flags=ConVarFlags.SenderMustBeServer,
            helpText="Debug: solo test run only. sc_test_god 1|0 toggles invulnerability for the test survivor.")]
        private static void CCTestGod(ConCommandArgs args)
        {
            if(!Run.instance || !UnityEngine.Networking.NetworkServer.active || Run.instance.participatingPlayerCount!=1 || args.Count!=1) return;
            var body=LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if(!body || !body.healthComponent) return;
            body.healthComponent.godMode=args[0]=="1";
            Debug.Log("[MINIMAP] sc_test_god "+body.healthComponent.godMode);
        }

        [ConCommand(commandName = "sc_export_contours", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Debug: export discovered contour input and collider readability to the test profile.")]
        private static void CCExportContours(ConCommandArgs args)
        {
            if (_instance == null || !_instance._minimapEnabled.Value || !Run.instance)
                return;
            LocalUser user = LocalUserManager.GetFirstLocalUser();
            CharacterBody body = user != null ? user.cachedBody : null;
            if (!body) return;
            try
            {
                List<int> floors = new List<int>();
                foreach (MinimapFloorPatch face in _instance._minimapFloorPatches)
                { floors.Add(face.A); floors.Add(face.B); floors.Add(face.C); }
                List<int> walls = new List<int>();
                foreach (MinimapWallPatch face in _instance._minimapWallPatches)
                { walls.Add(face.A); walls.Add(face.B); walls.Add(face.C);
                  walls.Add(face.A); walls.Add(face.C); walls.Add(face.D); }
                int readable = 0, unreadable = 0;
                foreach (Collider collider in Physics.OverlapSphere(body.footPosition, 140f,
                    LayerMask.GetMask("World"), QueryTriggerInteraction.Ignore))
                {
                    MeshCollider meshCollider = collider as MeshCollider;
                    if (!meshCollider || !meshCollider.sharedMesh) continue;
                    if (meshCollider.sharedMesh.isReadable) readable++; else unreadable++;
                }
                _instance._minimapInteractables.Update(_instance._minimapRawImage,_instance._minimapCamera,
                    _instance._minimapPointsHolder,_instance.ScaleMarkerPoint,body,_instance._minimapRevealRadius.Value,
                    null,_instance._minimapHolographicStyle);
                var markerSnapshots=_instance._minimapInteractables.Diagnostics(_instance._minimapRawImage,
                    _instance._minimapCamera,_instance._minimapPointsHolder,_instance.ScaleMarkerPoint);
                ContourSnapshot snapshot = new ContourSnapshot {
                    terrainRenderPages=_instance._minimapSurfaceRenderer?.PageCount??0,
                    sweepVisiblePages=_instance._minimapSurfaceRenderer?.SweepVisiblePages??0,
                    sweepPeriod=RadarSweep.Period,sweepTrail=RadarSweep.Trail,
                    pendingTerrainRenderPages=_instance._minimapSurfaceRenderer?.PendingPages??0,
                    routeProjectionError=_instance._minimapRouteWindow.ProjectionError,
                    routeAverageRenderMilliseconds=_instance._minimapRouteWindow.AverageRenderMilliseconds,
                    mapRendersGated=_instance._minimapRenderGate.Rendered,
                    mapRendersSkipped=_instance._minimapRenderGate.Skipped,
                    routeRendersSkipped=_instance._minimapRouteWindow.SkippedRenders,
                    floorLayerNodes=_instance._walkableLayers.NodeCount,
                    floorLayerStackedColumns=_instance._walkableLayers.StackedColumns,
                    floorLayerDimmedFaces=_instance._minimapSurfaceRenderer?.DimmedFaces??0,
                    terrainSources=_instance._nativeTerrainContours.Diagnostics(),
                    sourceFaces=_instance._nativeTerrainContours.SourceFaces,
                    sourceEvictions=_instance._nativeTerrainContours.Evictions,
                    pendingSourceMeshes=_instance._nativeTerrainContours.PendingMeshes,
                    cachedSurfaceFaces=_instance._nativeTerrainContours.CachedSurfaceFaces,
                    radarRevealedCells=_instance._nativeTerrainContours.RadarRevealedCells,
                    publishedSurfaceEvictions=_instance._nativeTerrainContours.PublishedSurfaceEvictions,
                    pendingSurfaceCells=_instance._nativeTerrainContours.PendingSurfaceCells,
                    surfaceIndexPending=_instance._nativeTerrainContours.SurfaceIndexPending,
                    surfaceCacheWaiting=_instance._nativeTerrainContours.SurfaceCacheWaiting,
                    equipmentCentreError=_instance._minimapEquipmentCentreError,equipmentGap=_instance._minimapEquipmentGap,equipmentAnchor=_instance._minimapEquipmentAnchor,
                    floorProbes=_instance.ProbeMinimapFloors(body.footPosition),
                    currencyHierarchy=_instance.CurrencyHierarchy(),
                    markers=markerSnapshots,maximumIconErrorPixels=_instance._minimapInteractables.MaximumProjectionErrorPixels,
                    points = _instance._minimapWorldPoints.ToArray(),
                    completedSurfaceChunks = _instance._nativeTerrainContours.CompletedChunks,
                    exploredTerrainCells = _instance._nativeTerrainContours.ExploredCells,
                    nativeSurfaceFaces = _instance._nativeTerrainContours.VisibleSurfaceCount,
                    floorTriangles = floors.ToArray(), wallTriangles = walls.ToArray(),
                    interval = _instance._minimapContourInterval.Value, player = body.footPosition,
                    nativeMeshes = _instance._nativeTerrainContours.MeshCount,
                    nativeSegments = _instance._nativeTerrainContours.SegmentCount,
                    structureSegments = _instance._minimapStructureSegments,
                    knownInteractables = _instance._minimapInteractables.KnownCount,
                    visibleInteractables = _instance._minimapInteractables.VisibleCount,
                    discoveredVolumes = _instance._minimapInteractables.DiscoveredCells,
                    readableMeshes = readable, unreadableMeshes = unreadable
                };
                string file = System.IO.Path.Combine(Paths.BepInExRootPath, "SecondChance-contour-snapshot.json");
                System.IO.File.WriteAllText(file, JsonUtility.ToJson(snapshot));
                // Capture the mod's own RenderTexture, not the desktop or game HUD.
                if (_instance._minimapTexture && _instance._minimapCamera)
                {
                    RenderTexture previous = RenderTexture.active;
                    Texture2D capture = null;
                    try
                    {
                        _instance._minimapCamera.Render();
                        RenderTexture.active = _instance._minimapTexture;
                        capture = new Texture2D(_instance._minimapTexture.width,
                            _instance._minimapTexture.height, TextureFormat.RGB24, false);
                        capture.ReadPixels(new Rect(0, 0, capture.width, capture.height), 0, 0);
                        capture.Apply();
                        System.IO.File.WriteAllBytes(System.IO.Path.ChangeExtension(file, ".png"), capture.EncodeToPNG());
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        if (capture) Destroy(capture);
                    }
                }
                _instance.Logger.LogInfo("[CONTOURS] Exported " + floors.Count / 3 + " floor faces, " +
                    walls.Count / 3 + " wall faces; readable meshes " + readable +
                    ", unreadable " + unreadable + "; cached native meshes " + snapshot.nativeMeshes +
                    ", segments " + snapshot.nativeSegments + "; explored terrain cells " + snapshot.exploredTerrainCells + "; complete chunks " + snapshot.completedSurfaceChunks + "; native surface faces " + snapshot.nativeSurfaceFaces + "; structure strokes " + snapshot.structureSegments +
                    "; interactables " + snapshot.visibleInteractables + "/" + snapshot.knownInteractables +
                    "; icon error px " + snapshot.maximumIconErrorPixels.ToString("F3") + "; visited volumes " + snapshot.discoveredVolumes + ". " + file);
            }
            catch (System.Exception ex)
            { _instance.Logger.LogError("[CONTOURS] Diagnostic export failed: " + ex); }
        }

        private void HideOptionalVisuals()
        {
            // Cleanup failures must never prevent stage capture, F8 or revival.
            try { ClearOwnedRadarMarkers(); }
            catch (System.Exception ex) { Logger.LogError("[RADAR] Cleanup failed: " + ex); }
            try { ApplyMinimapRuntimeState(false); }
            catch (System.Exception ex) { Logger.LogError("[MINIMAP] Cleanup failed: " + ex); }
            SetRetryHeartsHudVisible(false);
        }

        private void OnDisable()
        {
            RestoreRetryButton();
            HideOptionalVisuals();
        }

        private void OnDestroy()
        {
            SaveMapCache(true);
            CancelMinimapBuild();
            ClearPorthole();
            _minimapRouteWindow.Clear();
            _minimapSurfaceRenderer?.Clear();
            _minimapInteractables.Clear();
            RestoreRetryButton();
            ClearOwnedRadarMarkers();
            GlobalEventManager.onCharacterDeathServer -= OnCharacterDeath;
            if (_instance == this)
                _instance = null;

            if (_retryHeartsObject)
                Destroy(_retryHeartsObject);
            DestroyWholeStage();
            if (_minimapCamera)
                _minimapCamera.targetTexture = null;
            if (_minimapTexture)
            {
                _minimapTexture.Release();
                Destroy(_minimapTexture);
            }

            if (_minimapPanelObject)
                Destroy(_minimapPanelObject);

            if (_minimapSceneRoot)
                Destroy(_minimapSceneRoot);
            if (_minimapMesh)
                Destroy(_minimapMesh);

            for (int i = 0; i < _minimapTerrainMaterials.Length; i++)
                if (_minimapTerrainMaterials[i])
                    Destroy(_minimapTerrainMaterials[i]);

            if (_minimapRadarMaterial)
                Destroy(_minimapRadarMaterial);
            if (_minimapRadarMesh)
                Destroy(_minimapRadarMesh);

            if (_minimapMarkerMaterial)
                Destroy(_minimapMarkerMaterial);
            if (_minimapMarkerMesh)
                Destroy(_minimapMarkerMesh);
        }
    }
}
