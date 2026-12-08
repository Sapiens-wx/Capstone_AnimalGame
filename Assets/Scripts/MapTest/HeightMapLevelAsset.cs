using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace AnimalGame.MapTest
{
#if UNITY_EDITOR
    public enum StaticWaterFlowPaintMode
    {
        Direction,
        StrokeDirection,
        Speed
    }

    public enum StaticWaterDepthPaintMode
    {
        Set = 0,
        Add = 1,
        Subtract = 2,
        Smooth = 3,
        Erase = 4
    }

    public enum TerrainSurfaceTransitionMode
    {
        Hard = 0,
        Alpha = 1,
        Noisy = 2,
        Hybrid = 3
    }

    [Serializable]
    public sealed class TerrainSurfaceDefinition
    {
        [FormerlySerializedAs("terrainId")]
        [SerializeField] private TerrainKind terrain = TerrainKind.Grass;
        [SerializeField] private string displayName = "Terrain";
        [SerializeField] private Texture2D patternTexture;
        [SerializeField] private Color tint = Color.white;
        [SerializeField, Range(0f, 1f)] private float opacity = 0.35f;
        [SerializeField, Min(0.1f)] private float tileSizeMeters = 8f;
        [SerializeField] private TerrainSurfaceTransitionMode transitionMode =
            TerrainSurfaceTransitionMode.Hybrid;
        [SerializeField, Range(0.25f, 2f)]
        private float transitionWidthMultiplier = 1f;
        [SerializeField, Range(0f, 2f)]
        private float noiseStrengthMultiplier = 1f;

        public TerrainKind Terrain => terrain;
        public string DisplayName => string.IsNullOrWhiteSpace(displayName)
            ? terrain.ToString()
            : displayName;
        public Texture2D PatternTexture => patternTexture;
        public Color Tint => tint;
        public float Opacity => opacity;
        public float TileSizeMeters => tileSizeMeters;
        public TerrainSurfaceTransitionMode TransitionMode => transitionMode;
        public float TransitionWidthMultiplier => transitionWidthMultiplier;
        public float NoiseStrengthMultiplier => noiseStrengthMultiplier;
        public bool IsUsable => terrain != TerrainKind.Unknown
            && Enum.IsDefined(typeof(TerrainKind), terrain) && patternTexture != null;

        public TerrainSurfaceDefinition Copy() => (TerrainSurfaceDefinition)MemberwiseClone();

        public TerrainSurfaceDefinition()
        {
        }

        public TerrainSurfaceDefinition(
            TerrainKind terrain,
            string name,
            Texture2D texture,
            Color surfaceTint,
            float surfaceOpacity,
            float surfaceTileSizeMeters)
        {
            this.terrain = terrain;
            displayName = name;
            patternTexture = texture;
            tint = surfaceTint;
            opacity = Mathf.Clamp01(surfaceOpacity);
            tileSizeMeters = Mathf.Max(0.1f, surfaceTileSizeMeters);
            transitionMode = TerrainSurfaceTransitionMode.Hybrid;
            transitionWidthMultiplier = 1f;
            noiseStrengthMultiplier = 1f;
        }

        public void Validate()
        {
            opacity = Mathf.Clamp01(opacity);
            tileSizeMeters = Mathf.Max(0.1f, tileSizeMeters);
            transitionWidthMultiplier = Mathf.Clamp(
                transitionWidthMultiplier,
                0.25f,
                2f);
            noiseStrengthMultiplier = Mathf.Clamp(
                noiseStrengthMultiplier,
                0f,
                2f);
        }

        public int AppendConfigurationHash(int hash)
        {
            unchecked
            {
                hash = hash * 397 ^ (int)terrain;
                hash = hash * 397 ^ (displayName != null
                    ? displayName.GetHashCode()
                    : 0);
                hash = hash * 397 ^ (patternTexture != null
                    ? patternTexture.GetInstanceID()
                    : 0);
                hash = hash * 397 ^ tint.GetHashCode();
                hash = hash * 397 ^ opacity.GetHashCode();
                hash = hash * 397 ^ tileSizeMeters.GetHashCode();
                hash = hash * 397 ^ (int)transitionMode;
                hash = hash * 397 ^ transitionWidthMultiplier.GetHashCode();
                hash = hash * 397 ^ noiseStrengthMultiplier.GetHashCode();
                return hash;
            }
        }
    }
#endif

    /// <summary>
    /// Persistent authoring data for one fixed height-map level. Runtime systems
    /// continue to query MapTestSceneController, so assigning this asset changes
    /// the source of the map without changing traversal, scan, or tumble APIs.
    /// </summary>
    [CreateAssetMenu(
        fileName = "HeightMapLevel",
        menuName = "Animal Game/Height Map Level")]
    public sealed class HeightMapLevelAsset : ScriptableObject
#if UNITY_EDITOR
        , ISerializationCallbackReceiver
#endif
    {
#if UNITY_EDITOR
        public const int CurrentSurfaceBakeGeneratorVersion = 12;
        public const int CurrentStaticWaterMaskBakeGeneratorVersion = 3;
#endif

        [SerializeField] private MapParams mapParams;
        public MapParams MapParams => mapParams;

        [Header("Height Source")]
        [SerializeField] private Texture2D heightMap;
        [SerializeField, Min(1f)] private float mapWidthMeters = 250f;
        [SerializeField, Min(1f)] private float mapHeightMeters = 250f;
        [SerializeField] private float minimumHeightMeters;
        [SerializeField] private float maximumHeightMeters = 70f;

        [Header("Physical Height Field")]
        [SerializeField, Range(128, 4096)] private int bakedHeightResolution = 2048;
        [SerializeField] private bool normalizeSourceRange = true;
        [SerializeField, Min(0f)] private float surfaceSmoothingSigmaMeters = 0.75f;

        [Tooltip("Gaussian standard deviation in map meters applied only to the detail-height channel used by normal traversal step detection. Set to zero to preserve the original behavior for a level.")]
        [SerializeField, Min(0f)] private float detailSmoothingSigmaMeters;

        [Tooltip("A raw step at least this tall can bypass detail smoothing when it remains present across the confirmation distance. Set to zero to disable raw large-step preservation.")]
        [SerializeField, Min(0f)] private float preserveLargeStepHeightMeters = 1.8f;

        [Tooltip("Distance sampled on each side of a suspected raw step to distinguish a persistent ledge or cliff from a narrow image artifact.")]
        [SerializeField, Min(0f)] private float largeStepConfirmationDistanceMeters = 1f;

        [Header("Pre-Baked Height Field")]
        [Tooltip("Generated with Animal Game/Prebake/Prebake Height Map after changing physical height settings.")]
        [SerializeField] private string prebakedHeightPath;
#if UNITY_EDITOR
        private HeightMapPrebakedData prebakedHeightField;
#endif

        [Header("Map Presentation")]
        [SerializeField, Min(1f)] private float contourIntervalMeters = 8f;
        [Tooltip("Direct shader reference keeps the runtime-created contour material available in standalone builds.")]
        [SerializeField] private Shader dynamicContourShader;
        [SerializeField, Range(0.1f, 10f)] private float minimumContourWidth = 0.7f;
        [SerializeField, Range(0.1f, 10f)] private float maximumContourWidth = 3.68f;
        [SerializeField, Range(0.1f, 0.7f)] private float maximumContourCoverage = 0.3f;
        [SerializeField, Range(0.1f, 1.5f)] private float contourEdgeSoftness = 0.4f;
        [SerializeField, Range(4, 128)] private int viewportEdgeSamples = 32;
        [SerializeField, Range(2, 128)] private int viewportGridHeightSamples = 16;

        [Header("View Ring and Contour Opacity")]
        [Tooltip("Opacity of the lowest contour currently visible in the camera.")]
        [SerializeField, Range(0f, 1f)] private float minimumContourOpacity = 0.15f;
        [Tooltip("Opacity of the highest contour currently visible in the camera.")]
        [SerializeField, Range(0f, 1f)] private float maximumContourOpacity = 1f;

        [Tooltip("Darkening outside the view ring: zero leaves the map unchanged; one makes it black.")]
        [SerializeField, Range(0f, 1f)] private float outsideRevealDarkening = 0.3f;

        [Header("Static Water")]
        [Tooltip("Full-map pixel density before cropping. Depth, direction, speed and Water Mask share the same cropped rectangle.")]
        [SerializeField, Range(64, 1024)]
        private int staticWaterResolution = 512;
        // All three channels share this rectangle in the full-resolution map grid.
        // Zero width identifies existing, uncropped square authoring data.
        [SerializeField, HideInInspector] private RectInt staticWaterPixelBounds;
        [SerializeField, HideInInspector] private int staticWaterDataResolution;

        [Tooltip("Deepest water value represented by the depth map, in logical map meters.")]
        [SerializeField, Min(0.1f)]
        private float maximumStaticWaterDepthMeters = 10f;

        [Tooltip("Water at or below this depth remains traversable. Deeper water is treated as a hard movement blocker.")]
        [SerializeField, Min(0f)]
        private float maximumPassableStaticWaterDepthMeters = 1.2f;

        [SerializeField, HideInInspector]
        private byte[] staticWaterDepthMap = Array.Empty<byte>();
        // Angle: byte * 360 / 256 degrees, counterclockwise from +X.
        [SerializeField, HideInInspector]
        private byte[] staticWaterFlowAngleMap = Array.Empty<byte>();
        // Normalized speed: byte / 255.
        [SerializeField, HideInInspector]
        private byte[] staticWaterFlowSpeedMap = Array.Empty<byte>();

        [Header("Static Water Visual")]
        [Tooltip("Pattern animated by the runtime map shader inside the authored water range.")]
        [SerializeField] private Texture2D staticWaterEditorTexture;

        [Tooltip("Editor-generated range/depth texture consumed directly by the runtime map shader.")]
        [SerializeField] private Texture2D bakedStaticWaterMask;

        [SerializeField] private Texture2D bakedStaticWaterUv;
        // Normalized map-space rectangle including the dry padding pixels.
        [SerializeField, HideInInspector]
        private Rect bakedStaticWaterBounds = new Rect(0f, 0f, 1f, 1f);

        [Tooltip("Map-space size of one animated water-pattern tile.")]
        [SerializeField, Min(0.1f)]
        private float staticWaterEditorTileSizeMeters = 8f;

        [Tooltip("Map-space movement velocity of the primary water-pattern layer, in meters per second.")]
        [SerializeField] private Vector2 staticWaterLayerOneSpeedMetersPerSecond =
            new Vector2(0.36f, 0.04f);

        [Tooltip("Map-space movement velocity of the secondary water-pattern layer, in meters per second.")]
        [SerializeField] private Vector2 staticWaterLayerTwoSpeedMetersPerSecond =
            new Vector2(-0.14f, 0.22f);

        [Tooltip("Tiling multiplier of the rotated secondary pattern layer.")]
        [SerializeField, Min(0.1f)]
        private float staticWaterLayerTwoScale = 1.35f;

        [Tooltip("Small UV distortion that makes the water lines bend like waves instead of sliding rigidly.")]
        [SerializeField, Range(0f, 0.2f)]
        private float staticWaterWaveDistortion = 0.03f;

        [Tooltip("Speed of the sinusoidal wave distortion.")]
        [SerializeField, Min(0f)] private float staticWaterWaveSpeed = 0.8f;

        [Tooltip("Map-space wavelength of the broad distortion.")]
        [SerializeField, Min(0.1f)]
        private float staticWaterWaveLengthMeters = 12f;

        [SerializeField, HideInInspector]
        private int staticWaterMaskBakeRevision;

#if UNITY_EDITOR
        [Header("Static Water Scene Preview")]
        [Tooltip("Tint used only by the Scene-view static-water preview.")]
        [SerializeField] private Color staticWaterEditorTint =
            new Color(0.18f, 0.72f, 1f, 1f);

        [SerializeField, HideInInspector]
        private int staticWaterMaskBakeGeneratorVersion;
#endif

#if UNITY_EDITOR
        [Header("Terrain Surface Palette")]
        [Tooltip("One visual definition per shared Terrain Kind. Unknown is reserved for unpainted terrain.")]
        [SerializeField] private List<TerrainSurfaceDefinition> surfacePalette =
            new List<TerrainSurfaceDefinition>();

        [Header("Baked Terrain Transitions")]
        [Tooltip("Total map-space width of a transition between two terrain kinds.")]
        [SerializeField, Min(0.1f)]
        private float surfaceTransitionWidthMeters = 3f;

        [Tooltip("Width around the noisy boundary that receives additional premultiplied-alpha smoothing.")]
        [SerializeField, Min(0f)]
        private float surfaceAlphaCoreWidthMeters = 0.8f;

        [Tooltip("How far the continuous premultiplied-alpha fade expands from the narrow core toward the full transition width.")]
        [SerializeField, Range(0f, 1f)]
        private float surfaceAlphaBlendShare = 0.6f;

        [Tooltip("Map-space size of the broad noise that makes biome boundaries irregular.")]
        [SerializeField, Min(0.1f)]
        private float surfaceBoundaryNoiseScaleMeters = 5f;

        [Tooltip("Maximum map-space distance by which broad noise may push the boundary.")]
        [SerializeField, Min(0f)]
        private float surfaceBoundaryNoiseAmplitudeMeters = 0.8f;

        [Tooltip("Map-space scale of the fine noise used to roughen only the terrain boundary. It never cuts up the pattern itself.")]
        [SerializeField, Min(0.05f)]
        private float surfaceScatterCellSizeMeters = 0.5f;

        [Tooltip("Strength of the fine boundary-detail noise. The texture on either side remains continuous.")]
        [SerializeField, Range(0f, 1f)]
        private float surfaceScatterStrength = 0.35f;

        [Tooltip("Deterministic map-space seed. Keeping this fixed makes every rebake reproduce exactly the same boundary.")]
        [SerializeField] private int surfaceNoiseSeed = 1337;

        [Tooltip("Resolution of the permanent RGBA visual generated by the Editor. Runtime only reads this finished texture.")]
        [SerializeField, Range(256, 4096)] private int surfaceBakeResolution = 2048;

        [Tooltip("How strongly the Editor normalizes each pattern's non-transparent alpha values before baking. Zero preserves source alpha; one makes differently authored textures use a more consistent visual alpha range. Fully transparent pixels stay transparent.")]
        [SerializeField, Range(0f, 1f)]
        private float surfacePatternAlphaNormalizationStrength = 0.75f;

        [Header("Static Closed-Contour Alpha")]
        [Tooltip("Permanently bakes stronger terrain texture alpha near contour-region boundaries and weaker alpha toward each region's centre. The map's four straight sides can close contour lines that reach an edge. This is Editor-only and never reacts to the player at runtime.")]
        [SerializeField] private bool surfaceClosedContourAlphaEnabled = true;

        [Tooltip("Resolution used only while the Editor identifies closed contours and calculates distance from their boundaries.")]
        [SerializeField, Range(128, 1024)]
        private int surfaceClosedContourAlphaResolution = 512;

        [Tooltip("Physical distance from a closed contour boundary that keeps the full boundary alpha multiplier before fading begins.")]
        [SerializeField, Min(0f)]
        private float surfaceClosedContourEdgeHoldDistanceMeters = 1.5f;

        [Tooltip("Physical distance from a closed contour boundary where terrain texture alpha reaches the centre multiplier. Larger regions remain at the centre multiplier beyond this distance.")]
        [SerializeField, Min(0.1f)]
        private float surfaceClosedContourFadeDistanceMeters = 10f;

        [Tooltip("Strength of the permanent edge-to-interior fade. Values above one make the texture disappear faster after leaving the boundary.")]
        [SerializeField, Range(0.1f, 8f)]
        private float surfaceClosedContourDistanceCurve = 2f;

        [Tooltip("Closed contour components smaller than this physical area are ignored to prevent tiny height-map specks from changing alpha.")]
        [SerializeField, Min(0f)]
        private float surfaceClosedContourMinimumAreaSquareMeters = 4f;

        [Tooltip("Alpha multiplier for terrain that is not inside any closed contour region.")]
        [SerializeField, Range(0f, 2f)]
        private float surfaceOutsideClosedContourAlphaMultiplier;

        [Header("Legacy Single-Surface Migration")]
        [SerializeField, HideInInspector] private Texture2D surfacePatternTexture;
        [SerializeField, HideInInspector] private Color surfaceTint = Color.white;
        [SerializeField, HideInInspector, Range(0f, 1f)]
        private float surfaceOpacity = 0.35f;
        [SerializeField, HideInInspector, Min(0.1f)]
        private float surfaceTileSizeMeters = 8f;
#endif

        // Dynamic grass also needs the baked alpha endpoints in player builds.
        [Tooltip("Multiplier applied to terrain texture alpha at a closed contour boundary.")]
        [SerializeField, Range(0f, 2f)]
        private float surfaceClosedContourEdgeAlphaMultiplier = 0.3466667f;

        [Tooltip("Multiplier applied to terrain texture alpha at the deepest point inside a closed contour region.")]
        [SerializeField, Range(0f, 2f)]
        private float surfaceClosedContourCenterAlphaMultiplier = 0.2f;

        public float SurfaceClosedContourEdgeAlphaMultiplier => mapParams != null ? mapParams.SurfaceClosedContourEdgeAlphaMultiplier : surfaceClosedContourEdgeAlphaMultiplier;
        public float SurfaceClosedContourCenterAlphaMultiplier => mapParams != null ? mapParams.SurfaceClosedContourCenterAlphaMultiplier : surfaceClosedContourCenterAlphaMultiplier;

        [Header("Terrain Surface Queries")]
        [Tooltip("Resolution of the persistent terrain authoring map. Each byte stores a shared TerrainKind value for terrain queries; rendering uses the baked visual.")]
        [SerializeField, Range(64, 1024)] private int surfaceMaskResolution = 512;

        // Keep this data in player builds for terrain queries, under the original
        // serialized names so existing painted maps and legacy migration remain valid.
        [SerializeField, HideInInspector] private byte[] surfaceMask = Array.Empty<byte>();
        [SerializeField, HideInInspector] private int surfaceDataVersion;

        [Header("Baked Terrain Surface Runtime")]
#if UNITY_EDITOR
        [Tooltip("Editor-only surface preview. Runtime samples original patterns using terrain coverage masks.")]
        [SerializeField] private Texture2D bakedSurfaceVisual;
#endif
        [SerializeField] private Texture2DArray terrainCoverage;
        [SerializeField] private Texture2D[] terrainPatterns = Array.Empty<Texture2D>();
        [SerializeField] private Vector4[] terrainPatternSettings = Array.Empty<Vector4>();
        [SerializeField] private Vector4[] terrainPatternTints = Array.Empty<Vector4>();
        [SerializeField] private float terrainPatternSeed;
        public Texture2DArray TerrainCoverage => terrainCoverage;
        public Texture2D[] TerrainPatterns => terrainPatterns;
        public Vector4[] TerrainPatternSettings => terrainPatternSettings;
        public Vector4[] TerrainPatternTints => terrainPatternTints;
        public float TerrainPatternSeed => terrainPatternSeed;
        [SerializeField] private Texture2D bakedGrasslandMask;
        [SerializeField, HideInInspector] private Texture2D grasslandPattern;
        [SerializeField, HideInInspector] private Vector4[] grasslandBladeRects = Array.Empty<Vector4>();
        [SerializeField, HideInInspector] private float grasslandTileSizeMeters = 3.2f;
        [SerializeField, HideInInspector] private Vector2 grasslandAlphaNormalization = Vector2.one;
        [SerializeField, HideInInspector] private float grasslandOpacity = 1f;

        [Header("Grassland Layout")]
        [SerializeField] private int grasslandLayoutSeed;
        [SerializeField, Range(0f, .4f)] private float grasslandPositionJitter = .4f;
        [Tooltip("Direction region width as a multiple of the grassland repeat size.")]
        [SerializeField, Min(1f)] private float grasslandDirectionRegionScale = 20f;
        [SerializeField, Range(0f, 30f)] private float grasslandBladeAngleVariation = 10f;
        [SerializeField, Range(.1f, 2f)] private float grasslandDensity = .5f;
        [SerializeField, Range(.1f, 1f)] private float grasslandBladeLengthScale = 1f;

        public Texture2D BakedGrasslandMask => bakedGrasslandMask;
        [Header("Grassland Overlay Patches")]
        [SerializeField] private Texture2D grass1;
        [SerializeField] private Texture2D grass2;
        [SerializeField] private Texture2D grass3;
        [Tooltip("Coverage of the noise-driven tall-grass regions; zero hides the overlay.")]
        [SerializeField, Range(0f, 1f)] private float grassOverlayDensity = .95f;
        [SerializeField, Range(.1f, .7f)] private float grassOverlaySize = .65f;
        public Texture2D Grass1 => mapParams != null ? mapParams.Grass1 : grass1;
        public Texture2D Grass2 => mapParams != null ? mapParams.Grass2 : grass2;
        public Texture2D Grass3 => mapParams != null ? mapParams.Grass3 : grass3;
        public Vector4 GrassOverlaySettings
        {
            get
            {
                return new Vector4(
                    mapParams != null ? mapParams.GrassOverlayDensity : grassOverlayDensity,
                    mapParams != null ? mapParams.GrassOverlaySize : grassOverlaySize,
                    (Grass1 != null ? 1 : 0) + (Grass2 != null ? 2 : 0) + (Grass3 != null ? 4 : 0), GrasslandOpacity);
            }
        }
        private float GrasslandOpacity =>
#if UNITY_EDITOR
            GetSurfaceDefinition(TerrainKind.Grassland)?.Opacity ?? 1f;
#else
            grasslandOpacity;
#endif
        public Texture2D GrasslandPattern => grasslandPattern;
        public Vector4[] GrasslandBladeRects => grasslandBladeRects;
        public float GrasslandTileSizeMeters => grasslandTileSizeMeters;
        public Vector2 GrasslandAlphaNormalization => grasslandAlphaNormalization;
        public Vector4 GrasslandLayout => mapParams != null
            ? new Vector4(mapParams.GrasslandLayoutSeed, mapParams.GrasslandPositionJitter,
                mapParams.GrasslandDirectionRegionScale, mapParams.GrasslandBladeAngleVariation * Mathf.Deg2Rad)
            : new Vector4(grasslandLayoutSeed, grasslandPositionJitter,
                grasslandDirectionRegionScale, grasslandBladeAngleVariation * Mathf.Deg2Rad);
        public Vector4 GrasslandShape => mapParams != null
            ? new Vector4(mapParams.GrasslandDensity, mapParams.GrasslandBladeLengthScale, 0, 0)
            : new Vector4(grasslandDensity, grasslandBladeLengthScale, 0, 0);

        [Tooltip("Softness of the screen-space UI reveal boundary in pixels. This affects only the circular display cutoff, not painted terrain boundaries.")]
        [SerializeField, Min(0f)] private float surfaceRevealEdgePixels = 4f;

        [SerializeField, HideInInspector] private int surfaceBakeRevision;
#if UNITY_EDITOR
        [SerializeField, HideInInspector]
        private int surfaceBakeGeneratorVersion;
#endif

        [Header("Color Palette")]
        [SerializeField] private Color backgroundColor =
            new Color(0.008f, 0.012f, 0.017f, 1f);
        [SerializeField] private Color contourColor =
            new Color(0.92f, 0.97f, 1f, 1f);

        public int SurfaceMaskResolution => mapParams != null ? mapParams.SurfaceMaskResolution : surfaceMaskResolution;
        public Texture2D HeightMap => heightMap;
        public Vector2 MapSizeMeters => new Vector2(mapWidthMeters, mapHeightMeters);
        public float MinimumHeightMeters => minimumHeightMeters;
        public float MaximumHeightMeters => maximumHeightMeters;
        public int BakedHeightResolution => mapParams != null ? mapParams.BakedHeightResolution : bakedHeightResolution;
        public bool NormalizeSourceRange => mapParams != null ? mapParams.NormalizeSourceRange : normalizeSourceRange;
        public float SurfaceSmoothingSigmaMeters => mapParams != null ? mapParams.SurfaceSmoothingSigmaMeters : surfaceSmoothingSigmaMeters;
        public float DetailSmoothingSigmaMeters => mapParams != null ? mapParams.DetailSmoothingSigmaMeters : detailSmoothingSigmaMeters;
        public float PreserveLargeStepHeightMeters =>
            mapParams != null ? mapParams.PreserveLargeStepHeightMeters : preserveLargeStepHeightMeters;
        public float LargeStepConfirmationDistanceMeters =>
            mapParams != null ? mapParams.LargeStepConfirmationDistanceMeters : largeStepConfirmationDistanceMeters;
        public string PrebakedHeightPath => prebakedHeightPath;

#if UNITY_EDITOR
        internal HeightMapPrebakedData LoadPrebakedHeightField()
        {
            if (prebakedHeightField == null && !string.IsNullOrEmpty(prebakedHeightPath))
                prebakedHeightField = Resources.Load<HeightMapPrebakedData>(prebakedHeightPath);
            return prebakedHeightField;
        }

        internal ResourceRequest RequestPrebakedHeightField() => string.IsNullOrEmpty(prebakedHeightPath)
            ? null : Resources.LoadAsync<HeightMapPrebakedData>(prebakedHeightPath);

        internal void AssignLoadedPrebake(HeightMapPrebakedData data) => prebakedHeightField = data;

        public HeightMapPrebakedData PrebakedHeightField => prebakedHeightField
            ?? UnityEditor.AssetDatabase.LoadAssetAtPath<HeightMapPrebakedData>(
                string.IsNullOrEmpty(prebakedHeightPath) ? LocalPrebakeCachePath
                    : HeightMapAssetPaths.ResourcesDirectory + prebakedHeightPath + ".asset");

        private string LocalPrebakeCachePath
        {
            get
            {
                string path = UnityEditor.AssetDatabase.GetAssetPath(this);
                // Discover older local caches that predate serialized references.
                return path.StartsWith("Assets/Maps/TerrainGridV1/", StringComparison.Ordinal)
                    && path.EndsWith(".asset", StringComparison.Ordinal)
                    ? HeightMapAssetPaths.PrebakePath(path)
                    : string.Empty;
            }
        }
#endif
        public float ContourIntervalMeters => mapParams != null ? mapParams.ContourIntervalMeters : contourIntervalMeters;
        public Shader DynamicContourShader => mapParams != null ? mapParams.DynamicContourShader : dynamicContourShader;
        public float MinimumContourWidth => mapParams != null ? mapParams.MinimumContourWidth : minimumContourWidth;
        public float MaximumContourWidth => mapParams != null ? mapParams.MaximumContourWidth : maximumContourWidth;
        public float MaximumContourCoverage => mapParams != null ? mapParams.MaximumContourCoverage : maximumContourCoverage;
        public float ContourEdgeSoftness => mapParams != null ? mapParams.ContourEdgeSoftness : contourEdgeSoftness;
        public int ViewportEdgeSamples => mapParams != null ? mapParams.ViewportEdgeSamples : viewportEdgeSamples;
        public int ViewportGridHeightSamples => mapParams != null ? mapParams.ViewportGridHeightSamples : viewportGridHeightSamples;
        public int StaticWaterResolution => staticWaterResolution;
        public RectInt StaticWaterPixelBounds => staticWaterPixelBounds.width > 0
            ? staticWaterPixelBounds
            : new RectInt(0, 0, LegacyStaticWaterResolution, LegacyStaticWaterResolution);
        private int LegacyStaticWaterResolution => Mathf.RoundToInt(Mathf.Sqrt(staticWaterDepthMap.Length));
        private int StaticWaterDataResolution => staticWaterDataResolution > 0
            ? staticWaterDataResolution : LegacyStaticWaterResolution;

        private static byte ReadStaticWaterPixel(byte[] data, RectInt bounds, int x, int y)
        {
            return bounds.Contains(new Vector2Int(x, y))
                ? data[(y - bounds.y) * bounds.width + x - bounds.x] : (byte)0;
        }
        public float MaximumStaticWaterDepthMeters =>
            maximumStaticWaterDepthMeters;
        public float MaximumPassableStaticWaterDepthMeters =>
            mapParams != null ? mapParams.MaximumPassableStaticWaterDepthMeters : maximumPassableStaticWaterDepthMeters;
        public Texture2D StaticWaterTexture =>
            mapParams != null ? mapParams.StaticWaterTexture : staticWaterEditorTexture;
        public Texture2D BakedStaticWaterMask => bakedStaticWaterMask;
        internal ReadOnlySpan<byte> StaticWaterDepthBytes => staticWaterDepthMap;
        internal int StaticWaterRasterResolution => StaticWaterDataResolution;
        public Texture2D BakedStaticWaterUv => bakedStaticWaterUv;
        public Rect BakedStaticWaterBounds => bakedStaticWaterBounds;
        public float StaticWaterTileSizeMeters =>
            mapParams != null ? mapParams.StaticWaterTileSizeMeters : staticWaterEditorTileSizeMeters;
        public Vector2 StaticWaterLayerOneSpeedMetersPerSecond =>
            mapParams != null ? mapParams.StaticWaterLayerOneSpeedMetersPerSecond : staticWaterLayerOneSpeedMetersPerSecond;
        public Vector2 StaticWaterLayerTwoSpeedMetersPerSecond =>
            mapParams != null ? mapParams.StaticWaterLayerTwoSpeedMetersPerSecond : staticWaterLayerTwoSpeedMetersPerSecond;
        public float StaticWaterLayerTwoScale =>
            mapParams != null ? mapParams.StaticWaterLayerTwoScale : staticWaterLayerTwoScale;
        public float StaticWaterWaveDistortion =>
            mapParams != null ? mapParams.StaticWaterWaveDistortion : staticWaterWaveDistortion;
        public float StaticWaterWaveSpeed =>
            mapParams != null ? mapParams.StaticWaterWaveSpeed : staticWaterWaveSpeed;
        public float StaticWaterWaveLengthMeters =>
            mapParams != null ? mapParams.StaticWaterWaveLengthMeters : staticWaterWaveLengthMeters;
#if UNITY_EDITOR
        public Color StaticWaterEditorTint => mapParams != null ? mapParams.StaticWaterEditorTint : staticWaterEditorTint;
#endif
#if UNITY_EDITOR
        public Texture2D BakedSurfaceVisual => bakedSurfaceVisual;
#endif
        public float SurfaceRevealEdgePixels => mapParams != null ? mapParams.SurfaceRevealEdgePixels : surfaceRevealEdgePixels;
        public int SurfacePresentationHash
        {
            get
            {
                unchecked
                {
                    int hash = terrainCoverage != null
                        ? terrainCoverage.GetInstanceID()
                        : 0;
                    hash = hash * 397 ^ SurfaceRevealEdgePixels.GetHashCode();
                    hash = hash * 397 ^ surfaceBakeRevision;
                    Texture2D waterPattern = StaticWaterTexture;
                    hash = hash * 397 ^ (waterPattern != null
                        ? waterPattern.GetInstanceID()
                        : 0);
                    hash = hash * 397 ^ (bakedStaticWaterMask != null
                        ? bakedStaticWaterMask.GetInstanceID()
                        : 0);
                    hash = hash * 397 ^ (bakedStaticWaterUv != null
                        ? bakedStaticWaterUv.GetInstanceID()
                        : 0);
                    hash = hash * 397
                           ^ StaticWaterTileSizeMeters.GetHashCode();
                    hash = hash * 397
                           ^ StaticWaterLayerOneSpeedMetersPerSecond.GetHashCode();
                    hash = hash * 397
                           ^ StaticWaterLayerTwoSpeedMetersPerSecond.GetHashCode();
                    hash = hash * 397
                           ^ StaticWaterLayerTwoScale.GetHashCode();
                    hash = hash * 397
                           ^ StaticWaterWaveDistortion.GetHashCode();
                    hash = hash * 397
                           ^ StaticWaterWaveSpeed.GetHashCode();
                    hash = hash * 397
                           ^ StaticWaterWaveLengthMeters.GetHashCode();
                    hash = hash * 397 ^ staticWaterMaskBakeRevision;
                    return hash;
                }
            }
        }
        public Color BackgroundColor => mapParams != null ? mapParams.BackgroundColor : backgroundColor;
        public Color ContourColor => mapParams != null ? mapParams.ContourColor : contourColor;
        public float MinimumContourOpacity => mapParams != null ? mapParams.MinimumContourOpacity : minimumContourOpacity;
        public float MaximumContourOpacity => mapParams != null ? mapParams.MaximumContourOpacity : maximumContourOpacity;
        public float OutsideRevealDarkening => mapParams != null ? mapParams.OutsideRevealDarkening : outsideRevealDarkening;
        public bool IsValid => heightMap != null
                               && mapWidthMeters > 0f
                               && mapHeightMeters > 0f
                               && maximumHeightMeters > minimumHeightMeters;

        /// <summary>
        /// Samples the persistent static-water depth map in logical map meters.
        /// A result of zero means dry land. The data is bilinearly sampled so
        /// runtime traversal does not inherit jagged authoring-pixel edges.
        /// </summary>
        public float SampleStaticWaterDepth(Vector2 mapPositionMeters)
        {
            if (staticWaterDepthMap == null
                || staticWaterDepthMap.Length == 0
                || mapPositionMeters.x < 0f
                || mapPositionMeters.x > mapWidthMeters
                || mapPositionMeters.y < 0f
                || mapPositionMeters.y > mapHeightMeters)
            {
                return 0f;
            }

            int resolution = StaticWaterDataResolution;
            RectInt bounds = StaticWaterPixelBounds;

            float pixelX = mapPositionMeters.x
                           / Mathf.Max(0.0001f, mapWidthMeters)
                           * resolution - 0.5f;
            float pixelY = mapPositionMeters.y
                           / Mathf.Max(0.0001f, mapHeightMeters)
                           * resolution - 0.5f;
            int unclampedX0 = Mathf.FloorToInt(pixelX);
            int unclampedY0 = Mathf.FloorToInt(pixelY);
            int x0 = Mathf.Clamp(unclampedX0, 0, resolution - 1);
            int y0 = Mathf.Clamp(unclampedY0, 0, resolution - 1);
            int x1 = Mathf.Clamp(unclampedX0 + 1, 0, resolution - 1);
            int y1 = Mathf.Clamp(unclampedY0 + 1, 0, resolution - 1);
            float blendX = Mathf.Clamp01(pixelX - Mathf.Floor(pixelX));
            float blendY = Mathf.Clamp01(pixelY - Mathf.Floor(pixelY));
            float lower = Mathf.Lerp(
                ReadStaticWaterPixel(staticWaterDepthMap, bounds, x0, y0),
                ReadStaticWaterPixel(staticWaterDepthMap, bounds, x1, y0),
                blendX);
            float upper = Mathf.Lerp(
                ReadStaticWaterPixel(staticWaterDepthMap, bounds, x0, y1),
                ReadStaticWaterPixel(staticWaterDepthMap, bounds, x1, y1),
                blendX);
            float encodedDepth = Mathf.Lerp(lower, upper, blendY);
            return encodedDepth / byte.MaxValue
                   * Mathf.Max(0.1f, maximumStaticWaterDepthMeters);
        }

        /// <summary>
        /// Point-samples the same depth/angle/speed bytes baked into Water Mask.
        /// Returns direction times normalized speed in logical map axes.
        /// </summary>
        public bool TrySampleStaticWaterFlow(Vector2 mapPositionMeters, out Vector2 flow)
        {
            flow = Vector2.zero;
            if (staticWaterDepthMap.Length == 0
                || mapPositionMeters.x < 0f || mapPositionMeters.x > mapWidthMeters
                || mapPositionMeters.y < 0f || mapPositionMeters.y > mapHeightMeters)
                return false;
            int resolution = StaticWaterDataResolution;
            int x = Mathf.Min(resolution - 1,
                Mathf.FloorToInt(mapPositionMeters.x / mapWidthMeters * resolution));
            int y = Mathf.Min(resolution - 1,
                Mathf.FloorToInt(mapPositionMeters.y / mapHeightMeters * resolution));
            RectInt bounds = StaticWaterPixelBounds;
            if (!bounds.Contains(new Vector2Int(x, y))) return false;
            int index = (y - bounds.y) * bounds.width + x - bounds.x;
            if (staticWaterDepthMap[index] == 0)
                return false;
            float angle = staticWaterFlowAngleMap[index] * (Mathf.PI * 2f / 256f);
            flow = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle))
                * (staticWaterFlowSpeedMap[index] / 255f);
            return true;
        }

        public bool HasStaticWaterAt(Vector2 mapPositionMeters)
        {
            return SampleStaticWaterDepth(mapPositionMeters) > 0.0001f;
        }

        public int ConfigurationHash
        {
            get
            {
                unchecked
                {
                    int hash = heightMap != null ? heightMap.GetInstanceID() : 0;
                    hash = hash * 397 ^ mapWidthMeters.GetHashCode();
                    hash = hash * 397 ^ mapHeightMeters.GetHashCode();
                    hash = hash * 397 ^ minimumHeightMeters.GetHashCode();
                    hash = hash * 397 ^ maximumHeightMeters.GetHashCode();
                    hash = hash * 397 ^ BakedHeightResolution;
                    hash = hash * 397 ^ NormalizeSourceRange.GetHashCode();
                    hash = hash * 397 ^ SurfaceSmoothingSigmaMeters.GetHashCode();
                    hash = hash * 397 ^ DetailSmoothingSigmaMeters.GetHashCode();
                    hash = hash * 397 ^ PreserveLargeStepHeightMeters.GetHashCode();
                    hash = hash * 397 ^
                           LargeStepConfirmationDistanceMeters.GetHashCode();
                    hash = hash * 397 ^ ContourIntervalMeters.GetHashCode();
                    hash = hash * 397 ^ (DynamicContourShader != null
                        ? DynamicContourShader.GetInstanceID()
                        : 0);
                    hash = hash * 397 ^ MinimumContourWidth.GetHashCode();
                    hash = hash * 397 ^ MaximumContourWidth.GetHashCode();
                    hash = hash * 397 ^ MaximumContourCoverage.GetHashCode();
                    hash = hash * 397 ^ ContourEdgeSoftness.GetHashCode();
                    hash = hash * 397 ^ ViewportEdgeSamples;
                    hash = hash * 397 ^ ViewportGridHeightSamples;
                    hash = hash * 397 ^ BackgroundColor.GetHashCode();
                    hash = hash * 397 ^ ContourColor.GetHashCode();
                    hash = hash * 397 ^ MinimumContourOpacity.GetHashCode();
                    hash = hash * 397 ^ MaximumContourOpacity.GetHashCode();
                    hash = hash * 397 ^ OutsideRevealDarkening.GetHashCode();
                    return hash;
                }
            }
        }

        /// <summary>Reads the authored terrain cell without initializing or changing the asset.</summary>
        public TerrainKind SampleSurfaceType(Vector2 mapPositionMeters)
        {
            Vector2 size = MapSizeMeters;
            int resolution = SurfaceMaskResolution;
            if (float.IsNaN(mapPositionMeters.x) || float.IsNaN(mapPositionMeters.y)
                || mapPositionMeters.x < 0f || mapPositionMeters.y < 0f
                || mapPositionMeters.x > size.x || mapPositionMeters.y > size.y
                || surfaceMask == null || resolution <= 0
                || surfaceMask.Length != resolution * resolution)
                return TerrainKind.Unknown;

            int x = Mathf.Min((int)(mapPositionMeters.x / size.x * resolution), resolution - 1);
            int y = Mathf.Min((int)(mapPositionMeters.y / size.y * resolution), resolution - 1);
            return DecodeSurfaceType(surfaceMask[y * resolution + x]);
        }

        private TerrainKind DecodeSurfaceType(byte value)
        {
            // Match the migration of legacy single-surface masks without mutating them.
            if (surfaceDataVersion < 1 && value != 0) return TerrainKind.GridTest;
            return Enum.IsDefined(typeof(TerrainKind), (TerrainKind)value)
                ? (TerrainKind)value : TerrainKind.Unknown;
        }

#if UNITY_EDITOR
        public byte[] CopySurfaceTypeMap()
        {
            if (surfaceMask == null || surfaceMask.Length != SurfaceMaskResolution * SurfaceMaskResolution)
                return Array.Empty<byte>();
            var copy = new byte[surfaceMask.Length];
            Span<byte> lookup = stackalloc byte[256];
            for (int i = 0; i < lookup.Length; i++)
                lookup[i] = (byte)DecodeSurfaceType((byte)i);
            for (int i = 0; i < copy.Length; i++)
                copy[i] = lookup[surfaceMask[i]];
            return copy;
        }

#if UNITY_EDITOR
        public void SetPrebakedHeightField(HeightMapPrebakedData data)
        {
            prebakedHeightField = data;
        }

        public void SetPrebakedHeightPath(string path)
        {
            prebakedHeightPath = path;
            prebakedHeightField = null;
        }
#endif

        public IReadOnlyList<TerrainSurfaceDefinition> SurfacePalette =>
            mapParams != null ? mapParams.SurfacePalette : surfacePalette;
        public float SurfaceTransitionWidthMeters =>
            mapParams != null ? mapParams.SurfaceTransitionWidthMeters : surfaceTransitionWidthMeters;
        public float SurfaceAlphaCoreWidthMeters =>
            mapParams != null ? mapParams.SurfaceAlphaCoreWidthMeters : surfaceAlphaCoreWidthMeters;
        public float SurfaceAlphaBlendShare => mapParams != null ? mapParams.SurfaceAlphaBlendShare : surfaceAlphaBlendShare;
        public float SurfaceBoundaryNoiseScaleMeters =>
            mapParams != null ? mapParams.SurfaceBoundaryNoiseScaleMeters : surfaceBoundaryNoiseScaleMeters;
        public float SurfaceBoundaryNoiseAmplitudeMeters =>
            mapParams != null ? mapParams.SurfaceBoundaryNoiseAmplitudeMeters : surfaceBoundaryNoiseAmplitudeMeters;
        public float SurfaceScatterCellSizeMeters =>
            mapParams != null ? mapParams.SurfaceScatterCellSizeMeters : surfaceScatterCellSizeMeters;
        public float SurfaceScatterStrength => mapParams != null ? mapParams.SurfaceScatterStrength : surfaceScatterStrength;
        public int SurfaceNoiseSeed => mapParams != null ? mapParams.SurfaceNoiseSeed : surfaceNoiseSeed;
        public int SurfaceBakeResolution => mapParams != null ? mapParams.SurfaceBakeResolution : surfaceBakeResolution;
        public float SurfacePatternAlphaNormalizationStrength =>
            mapParams != null ? mapParams.SurfacePatternAlphaNormalizationStrength : surfacePatternAlphaNormalizationStrength;
        public bool SurfaceClosedContourAlphaEnabled =>
            mapParams != null ? mapParams.SurfaceClosedContourAlphaEnabled : surfaceClosedContourAlphaEnabled;
        public int SurfaceClosedContourAlphaResolution =>
            mapParams != null ? mapParams.SurfaceClosedContourAlphaResolution : surfaceClosedContourAlphaResolution;
        public float SurfaceClosedContourEdgeHoldDistanceMeters =>
            mapParams != null ? mapParams.SurfaceClosedContourEdgeHoldDistanceMeters : surfaceClosedContourEdgeHoldDistanceMeters;
        public float SurfaceClosedContourFadeDistanceMeters =>
            mapParams != null ? mapParams.SurfaceClosedContourFadeDistanceMeters : surfaceClosedContourFadeDistanceMeters;
        public float SurfaceClosedContourFadeStrength =>
            mapParams != null ? mapParams.SurfaceClosedContourFadeStrength : surfaceClosedContourDistanceCurve;
        public float SurfaceClosedContourMinimumAreaSquareMeters =>
            mapParams != null ? mapParams.SurfaceClosedContourMinimumAreaSquareMeters : surfaceClosedContourMinimumAreaSquareMeters;
        public float SurfaceOutsideClosedContourAlphaMultiplier =>
            mapParams != null ? mapParams.SurfaceOutsideClosedContourAlphaMultiplier : surfaceOutsideClosedContourAlphaMultiplier;
        public void AssignMapParams(MapParams settings)
        {
            if (mapParams == settings)
                return;

            int resolution = SurfaceMaskResolution;
            mapParams = settings;
            if (SurfaceMaskResolution != resolution)
                EnsureSurfaceAuthoringData();
            InvalidateSurfaceBake();
            UnityEditor.EditorUtility.SetDirty(this);
        }

        public void InvalidateSurfaceBake() => surfaceBakeGeneratorVersion = 0;
        public bool SurfaceBakeNeedsUpgrade =>
            surfaceBakeGeneratorVersion < CurrentSurfaceBakeGeneratorVersion;
        public bool StaticWaterMaskBakeNeedsUpgrade =>
            staticWaterMaskBakeGeneratorVersion
            < CurrentStaticWaterMaskBakeGeneratorVersion;

        public bool EnsureStaticWaterAuthoringData()
        {
            int requestedResolution = Mathf.Clamp(staticWaterResolution, 64, 1024);
            bool changed = false;
            if (staticWaterPixelBounds.width == 0)
            {
                int previousResolution = LegacyStaticWaterResolution;
                staticWaterPixelBounds = new RectInt(0, 0,
                    Mathf.Max(1, previousResolution), Mathf.Max(1, previousResolution));
                staticWaterDataResolution = previousResolution > 0 ? previousResolution : requestedResolution;
                Array.Resize(ref staticWaterDepthMap, staticWaterPixelBounds.width * staticWaterPixelBounds.height);
                Array.Resize(ref staticWaterFlowAngleMap, staticWaterDepthMap.Length);
                Array.Resize(ref staticWaterFlowSpeedMap, staticWaterDepthMap.Length);
                CompactStaticWaterData();
                changed = true;
            }
            if (staticWaterDataResolution != requestedResolution)
            {
                RectInt oldBounds = staticWaterPixelBounds;
                float scale = requestedResolution / (float)staticWaterDataResolution;
                RectInt newBounds = new RectInt();
                newBounds.xMin = Mathf.FloorToInt(oldBounds.xMin * scale);
                newBounds.yMin = Mathf.FloorToInt(oldBounds.yMin * scale);
                newBounds.xMax = Mathf.Min(requestedResolution, Mathf.CeilToInt(oldBounds.xMax * scale));
                newBounds.yMax = Mathf.Min(requestedResolution, Mathf.CeilToInt(oldBounds.yMax * scale));
                staticWaterDepthMap = ResampleStaticWaterMap(staticWaterDepthMap, oldBounds, newBounds, scale);
                staticWaterFlowAngleMap = ResampleStaticWaterMap(staticWaterFlowAngleMap, oldBounds, newBounds, scale);
                staticWaterFlowSpeedMap = ResampleStaticWaterMap(staticWaterFlowSpeedMap, oldBounds, newBounds, scale);
                staticWaterPixelBounds = newBounds;
                staticWaterDataResolution = requestedResolution;
                CompactStaticWaterData();
                changed = true;
            }
            return changed;
        }

        private static byte[] ResampleStaticWaterMap(byte[] source, RectInt oldBounds, RectInt newBounds, float scale)
        {
            var data = new byte[newBounds.width * newBounds.height];
            for (int y = 0; y < newBounds.height; y++)
            for (int x = 0; x < newBounds.width; x++)
                data[y * newBounds.width + x] = ReadStaticWaterPixel(source, oldBounds,
                    Mathf.FloorToInt((newBounds.x + x + 0.5f) / scale),
                    Mathf.FloorToInt((newBounds.y + y + 0.5f) / scale));
            return data;
        }

        private void ResizeStaticWaterBounds(RectInt bounds)
        {
            if (bounds == staticWaterPixelBounds) return;
            staticWaterDepthMap = CopyStaticWaterRegion(staticWaterDepthMap, staticWaterPixelBounds, bounds);
            staticWaterFlowAngleMap = CopyStaticWaterRegion(staticWaterFlowAngleMap, staticWaterPixelBounds, bounds);
            staticWaterFlowSpeedMap = CopyStaticWaterRegion(staticWaterFlowSpeedMap, staticWaterPixelBounds, bounds);
            staticWaterPixelBounds = bounds;
        }

        private static byte[] CopyStaticWaterRegion(byte[] source, RectInt oldBounds, RectInt bounds)
        {
            var data = new byte[bounds.width * bounds.height];
            int minX = Mathf.Max(oldBounds.xMin, bounds.xMin), maxX = Mathf.Min(oldBounds.xMax, bounds.xMax);
            if (minX >= maxX) return data;
            for (int y = Mathf.Max(oldBounds.yMin, bounds.yMin); y < Mathf.Min(oldBounds.yMax, bounds.yMax); y++)
                Array.Copy(source, (y - oldBounds.y) * oldBounds.width + minX - oldBounds.x,
                    data, (y - bounds.y) * bounds.width + minX - bounds.x, maxX - minX);
            return data;
        }

        public bool CompactStaticWaterData()
        {
            RectInt old = staticWaterPixelBounds;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (int y = 0; y < old.height; y++)
            for (int x = 0; x < old.width; x++)
            {
                int index = y * old.width + x;
                if (staticWaterDepthMap[index] == 0)
                {
                    staticWaterFlowAngleMap[index] = 0;
                    staticWaterFlowSpeedMap[index] = 0;
                    continue;
                }
                minX = Mathf.Min(minX, old.x + x); minY = Mathf.Min(minY, old.y + y);
                maxX = Mathf.Max(maxX, old.x + x); maxY = Mathf.Max(maxY, old.y + y);
            }
            RectInt bounds = maxX < 0 ? new RectInt(0, 0, 1, 1) : new RectInt(
                Mathf.Max(0, minX - 1), Mathf.Max(0, minY - 1), 0, 0);
            if (maxX >= 0)
            {
                bounds.xMax = Mathf.Min(staticWaterDataResolution, maxX + 2);
                bounds.yMax = Mathf.Min(staticWaterDataResolution, maxY + 2);
            }
            ResizeStaticWaterBounds(bounds);
            return bounds != old;
        }

        private RectInt GetStaticWaterBrushBounds(Vector2 position, float radius)
        {
            radius = Mathf.Max(0.01f, radius);
            Vector2 size = MapSizeMeters;
            int resolution = staticWaterResolution;
            int minX = Mathf.Clamp(Mathf.FloorToInt((position.x - radius) / size.x * resolution), 0, resolution - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt((position.y - radius) / size.y * resolution), 0, resolution - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt((position.x + radius) / size.x * resolution), 0, resolution - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt((position.y + radius) / size.y * resolution), 0, resolution - 1);
            return new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        public byte[] GetOrCreateStaticWaterDepthMap()
        {
            EnsureStaticWaterAuthoringData();
            return staticWaterDepthMap;
        }

        public byte[] GetOrCreateStaticWaterFlowAngleMap()
        {
            EnsureStaticWaterAuthoringData();
            return staticWaterFlowAngleMap;
        }

        public byte[] GetOrCreateStaticWaterFlowSpeedMap()
        {
            EnsureStaticWaterAuthoringData();
            return staticWaterFlowSpeedMap;
        }

        public int CalculateStaticWaterAuthoringHash()
        {
            unchecked
            {
                int hash = staticWaterResolution;
                hash = hash * 397 ^ staticWaterPixelBounds.GetHashCode();
                hash = hash * 397 ^ staticWaterDataResolution;
                hash = hash * 397
                       ^ maximumStaticWaterDepthMeters.GetHashCode();
                hash = hash * 397
                       ^ MaximumPassableStaticWaterDepthMeters.GetHashCode();
                if (staticWaterDepthMap != null)
                {
                    for (int index = 0;
                         index < staticWaterDepthMap.Length;
                         index++)
                    {
                        hash = hash * 31 ^ staticWaterDepthMap[index];
                        hash = hash * 31 ^ staticWaterFlowAngleMap[index];
                        hash = hash * 31 ^ staticWaterFlowSpeedMap[index];
                    }
                }

                return hash;
            }
        }

        public bool PaintStaticWaterFlow(
            Vector2 mapPositionMeters, float brushRadiusMeters,
            StaticWaterFlowPaintMode mode, float angleDegrees, float speed,
            float strength, float hardness)
        {
            EnsureStaticWaterAuthoringData();
            int resolution = staticWaterResolution;
            Vector2 size = MapSizeMeters;
            float radius = Mathf.Max(0.01f, brushRadiusMeters);
            int minX = Mathf.Clamp(Mathf.FloorToInt((mapPositionMeters.x - radius) / size.x * resolution), 0, resolution - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt((mapPositionMeters.x + radius) / size.x * resolution), 0, resolution - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt((mapPositionMeters.y - radius) / size.y * resolution), 0, resolution - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt((mapPositionMeters.y + radius) / size.y * resolution), 0, resolution - 1);
            RectInt bounds = staticWaterPixelBounds;
            minX = Mathf.Max(minX, bounds.xMin); maxX = Mathf.Min(maxX, bounds.xMax - 1);
            minY = Mathf.Max(minY, bounds.yMin); maxY = Mathf.Min(maxY, bounds.yMax - 1);
            bool changed = false;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                int index = (y - bounds.y) * bounds.width + x - bounds.x;
                if (staticWaterDepthMap[index] == 0) continue;
                Vector2 pixel = new Vector2((x + 0.5f) / resolution * size.x, (y + 0.5f) / resolution * size.y);
                float distance = Vector2.Distance(pixel, mapPositionMeters) / radius;
                if (distance > 1f) continue;
                float weight = CalculateStaticWaterBrushFalloff(distance, Mathf.Clamp01(hardness)) * Mathf.Clamp01(strength);
                if (mode == StaticWaterFlowPaintMode.Speed)
                {
                    byte encodedSpeed = (byte)Mathf.RoundToInt(Mathf.Lerp(
                        staticWaterFlowSpeedMap[index], Mathf.Clamp01(speed) * 255f, weight));
                    if (encodedSpeed == staticWaterFlowSpeedMap[index]) continue;
                    staticWaterFlowSpeedMap[index] = encodedSpeed;
                }
                else
                {
                    float angle = Mathf.LerpAngle(staticWaterFlowAngleMap[index] * (360f / 256f), angleDegrees, weight);
                    byte encodedAngle = (byte)(Mathf.RoundToInt(Mathf.Repeat(angle, 360f) * (256f / 360f)) & 255);
                    if (encodedAngle == staticWaterFlowAngleMap[index]) continue;
                    staticWaterFlowAngleMap[index] = encodedAngle;
                }
                changed = true;
            }
            return changed;
        }

        public bool PaintStaticWaterDepth(
            Vector2 mapPositionMeters,
            float brushRadiusMeters,
            StaticWaterDepthPaintMode mode,
            float targetDepthMeters,
            float depthStepMeters,
            float strength,
            float hardness)
        {
            EnsureStaticWaterAuthoringData();
            RectInt brushBounds = GetStaticWaterBrushBounds(mapPositionMeters, brushRadiusMeters);
            RectInt bounds = staticWaterPixelBounds;
            bool canAddWater = mode == StaticWaterDepthPaintMode.Set || mode == StaticWaterDepthPaintMode.Add
                || mode == StaticWaterDepthPaintMode.Smooth;
            if (canAddWater)
            {
                // A dry map starts at 1x1; do not include that placeholder in an expansion.
                bool dry = bounds.width == 1 && bounds.height == 1 && staticWaterDepthMap[0] == 0;
                RectInt expanded = dry ? brushBounds : new RectInt();
                if (!dry)
                {
                    expanded.xMin = Mathf.Min(bounds.xMin, brushBounds.xMin);
                    expanded.yMin = Mathf.Min(bounds.yMin, brushBounds.yMin);
                    expanded.xMax = Mathf.Max(bounds.xMax, brushBounds.xMax);
                    expanded.yMax = Mathf.Max(bounds.yMax, brushBounds.yMax);
                }
                ResizeStaticWaterBounds(expanded);
                bounds = expanded;
            }
            byte[] depthMap = staticWaterDepthMap;
            int resolution = Mathf.Clamp(staticWaterResolution, 64, 1024);
            Vector2 mapSize = MapSizeMeters;
            float radius = Mathf.Max(0.01f, brushRadiusMeters);
            float radiusSquared = radius * radius;
            float clampedStrength = Mathf.Clamp01(strength);
            float clampedHardness = Mathf.Clamp01(hardness);
            float maximumDepth = Mathf.Max(
                0.1f,
                maximumStaticWaterDepthMeters);
            float targetDepth = Mathf.Clamp(
                targetDepthMeters,
                0f,
                maximumDepth);
            float depthStep = Mathf.Max(0f, depthStepMeters);
            int minimumX = Mathf.Max(brushBounds.xMin, bounds.xMin);
            int maximumX = Mathf.Min(brushBounds.xMax, bounds.xMax) - 1;
            int minimumY = Mathf.Max(brushBounds.yMin, bounds.yMin);
            int maximumY = Mathf.Min(brushBounds.yMax, bounds.yMax) - 1;
            byte[] smoothingSource = mode == StaticWaterDepthPaintMode.Smooth
                ? (byte[])depthMap.Clone()
                : null;
            bool changed = false;

            for (int y = minimumY; y <= maximumY; y++)
            {
                float pixelMapY = (y + 0.5f) / resolution * mapSize.y;
                for (int x = minimumX; x <= maximumX; x++)
                {
                    float pixelMapX = (x + 0.5f) / resolution * mapSize.x;
                    float deltaX = pixelMapX - mapPositionMeters.x;
                    float deltaY = pixelMapY - mapPositionMeters.y;
                    float distanceSquared = deltaX * deltaX + deltaY * deltaY;
                    if (distanceSquared > radiusSquared)
                        continue;

                    float normalizedDistance = Mathf.Sqrt(distanceSquared)
                                               / radius;
                    float falloff = CalculateStaticWaterBrushFalloff(
                        normalizedDistance,
                        clampedHardness);
                    float weight = falloff * clampedStrength;
                    if (weight <= 0.0001f)
                        continue;

                    int index = (y - bounds.y) * bounds.width + x - bounds.x;
                    float previousDepth = DecodeStaticWaterDepth(
                        depthMap[index],
                        maximumDepth);
                    float nextDepth;
                    switch (mode)
                    {
                        case StaticWaterDepthPaintMode.Add:
                            nextDepth = previousDepth + depthStep * weight;
                            break;
                        case StaticWaterDepthPaintMode.Subtract:
                            nextDepth = previousDepth - depthStep * weight;
                            break;
                        case StaticWaterDepthPaintMode.Smooth:
                            float averageDepth = CalculateNeighbourDepthAverage(
                                smoothingSource,
                                bounds,
                                resolution,
                                x,
                                y,
                                maximumDepth);
                            nextDepth = Mathf.Lerp(
                                previousDepth,
                                averageDepth,
                                weight);
                            break;
                        case StaticWaterDepthPaintMode.Erase:
                            nextDepth = Mathf.Lerp(previousDepth, 0f, weight);
                            break;
                        default:
                            nextDepth = Mathf.Lerp(
                                previousDepth,
                                targetDepth,
                                weight);
                            break;
                    }

                    byte encodedDepth = EncodeStaticWaterDepth(
                        Mathf.Clamp(nextDepth, 0f, maximumDepth),
                        maximumDepth);
                    if (depthMap[index] == encodedDepth)
                        continue;

                    depthMap[index] = encodedDepth;
                    if (encodedDepth == 0)
                    {
                        staticWaterFlowAngleMap[index] = 0;
                        staticWaterFlowSpeedMap[index] = 0;
                    }
                    changed = true;
                }
            }

            return changed;
        }

        public bool FillStaticWaterDepth(float depthMeters)
        {
            EnsureStaticWaterAuthoringData();
            RectInt oldBounds = staticWaterPixelBounds;
            ResizeStaticWaterBounds(depthMeters > 0f
                ? new RectInt(0, 0, staticWaterResolution, staticWaterResolution)
                : new RectInt(0, 0, 1, 1));
            byte[] depthMap = staticWaterDepthMap;
            float maximumDepth = Mathf.Max(
                0.1f,
                maximumStaticWaterDepthMeters);
            byte targetValue = EncodeStaticWaterDepth(
                Mathf.Clamp(depthMeters, 0f, maximumDepth),
                maximumDepth);
            bool changed = oldBounds != staticWaterPixelBounds;
            for (int index = 0; index < depthMap.Length; index++)
            {
                if (depthMap[index] == targetValue)
                    continue;

                depthMap[index] = targetValue;
                changed = true;
            }

            CompactStaticWaterData();
            return changed;
        }

        private static float CalculateStaticWaterBrushFalloff(
            float normalizedDistance,
            float hardness)
        {
            if (normalizedDistance <= hardness)
                return 1f;
            if (hardness >= 0.9999f)
                return normalizedDistance <= 1f ? 1f : 0f;

            float edgeProgress = Mathf.InverseLerp(
                hardness,
                1f,
                normalizedDistance);
            return 1f - Mathf.SmoothStep(0f, 1f, edgeProgress);
        }

        private static float CalculateNeighbourDepthAverage(
            byte[] source,
            RectInt bounds,
            int resolution,
            int centreX,
            int centreY,
            float maximumDepth)
        {
            if (source == null || source.Length == 0)
                return 0f;

            float total = 0f;
            int count = 0;
            for (int offsetY = -1; offsetY <= 1; offsetY++)
            {
                int y = centreY + offsetY;
                if (y < 0 || y >= resolution)
                    continue;

                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    int x = centreX + offsetX;
                    if (x < 0 || x >= resolution)
                        continue;

                    total += DecodeStaticWaterDepth(
                        ReadStaticWaterPixel(source, bounds, x, y),
                        maximumDepth);
                    count++;
                }
            }

            return count > 0 ? total / count : 0f;
        }

        private static float DecodeStaticWaterDepth(
            byte encodedDepth,
            float maximumDepth)
        {
            return encodedDepth / (float)byte.MaxValue * maximumDepth;
        }

        private static byte EncodeStaticWaterDepth(
            float depthMeters,
            float maximumDepth)
        {
            if (depthMeters <= 0.0001f)
                return 0;

            return (byte)Mathf.Clamp(
                Mathf.RoundToInt(
                    depthMeters / Mathf.Max(0.0001f, maximumDepth)
                    * byte.MaxValue),
                1,
                byte.MaxValue);
        }

        public bool HasUsableSurfaceDefinitions
        {
            get
            {
                if (SurfacePalette == null)
                    return false;

                foreach (TerrainSurfaceDefinition definition in SurfacePalette)
                {
                    if (definition != null && definition.IsUsable)
                        return true;
                }

                return false;
            }
        }

        public TerrainSurfaceDefinition GetSurfaceDefinition(TerrainKind terrain)
        {
            if (SurfacePalette == null || terrain == TerrainKind.Unknown)
                return null;

            foreach (TerrainSurfaceDefinition definition in SurfacePalette)
            {
                if (definition != null && definition.Terrain == terrain)
                    return definition;
            }

            return null;
        }

        public bool TryValidateSurfacePalette(out string error)
        {
            var used = new HashSet<TerrainKind>();
            if (SurfacePalette != null)
            {
                foreach (TerrainSurfaceDefinition definition in SurfacePalette)
                {
                    if (definition == null) continue;
                    TerrainKind terrain = definition.Terrain;
                    if (terrain == TerrainKind.Unknown || !Enum.IsDefined(typeof(TerrainKind), terrain))
                    {
                        error = "Choose a defined terrain kind for every Palette entry. Unknown is reserved for unpainted terrain.";
                        return false;
                    }
                    if (!used.Add(terrain))
                    {
                        error = $"The Palette contains multiple {terrain} entries. Each terrain kind can only be configured once per map.";
                        return false;
                    }
                }
            }
            error = null;
            return true;
        }

        public bool EnsureSurfaceAuthoringData()
        {
            bool changed = false;
            if (mapParams == null)
            {
                if (surfacePalette == null)
                {
                    surfacePalette = new List<TerrainSurfaceDefinition>();
                    changed = true;
                }

                if (surfacePalette.Count == 0)
                {
                    surfacePalette.Add(new TerrainSurfaceDefinition(
                        TerrainKind.GridTest,
                        "Grid Test",
                        surfacePatternTexture,
                        surfaceTint,
                        surfaceOpacity,
                        surfaceTileSizeMeters));
                    changed = true;
                }

                for (int index = 0; index < surfacePalette.Count; index++)
                {
                    TerrainSurfaceDefinition definition = surfacePalette[index];
                    if (definition == null)
                    {
                        definition = new TerrainSurfaceDefinition();
                        surfacePalette[index] = definition;
                        changed = true;
                    }

                    definition.Validate();
                }
            }

            if (ResizeSurfaceTypeMapIfNeeded())
                changed = true;

            if (surfaceDataVersion < 1)
            {
                // The single-surface format stored 255 for painted pixels.
                // Preserve those pixels as the original GridTest terrain.
                for (int index = 0; index < surfaceMask.Length; index++)
                {
                    if (surfaceMask[index] != 0)
                        surfaceMask[index] = (byte)TerrainKind.GridTest;
                }

                surfaceDataVersion = 1;
                changed = true;
            }

            return changed;
        }

        public int CalculateSurfaceAuthoringHash()
        {
            unchecked
            {
                int hash = surfaceDataVersion;
                hash = hash * 397 ^ SurfaceTransitionWidthMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceAlphaCoreWidthMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceAlphaBlendShare.GetHashCode();
                hash = hash * 397 ^ SurfaceBoundaryNoiseScaleMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceBoundaryNoiseAmplitudeMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceScatterCellSizeMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceScatterStrength.GetHashCode();
                hash = hash * 397 ^ SurfaceNoiseSeed;
                hash = hash * 397 ^ SurfaceBakeResolution;
                hash = hash * 397 ^ SurfaceMaskResolution;
                hash = hash * 397
                       ^ SurfacePatternAlphaNormalizationStrength.GetHashCode();
                hash = hash * 397 ^ SurfaceClosedContourAlphaEnabled.GetHashCode();
                hash = hash * 397 ^ SurfaceClosedContourAlphaResolution;
                hash = hash * 397 ^ SurfaceClosedContourEdgeAlphaMultiplier.GetHashCode();
                hash = hash * 397 ^ SurfaceClosedContourEdgeHoldDistanceMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceClosedContourFadeDistanceMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceClosedContourCenterAlphaMultiplier.GetHashCode();
                hash = hash * 397 ^ SurfaceClosedContourFadeStrength.GetHashCode();
                hash = hash * 397 ^ SurfaceClosedContourMinimumAreaSquareMeters.GetHashCode();
                hash = hash * 397 ^ SurfaceOutsideClosedContourAlphaMultiplier.GetHashCode();
                hash = hash * 397 ^ (heightMap != null
                    ? heightMap.GetInstanceID()
                    : 0);
                hash = hash * 397 ^ mapWidthMeters.GetHashCode();
                hash = hash * 397 ^ mapHeightMeters.GetHashCode();
                hash = hash * 397 ^ minimumHeightMeters.GetHashCode();
                hash = hash * 397 ^ maximumHeightMeters.GetHashCode();
                hash = hash * 397 ^ NormalizeSourceRange.GetHashCode();
                hash = hash * 397 ^ SurfaceSmoothingSigmaMeters.GetHashCode();
                hash = hash * 397 ^ ContourIntervalMeters.GetHashCode();
                if (SurfacePalette != null)
                {
                    hash = hash * 397 ^ SurfacePalette.Count;
                    foreach (TerrainSurfaceDefinition definition in SurfacePalette)
                    {
                        hash = definition != null
                            ? definition.AppendConfigurationHash(hash)
                            : hash * 397;
                    }
                }

                if (surfaceMask != null)
                {
                    for (int index = 0; index < surfaceMask.Length; index++)
                        hash = hash * 31 ^ surfaceMask[index];
                }

                return hash;
            }
        }

        public byte[] GetOrCreateSurfaceTypeMap()
        {
            EnsureSurfaceAuthoringData();
            return surfaceMask;
        }

        public bool PaintSurfaceType(
            Vector2 mapPositionMeters,
            float brushRadiusMeters,
            TerrainKind terrain) => PaintSurfaceType(
                mapPositionMeters, brushRadiusMeters, terrain, null, null);

        public bool PaintSurfaceType(
            Vector2 mapPositionMeters,
            float brushRadiusMeters,
            TerrainKind terrain,
            TerrainSurfaceDefinition brushDefinition,
            Action beforeChange)
        {
            if (!Enum.IsDefined(typeof(TerrainKind), terrain) || !TryValidateSurfacePalette(out _))
                return false;
            if (terrain != TerrainKind.Unknown && brushDefinition == null && GetSurfaceDefinition(terrain) == null)
                return false;

            int resolution = Mathf.Clamp(SurfaceMaskResolution, 64, 1024);
            byte[] typeMap = surfaceMask;
            bool hasPixels = typeMap != null && typeMap.Length > 0;
            // Scene strokes leave blank tiles untouched until a pixel changes.
            if (beforeChange == null || (hasPixels && typeMap.Length != resolution * resolution))
            {
                beforeChange?.Invoke();
                beforeChange = null;
                typeMap = GetOrCreateSurfaceTypeMap();
                hasPixels = true;
            }
            bool legacyMask = surfaceDataVersion < 1;
            Vector2 mapSize = MapSizeMeters;
            float radius = Mathf.Max(0.01f, brushRadiusMeters);
            float radiusSquared = radius * radius;
            int minimumX = Mathf.Clamp(
                Mathf.FloorToInt(
                    (mapPositionMeters.x - radius) / mapSize.x * resolution),
                0,
                resolution - 1);
            int maximumX = Mathf.Clamp(
                Mathf.CeilToInt(
                    (mapPositionMeters.x + radius) / mapSize.x * resolution),
                0,
                resolution - 1);
            int minimumY = Mathf.Clamp(
                Mathf.FloorToInt(
                    (mapPositionMeters.y - radius) / mapSize.y * resolution),
                0,
                resolution - 1);
            int maximumY = Mathf.Clamp(
                Mathf.CeilToInt(
                    (mapPositionMeters.y + radius) / mapSize.y * resolution),
                0,
                resolution - 1);
            byte targetValue = (byte)terrain;
            bool changed = false;

            for (int y = minimumY; y <= maximumY; y++)
            {
                float pixelMapY = (y + 0.5f) / resolution * mapSize.y;
                for (int x = minimumX; x <= maximumX; x++)
                {
                    float pixelMapX = (x + 0.5f) / resolution * mapSize.x;
                    float deltaX = pixelMapX - mapPositionMeters.x;
                    float deltaY = pixelMapY - mapPositionMeters.y;
                    if (deltaX * deltaX + deltaY * deltaY > radiusSquared)
                        continue;

                    int index = y * resolution + x;
                    byte previousValue = hasPixels ? typeMap[index] : (byte)0;
                    if (legacyMask && previousValue != 0)
                        previousValue = (byte)TerrainKind.GridTest;
                    if (previousValue == targetValue)
                        continue;

                    if (!changed)
                    {
                        beforeChange?.Invoke();
                        TerrainSurfaceDefinition existingDefinition = brushDefinition == null
                            ? null : GetSurfaceDefinition(terrain);
                        if (mapParams == null && brushDefinition != null && existingDefinition?.IsUsable != true)
                        {
                            surfacePalette ??= new List<TerrainSurfaceDefinition>();
                            int definitionIndex = surfacePalette.IndexOf(existingDefinition);
                            TerrainSurfaceDefinition copiedDefinition = brushDefinition.Copy();
                            if (definitionIndex >= 0)
                                surfacePalette[definitionIndex] = copiedDefinition;
                            else
                                surfacePalette.Add(copiedDefinition);
                        }

                        if (!hasPixels || legacyMask)
                            typeMap = GetOrCreateSurfaceTypeMap();
                        hasPixels = true;
                        legacyMask = false;
                        changed = true;
                    }

                    typeMap[index] = targetValue;
                }
            }

            return changed;
        }

        public bool FillSurfaceType(TerrainKind terrain)
        {
            if (!Enum.IsDefined(typeof(TerrainKind), terrain) || !TryValidateSurfacePalette(out _))
                return false;
            if (terrain != TerrainKind.Unknown && GetSurfaceDefinition(terrain) == null)
                return false;

            byte[] typeMap = GetOrCreateSurfaceTypeMap();
            byte targetValue = (byte)terrain;
            bool changed = false;
            for (int index = 0; index < typeMap.Length; index++)
            {
                if (typeMap[index] == targetValue)
                    continue;

                typeMap[index] = targetValue;
                changed = true;
            }

            return changed;
        }

        private bool ResizeSurfaceTypeMapIfNeeded()
        {
            int requestedResolution = Mathf.Clamp(SurfaceMaskResolution, 64, 1024);
            int requestedLength = requestedResolution * requestedResolution;
            if (surfaceMask != null && surfaceMask.Length == requestedLength)
                return false;

            byte[] previousMap = surfaceMask;
            surfaceMask = new byte[requestedLength];
            if (previousMap == null || previousMap.Length == 0)
                return true;

            int previousResolution = Mathf.RoundToInt(
                Mathf.Sqrt(previousMap.Length));
            if (previousResolution * previousResolution != previousMap.Length)
                return true;

            for (int y = 0; y < requestedResolution; y++)
            {
                int sourceY = Mathf.Clamp(
                    Mathf.FloorToInt(
                        (y + 0.5f) / requestedResolution * previousResolution),
                    0,
                    previousResolution - 1);
                for (int x = 0; x < requestedResolution; x++)
                {
                    int sourceX = Mathf.Clamp(
                        Mathf.FloorToInt(
                            (x + 0.5f) / requestedResolution * previousResolution),
                        0,
                        previousResolution - 1);
                    surfaceMask[y * requestedResolution + x] =
                        previousMap[sourceY * previousResolution + sourceX];
                }
            }

            return true;
        }

        public void SetBakedSurfaceVisual(Texture2D texture)
        {
            bakedSurfaceVisual = texture;
            surfaceBakeGeneratorVersion = CurrentSurfaceBakeGeneratorVersion;
            unchecked
            {
                surfaceBakeRevision++;
            }
        }

        public void SetTerrainCoverage(Texture2DArray coverage, Texture2D[] patterns, Vector4[] settings, Vector4[] tints, float seed)
        {
            terrainCoverage = coverage; terrainPatterns = patterns;
            terrainPatternSettings = settings; terrainPatternTints = tints; terrainPatternSeed = seed;
        }

        public void SetBakedGrassland(Texture2D mask, Texture2D pattern, Vector4[] rects,
            float tileSize, Vector2 alphaNormalization)
        {
            bakedGrasslandMask = mask;
            grasslandPattern = pattern;
            grasslandBladeRects = rects;
            grasslandTileSizeMeters = tileSize;
            grasslandAlphaNormalization = alphaNormalization;
        }

        public void SetBakedStaticWaterMask(Texture2D texture, Rect bounds)
        {
            bakedStaticWaterMask = texture;
            bakedStaticWaterBounds = bounds;
            staticWaterMaskBakeGeneratorVersion =
                CurrentStaticWaterMaskBakeGeneratorVersion;
            unchecked
            {
                staticWaterMaskBakeRevision++;
            }
        }

        public void SetBakedStaticWaterUv(Texture2D texture)
        {
            bakedStaticWaterUv = texture;
            unchecked { staticWaterMaskBakeRevision++; }
        }
#endif

#if UNITY_EDITOR
        public void OnBeforeSerialize()
        {
            // Keep the authoring palette Editor-only and serialize its runtime opacity.
            grasslandOpacity = GrasslandOpacity;
        }

        public void OnAfterDeserialize()
        {
        }
#endif

        private void OnValidate()
        {
            mapWidthMeters = Mathf.Max(1f, mapWidthMeters);
            mapHeightMeters = Mathf.Max(1f, mapHeightMeters);
            maximumHeightMeters = Mathf.Max(
                minimumHeightMeters + 0.01f,
                maximumHeightMeters);
            bakedHeightResolution = Mathf.Clamp(bakedHeightResolution, 128, 4096);
            surfaceSmoothingSigmaMeters = Mathf.Max(0f, surfaceSmoothingSigmaMeters);
            detailSmoothingSigmaMeters = Mathf.Max(0f, detailSmoothingSigmaMeters);
            preserveLargeStepHeightMeters = Mathf.Max(
                0f,
                preserveLargeStepHeightMeters);
            largeStepConfirmationDistanceMeters = Mathf.Max(
                0f,
                largeStepConfirmationDistanceMeters);
            minimumContourOpacity = Mathf.Clamp01(minimumContourOpacity);
            maximumContourOpacity = Mathf.Clamp01(maximumContourOpacity);
            outsideRevealDarkening = Mathf.Clamp01(outsideRevealDarkening);
            contourIntervalMeters = Mathf.Max(1f, contourIntervalMeters);
            minimumContourWidth = Mathf.Clamp(minimumContourWidth, 0.1f, 10f);
            maximumContourWidth = Mathf.Clamp(maximumContourWidth, 0.1f, 10f);
            maximumContourCoverage = Mathf.Clamp(maximumContourCoverage, 0.1f, 0.7f);
            contourEdgeSoftness = Mathf.Clamp(contourEdgeSoftness, 0.1f, 1.5f);
            viewportEdgeSamples = Mathf.Clamp(viewportEdgeSamples, 4, 128);
            viewportGridHeightSamples = Mathf.Clamp(
                viewportGridHeightSamples,
                2,
                128);
            staticWaterResolution = Mathf.Clamp(
                staticWaterResolution,
                64,
                1024);
            maximumStaticWaterDepthMeters = Mathf.Max(
                0.1f,
                maximumStaticWaterDepthMeters);
            maximumPassableStaticWaterDepthMeters = Mathf.Clamp(
                maximumPassableStaticWaterDepthMeters,
                0f,
                maximumStaticWaterDepthMeters);
            staticWaterEditorTileSizeMeters = Mathf.Max(
                0.1f,
                staticWaterEditorTileSizeMeters);
            staticWaterLayerTwoScale = Mathf.Max(
                0.1f,
                staticWaterLayerTwoScale);
            staticWaterWaveDistortion = Mathf.Clamp(
                staticWaterWaveDistortion,
                0f,
                0.2f);
            staticWaterWaveSpeed = Mathf.Max(0f, staticWaterWaveSpeed);
            staticWaterWaveLengthMeters = Mathf.Max(
                0.1f,
                staticWaterWaveLengthMeters);
            surfaceRevealEdgePixels = Mathf.Max(0f, surfaceRevealEdgePixels);
#if UNITY_EDITOR
            surfaceOpacity = Mathf.Clamp01(surfaceOpacity);
            surfaceTileSizeMeters = Mathf.Max(0.1f, surfaceTileSizeMeters);
            surfaceTransitionWidthMeters = Mathf.Max(
                0.1f,
                surfaceTransitionWidthMeters);
            surfaceAlphaCoreWidthMeters = Mathf.Max(
                0f,
                surfaceAlphaCoreWidthMeters);
            surfaceAlphaBlendShare = Mathf.Clamp01(surfaceAlphaBlendShare);
            surfaceBoundaryNoiseScaleMeters = Mathf.Max(
                0.1f,
                surfaceBoundaryNoiseScaleMeters);
            surfaceBoundaryNoiseAmplitudeMeters = Mathf.Max(
                0f,
                surfaceBoundaryNoiseAmplitudeMeters);
            surfaceScatterCellSizeMeters = Mathf.Max(
                0.05f,
                surfaceScatterCellSizeMeters);
            surfaceScatterStrength = Mathf.Clamp01(surfaceScatterStrength);
            surfaceBakeResolution = Mathf.Clamp(surfaceBakeResolution, 256, 4096);
            surfaceMaskResolution = Mathf.Clamp(surfaceMaskResolution, 64, 1024);
            surfacePatternAlphaNormalizationStrength = Mathf.Clamp01(
                surfacePatternAlphaNormalizationStrength);
            surfaceClosedContourAlphaResolution = Mathf.Clamp(
                surfaceClosedContourAlphaResolution,
                128,
                1024);
            surfaceClosedContourEdgeAlphaMultiplier = Mathf.Clamp(
                surfaceClosedContourEdgeAlphaMultiplier,
                0f,
                2f);
            surfaceClosedContourEdgeHoldDistanceMeters = Mathf.Max(
                0f,
                surfaceClosedContourEdgeHoldDistanceMeters);
            surfaceClosedContourFadeDistanceMeters = Mathf.Max(
                0.1f,
                surfaceClosedContourFadeDistanceMeters);
            surfaceClosedContourCenterAlphaMultiplier = Mathf.Clamp(
                surfaceClosedContourCenterAlphaMultiplier,
                0f,
                2f);
            surfaceClosedContourDistanceCurve = Mathf.Clamp(
                surfaceClosedContourDistanceCurve,
                0.1f,
                8f);
            surfaceClosedContourMinimumAreaSquareMeters = Mathf.Max(
                0f,
                surfaceClosedContourMinimumAreaSquareMeters);
            surfaceOutsideClosedContourAlphaMultiplier = Mathf.Clamp(
                surfaceOutsideClosedContourAlphaMultiplier,
                0f,
                2f);
            if (surfacePalette != null)
            {
                foreach (TerrainSurfaceDefinition definition in surfacePalette)
                    definition?.Validate();
            }
#endif
        }
    }
}
