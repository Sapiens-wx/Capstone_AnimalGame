using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using AnimalGame.Animals;
using AnimalGame.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AnimalGame.EditorTools
{
    /// <summary>Isolated player-loop and GPU checks. Saves only a disposable empty validation scene.</summary>
    public static class AnimalTurnDeformationValidation
    {
        private const string OutputDirectory = "output/validation/animal-turn";
        private const string RequestPath = "Temp/AnimalTurnDeformationValidation.request";
        private const string SessionPrefix = "AnimalTurnDeformationValidation.";
        private const string MaterialPath = "Assets/Materials/Animals/AnimalTurnDeformation.mat";
        private const string ShaderName = "AnimalGame/Animal Turn Deformation";
        private const string StrokeMaterialPath = "Assets/Materials/Animals/WolfStrokeAnimation.mat";
        private const string StrokeShaderName = "AnimalGame/Wolf Stroke Animation";
        private const string WolfPath = "Assets/Prefabs/Animals/Wolf/Wolf_Placeholder.prefab";
        private const int StrokeColumns = 24;
        private const int StrokeRows = 64;
        private const int InfluenceCount = 8;
        private static readonly int StrokeEnabled = Shader.PropertyToID("_StrokeEnabled");
        private static readonly int StrokeRowsX = Shader.PropertyToID("_StrokeRowsX");
        private static readonly int StrokeRowsY = Shader.PropertyToID("_StrokeRowsY");
        private static readonly int StrokeTurnCurve = Shader.PropertyToID("_StrokeTurnCurve");
        private static readonly int StrokeWeights0 = Shader.PropertyToID("_StrokeWeights0");
        private static readonly int StrokeWeights1 = Shader.PropertyToID("_StrokeWeights1");
        private static readonly int StrokeRect = Shader.PropertyToID("_StrokeRect");
        private static readonly string[] Prefabs =
        {
            "Assets/Prefabs/Animals/Muskrat/Muskrat_Placeholder.prefab",
            "Assets/Prefabs/Animals/PileatedWoodpecker/PileatedWoodpecker_Placeholder.prefab",
            "Assets/Prefabs/Animals/MountainGoat/MountainGoat_Placeholder.prefab",
            "Assets/Prefabs/Animals/MountainGoat/MountainGoat_Juvenile_Placeholder.prefab",
            "Assets/Prefabs/Animals/AmericanBison/AmericanBison_Placeholder.prefab",
            "Assets/Prefabs/Animals/AmericanBison/AmericanBison_Juvenile_Placeholder.prefab",
            "Assets/Prefabs/Animals/AmericanMarmot/AmericanMarmot_Placeholder.prefab",
            "Assets/Prefabs/Animals/NorthAmericanPorcupine/NorthAmericanPorcupine_Placeholder.prefab",
            "Assets/Prefabs/Animals/PrairieGrouse/PrairieGrouse_Placeholder.prefab",
            "Assets/Prefabs/Animals/Pronghorn/Pronghorn_Placeholder.prefab",
            "Assets/Prefabs/Animals/Pronghorn/Pronghorn_Juvenile_Placeholder.prefab",
            WolfPath
        };
        private static readonly int RendererToVisual = Shader.PropertyToID("_TurnRendererToVisual");
        private static readonly int VisualToRenderer = Shader.PropertyToID("_TurnVisualToRenderer");
        private static readonly int HeadTail = Shader.PropertyToID("_TurnHeadTail");
        private static readonly int Bend = Shader.PropertyToID("_TurnBendRadians");
        private static readonly int Sentinel = Shader.PropertyToID("_AnimalTurnValidationSentinel");
        private static readonly string[] ClipProperties =
        {
            "_PlayerUiClipEnabled", "_PlayerUiClipCenterPixels", "_PlayerUiClipRadiusPixels", "_PlayerUiClipSoftnessPixels"
        };
        private static readonly List<Sprite> PendingDestroyedSprites = new List<Sprite>();
        private static Report runtimeReport;
        private static PlayerLoopSystem originalPlayerLoop;
        private static bool playerLoopInstalled;

        [Serializable]
        private sealed class Report
        {
            public string unityVersion;
            public string graphicsDevice;
            public string completedUtc;
            public bool passed;
            public List<string> checks = new List<string>();
            public List<string> measurements = new List<string>();
            public List<string> errors = new List<string>();
            public List<string> samples = new List<string>();
        }

        private sealed class Pixels
        {
            public int Width;
            public int Height;
            public Color32[] Colors;
        }

        private sealed class SpriteSnapshot
        {
            public readonly Sprite Sprite;
            public readonly Material Material;
            public readonly Color Color;
            public readonly bool Enabled;
            private readonly Vector2[] vertices;
            private readonly Vector2[] uv;
            private readonly ushort[] triangles;
            private readonly Rect rect;
            private readonly Vector2 pivot;
            private readonly float pixelsPerUnit;

            public SpriteSnapshot(SpriteRenderer renderer)
            {
                Sprite = renderer.sprite;
                Material = renderer.sharedMaterial;
                Color = renderer.color;
                Enabled = renderer.enabled;
                Require(Sprite != null, renderer.name + " is missing its authored body Sprite");
                vertices = Sprite.vertices;
                uv = Sprite.uv;
                triangles = Sprite.triangles;
                rect = Sprite.rect;
                pivot = Sprite.pivot;
                pixelsPerUnit = Sprite.pixelsPerUnit;
            }

            public void CheckSourceUnmodified()
            {
                Require(Sprite != null && Sprite.rect == rect && Sprite.pivot == pivot
                    && Sprite.pixelsPerUnit == pixelsPerUnit, "An authored Sprite was modified or destroyed");
                Equal(vertices, Sprite.vertices, "Source geometry was modified");
                Equal(uv, Sprite.uv, "Source UVs were modified");
                Equal(triangles, Sprite.triangles, "Source triangles were modified");
            }

            public void CheckRuntime(Sprite runtime, int columns = 4, int rows = 24)
            {
                Require(runtime != null && runtime != Sprite, "Body still uses the unsubdivided source Sprite");
                Require(runtime.texture == Sprite.texture && runtime.rect == rect && runtime.pivot == pivot
                    && Mathf.Abs(runtime.pixelsPerUnit - pixelsPerUnit) < .0001f,
                    "Runtime subdivision changed texture, crop, pivot or pixels per unit");
                Require(runtime.vertices.Length == (columns + 1) * (rows + 1) && runtime.triangles.Length == columns * rows * 6,
                    $"Runtime Sprite {runtime.name} must use the {columns} by {rows} grid for its shader, got {runtime.vertices.Length} vertices and {runtime.triangles.Length} indices");

                // Fit the source's affine position-to-UV transform. This also handles an atlas rotation.
                int second = -1, third = -1;
                for (int i = 1; i < vertices.Length && third < 0; i++)
                for (int j = i + 1; j < vertices.Length; j++)
                    if (Mathf.Abs(Cross(vertices[i] - vertices[0], vertices[j] - vertices[0])) > .000001f)
                    { second = i; third = j; break; }
                Require(third >= 0, "Source Sprite has no nondegenerate UV reference triangle");
                Vector2 a = vertices[second] - vertices[0], b = vertices[third] - vertices[0];
                float determinant = Cross(a, b);
                Vector2[] actualVertices = runtime.vertices, actualUv = runtime.uv;
                for (int i = 0; i < actualVertices.Length; i++)
                {
                    Vector2 d = actualVertices[i] - vertices[0];
                    float u = Cross(d, b) / determinant, v = Cross(a, d) / determinant;
                    Vector2 expected = uv[0] + u * (uv[second] - uv[0]) + v * (uv[third] - uv[0]);
                    Require(Vector2.Distance(actualUv[i], expected) < .00005f,
                        "Subdivision changed the source's UV mapping at vertex " + i);
                }
                CheckSourceUnmodified();
            }
        }

        private sealed class Fixture : IDisposable
        {
            public readonly Scene Scene;
            public readonly GameObject Root;
            public readonly AnimalTurnDeformation Turn;
            public readonly Transform Visual;
            public readonly SpriteRenderer[] Bodies;
            public readonly SpriteSnapshot[] Sources;

            public Fixture(string path, bool legacyBody = false)
            {
                GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(source != null, "Missing animal prefab: " + path);
                Scene = Application.isPlaying ? SceneManager.CreateScene("Animal turn fixture " + Guid.NewGuid().ToString("N"))
                    : EditorSceneManager.NewPreviewScene();
                GameObject inactiveParent = null;
                try
                {
                    if (Application.isPlaying)
                    {
                        inactiveParent = new GameObject("Inactive validation setup");
                        SceneManager.MoveGameObjectToScene(inactiveParent, Scene);
                        inactiveParent.SetActive(false);
                    }
                    Root = inactiveParent != null ? Object.Instantiate(source, inactiveParent.transform) : Object.Instantiate(source);
                    Root.hideFlags = HideFlags.HideAndDontSave;
                    Root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    if (Root.transform.parent == null) SceneManager.MoveGameObjectToScene(Root, Scene);
                    Turn = Root.GetComponent<AnimalTurnDeformation>();
                    Require(Turn != null, path + " has no AnimalTurnDeformation");
                    if (legacyBody)
                    {
                        Set(Turn, "strokeRig", null);
                        Set(Turn, "turnMaterial", AssetDatabase.LoadAssetAtPath<Material>(MaterialPath));
                    }
                    Visual = Field<Transform>(Turn, "visualRoot");
                    Bodies = new[] { Field<SpriteRenderer>(Turn, "bodyRenderer") };
                    Require(Visual != null && Bodies[0] != null, "Expected a Visual Root and one body renderer: " + path);
                    Sources = new SpriteSnapshot[Bodies.Length];
                    for (int i = 0; i < Bodies.Length; i++) Sources[i] = new SpriteSnapshot(Bodies[i]);
                    if (Application.isPlaying)
                    {
                        foreach (MonoBehaviour behaviour in Root.GetComponentsInChildren<MonoBehaviour>(true))
                            if (behaviour != null && behaviour != Turn) behaviour.enabled = false;
                        Root.transform.SetParent(null, false);
                        Root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                        // Disabled discovery scripts still receive Awake; restore their authored body state afterwards.
                        for (int i = 0; i < Bodies.Length; i++)
                        { Bodies[i].enabled = Sources[i].Enabled; Bodies[i].color = Sources[i].Color; }
                    }
                }
                catch
                {
                    if (Root != null) Object.DestroyImmediate(Root);
                    CloseScene(Scene);
                    throw;
                }
                finally { if (inactiveParent != null) Object.DestroyImmediate(inactiveParent); }
            }

            public void Tick(float deltaTime) => Invoke(Turn, "TickVisuals", deltaTime);
            public void Reset(float angle = 0f)
            {
                Root.transform.rotation = Quaternion.Euler(0f, 0f, angle);
                Turn.ResetDeformation();
                Tick(1f / 60f);
            }
            public void Rotate(float angle, float deltaTime = 1f / 60f)
            {
                Root.transform.rotation = Quaternion.Euler(0f, 0f, angle);
                Tick(deltaTime);
            }
            public void Stop()
            {
                Turn.enabled = false;
                // Ordinary MonoBehaviours do not get deterministic Edit Mode lifecycle events.
                Invoke(Turn, "OnDisable");
            }
            public void Dispose()
            {
                if (Root != null)
                {
                    if (Turn != null) Stop();
                    Object.DestroyImmediate(Root);
                }
                if (Scene.IsValid()) CloseScene(Scene);
            }
            private static void CloseScene(Scene scene)
            {
                if (Application.isPlaying) SceneManager.UnloadSceneAsync(scene);
                else EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [MenuItem("Animal Game/Validation/Run Animal Turn Deformation Checks")]
        public static void RunMenu() => Run(false);

        // Explicit request files let an already open editor run once after its next script import.
        // No request means no callbacks, no polling and no effect on the current scene.
        [InitializeOnLoadMethod]
        private static void QueueRequestedValidation()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeState;
            EditorApplication.playModeStateChanged += OnPlayModeState;
            if (SessionState.GetString(SessionPrefix + "Phase", "") == "Exiting" && !EditorApplication.isPlaying)
                EditorApplication.delayCall += FinishEditorRun;
            if (File.Exists(RequestPath)) EditorApplication.delayCall += RunRequestedValidation;
        }

        private static void RunRequestedValidation()
        {
            if (!File.Exists(RequestPath)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += RunRequestedValidation;
                return;
            }
            File.Delete(RequestPath);
            Run(false);
        }

        // Keep graphics enabled: Unity -batchmode -executeMethod AnimalGame.EditorTools.AnimalTurnDeformationValidation.RunBatch
        public static void RunBatch() => Run(true);

        private static void Run(bool exit)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(SessionPrefix + "Restore", false))
            {
                Debug.LogError("Start animal turn validation from Edit Mode after the previous run has finished.");
                return;
            }
            var report = new Report
            {
                unityVersion = Application.unityVersion,
                graphicsDevice = SystemInfo.graphicsDeviceType + ": " + SystemInfo.graphicsDeviceName
            };
            try
            {
                Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Start animal turn validation from Edit Mode");
                Require(!SessionState.GetBool(SessionPrefix + "Restore", false), "Animal turn validation is already running");
                Check(report, "Existing animal AI, motor teleport, species and corpse regressions", ValidateExistingAnimalRegressions);
                SessionState.SetBool(SessionPrefix + "Restore", true);
                SessionState.SetBool(SessionPrefix + "Exit", exit);
                SessionState.SetString(SessionPrefix + "OriginalStartScene", AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
                SessionState.SetBool(SessionPrefix + "OriginalOptionsEnabled", EditorSettings.enterPlayModeOptionsEnabled);
                SessionState.SetInt(SessionPrefix + "OriginalOptions", (int)EditorSettings.enterPlayModeOptions);
                SessionState.SetBool(SessionPrefix + "OriginalPaused", EditorApplication.isPaused);
                SessionState.SetFloat(SessionPrefix + "OriginalTimeScale", Time.timeScale);
                string folder = "__AnimalTurnValidation_" + Guid.NewGuid().ToString("N");
                string directory = "Assets/" + folder;
                SessionState.SetString(SessionPrefix + "TemporaryDirectory", directory);
                AssetDatabase.CreateFolder("Assets", folder);
                Scene active = SceneManager.GetActiveScene();
                Scene temporary = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                string scenePath = directory + "/Validation.unity";
                try { Require(EditorSceneManager.SaveScene(temporary, scenePath), "Could not save the isolated validation scene"); }
                finally
                {
                    EditorSceneManager.CloseScene(temporary, true);
                    if (active.IsValid()) SceneManager.SetActiveScene(active);
                }
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
                Require(EditorSceneManager.playModeStartScene != null, "Could not import the isolated validation scene");
                // Force scene and domain reload; the user's loaded scenes are restored by Unity on exit.
                EditorSettings.enterPlayModeOptionsEnabled = false;
                EditorApplication.isPaused = false;
                SessionState.SetString(SessionPrefix + "Report", JsonUtility.ToJson(report));
                SessionState.SetString(SessionPrefix + "Phase", "Entering");
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error)
            {
                report.errors.Add(error.ToString());
                SaveReport(report);
                SessionState.SetBool(SessionPrefix + "Passed", false);
                FinishEditorRun();
            }
        }

        private static void OnPlayModeState(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(SessionPrefix + "Restore", false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                runtimeReport = JsonUtility.FromJson<Report>(SessionState.GetString(SessionPrefix + "Report", "{}"));
                Time.timeScale = 1f;
                EditorApplication.isPaused = false;
                PendingDestroyedSprites.Clear();
                originalPlayerLoop = PlayerLoop.GetCurrentPlayerLoop();
                PlayerLoopSystem loop = originalPlayerLoop;
                loop.subSystemList = (PlayerLoopSystem[])originalPlayerLoop.subSystemList.Clone();
                bool installed = false;
                for (int i = 0; i < loop.subSystemList.Length; i++)
                    if (loop.subSystemList[i].type == typeof(UnityEngine.PlayerLoop.Update))
                    {
                        PlayerLoopSystem update = loop.subSystemList[i];
                        var systems = new List<PlayerLoopSystem>(update.subSystemList);
                        systems.Add(new PlayerLoopSystem { type = typeof(AnimalTurnDeformationValidation), updateDelegate = RuntimeUpdate });
                        update.subSystemList = systems.ToArray();
                        loop.subSystemList[i] = update;
                        installed = true;
                        break;
                    }
                if (!installed)
                {
                    runtimeReport.errors.Add("Unity player Update loop is unavailable");
                    CompleteRuntimeRun();
                    return;
                }
                playerLoopInstalled = true;
                SessionState.SetString(SessionPrefix + "Phase", "Running");
                PlayerLoop.SetPlayerLoop(loop);
            }
            else if (state == PlayModeStateChange.ExitingPlayMode) RestorePlayerLoop();
            else if (state == PlayModeStateChange.EnteredEditMode) FinishEditorRun();
        }

        private static void RuntimeUpdate()
        {
            string phase = SessionState.GetString(SessionPrefix + "Phase", "");
            if (phase == "Running")
            {
                // This executes inside Unity's real player Update, where mutable Sprite geometry is supported.
                RunRuntimeChecks(runtimeReport);
                SessionState.SetString(SessionPrefix + "Phase", "Drain");
            }
            else if (phase == "Drain")
            {
                try
                {
                    foreach (Sprite sprite in PendingDestroyedSprites)
                        Require(sprite == null, "Last animal did not release its generated Sprite after the frame ended");
                    runtimeReport.measurements.Add("Deferred destruction: " + PendingDestroyedSprites.Count + " generated Sprites released after one frame");
                }
                catch (Exception error) { runtimeReport.errors.Add("Shared sprite cache deferred cleanup: " + error); }
                PendingDestroyedSprites.Clear();
                CompleteRuntimeRun();
            }
        }

        private static void CompleteRuntimeRun()
        {
            SaveReport(runtimeReport);
            SessionState.SetBool(SessionPrefix + "Passed", runtimeReport.passed);
            SessionState.SetString(SessionPrefix + "Phase", "Exiting");
            RestorePlayerLoop();
            EditorApplication.ExitPlaymode();
        }

        private static void RestorePlayerLoop()
        {
            if (!playerLoopInstalled) return;
            PlayerLoop.SetPlayerLoop(originalPlayerLoop);
            playerLoopInstalled = false;
        }

        private static void FinishEditorRun()
        {
            if (!SessionState.GetBool(SessionPrefix + "Restore", false)) return;
            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SessionState.GetString(SessionPrefix + "OriginalStartScene", ""));
            EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(SessionPrefix + "OriginalOptions", 0);
            EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(SessionPrefix + "OriginalOptionsEnabled", false);
            Time.timeScale = SessionState.GetFloat(SessionPrefix + "OriginalTimeScale", 1f);
            EditorApplication.isPaused = SessionState.GetBool(SessionPrefix + "OriginalPaused", false);
            string directory = SessionState.GetString(SessionPrefix + "TemporaryDirectory", "");
            if (directory.StartsWith("Assets/__AnimalTurnValidation_", StringComparison.Ordinal) && AssetDatabase.IsValidFolder(directory))
                AssetDatabase.DeleteAsset(directory);
            bool exit = SessionState.GetBool(SessionPrefix + "Exit", false);
            bool passed = SessionState.GetBool(SessionPrefix + "Passed", false);
            SessionState.SetBool(SessionPrefix + "Restore", false);
            SessionState.EraseString(SessionPrefix + "Phase");
            if (exit && Application.isBatchMode) EditorApplication.Exit(passed ? 0 : 1);
        }

        private static void RunRuntimeChecks(Report report)
        {
            RenderTexture initialActive = RenderTexture.active;
            bool initialSrgb = GL.sRGBWrite;
            UnityEngine.Random.State initialRandom = UnityEngine.Random.state;
            Vector4[] initialClip = new Vector4[ClipProperties.Length];
            for (int i = 0; i < ClipProperties.Length; i++)
                initialClip[i] = i == 1 ? Shader.GetGlobalVector(ClipProperties[i]) : new Vector4(Shader.GetGlobalFloat(ClipProperties[i]), 0, 0, 0);
            try
            {
                Directory.CreateDirectory(OutputDirectory);
                Require(Application.isPlaying, "Run mutable geometry checks inside the player loop");
                PlayerUiOrganicVisibility.DisableClip();
                Check(report, "All authored animals use their artwork rig and the Wolf stroke shader", () => ValidateConfiguration(report));
                Check(report, "Continuous heading, wraparound, reversal, pause, settling and frame rates", () => ValidateTiming(report));
                Check(report, "Subdivision, UV fidelity, shared cache, independent property blocks and cleanup", ValidateCacheAndLifecycle);
                Check(report, "Visual-space mapping, mirrored vertices and renderer bounds", ValidateBounds);
                Check(report, "Sprite replacement, juvenile scaling, visual offset and death", ValidateReplacementAndDeath);
                Check(report, "Imported animal brush strokes deform during travel and turns without Wolf-specific layers", ValidateWeightedStrokes);
                Check(report, "Wolf stroke gait, turn, pause, photo bounds, clipping, and corpse restoration", () => ValidateStrokeAnimation(report));
                Check(report, "Real animal straight / left / right GPU samples", () => ExportAnimals(report));
                Check(report, "GPU deformation agrees with CPU mesh, transparency and player UI clip", () => ValidateGpuReference(report));
                Check(report, "Shader remains supported with no compilation errors", ValidateShader);
            }
            catch (Exception exception) { report.errors.Add(exception.ToString()); }
            finally
            {
                RenderTexture.active = initialActive;
                GL.sRGBWrite = initialSrgb;
                UnityEngine.Random.state = initialRandom;
                for (int i = 0; i < ClipProperties.Length; i++)
                    if (i == 1) Shader.SetGlobalVector(ClipProperties[i], initialClip[i]);
                    else Shader.SetGlobalFloat(ClipProperties[i], initialClip[i].x);
            }
        }

        private static void SaveReport(Report report)
        {
            report.completedUtc = DateTime.UtcNow.ToString("O");
            report.passed = report.errors.Count == 0;
            Directory.CreateDirectory(OutputDirectory);
            File.WriteAllText(Path.Combine(OutputDirectory, "report.json"), JsonUtility.ToJson(report, true));
            WriteGallery(report);
            Debug.Log($"Animal turn deformation validation {(report.passed ? "PASSED" : "FAILED")}: " +
                $"{report.checks.Count} checks; report: {Path.GetFullPath(OutputDirectory)}/report.json");
            if (!report.passed) Debug.LogError(string.Join("\n", report.errors));
        }

        private static void Check(Report report, string name, Action action)
        {
            try { action(); report.checks.Add(name); }
            catch (Exception exception) { report.errors.Add(name + ": " + exception); }
        }

        private static void ValidateConfiguration(Report report)
        {
            Material expected = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            Require(expected != null && expected.shader != null && expected.shader.name == ShaderName,
                "Missing shared animal deformation material");
            Material strokeMaterial = AssetDatabase.LoadAssetAtPath<Material>(StrokeMaterialPath);
            Require(strokeMaterial != null && strokeMaterial.shader != null && strokeMaterial.shader.name == StrokeShaderName,
                "Missing shared Wolf stroke material");
            string materialTag = expected.GetTag("DisableBatching", false, "<missing>");
            string shaderTag = expected.shader.FindSubshaderTagValue(0, new ShaderTagId("DisableBatching")).name;
            var passProbe = new Material(expected) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                Require(passProbe.SetPass(0), "Animal turn shader could not select its rendering pass");
                string activatedTag = passProbe.GetTag("DisableBatching", false, "<missing>");
                report.measurements.Add("DisableBatching: material='" + materialTag + "', activatedMaterial='" + activatedTag +
                    "', declaredSubshader='" + shaderTag + "', shaderName='" + expected.shader.name + "'");
                // Query the declaration directly: GetTag(false) depends on an already selected subshader,
                // which is not guaranteed when validation starts before its first editor camera render.
                Require(string.Equals(shaderTag, "True", StringComparison.OrdinalIgnoreCase),
                    "Shader must declare object-space dynamic batching disabled; material tag='" + materialTag +
                    "', activated material tag='" + activatedTag + "', declared shader tag='" + shaderTag + "'");
            }
            finally { Object.DestroyImmediate(passProbe); }
            var importedRigs = new Dictionary<Sprite, WolfStrokeRig>();
            foreach (string path in Prefabs)
            {
                using var f = new Fixture(path);
                Require(Mathf.Abs(f.Turn.FollowTimeSeconds - .12f) < .0001f
                    && Mathf.Abs(f.Turn.MaximumBendDegrees - 22f) < .0001f, "Unexpected authored defaults: " + path);
                Require(f.Visual.name == "Visual Root" && Vector2.Distance(f.Turn.HeadAnchor, f.Turn.TailAnchor) > .001f,
                    "Missing shared coordinate space or degenerate head / tail anchors: " + path);
                Material assigned = Field<Material>(f.Turn, "turnMaterial");
                WolfStrokeRig rig = Field<WolfStrokeRig>(f.Turn, "strokeRig");
                Sprite source = f.Sources[0].Sprite;
                Require(assigned == strokeMaterial && rig != null && rig.Source == source
                    && IsStrokeWeightMap(rig.Weights0) && IsStrokeWeightMap(rig.Weights1),
                    "The authored body must use the Wolf shader and weights baked for its own Sprite: " + path);
                if (path == WolfPath)
                    Require(rig.PounceLayers != null, "The Wolf lost its dedicated pounce artwork");
                else
                {
                    Require(AssetDatabase.GetAssetPath(source).EndsWith("_Icon.png", StringComparison.OrdinalIgnoreCase)
                        && rig.Strokes.Count > 0 && rig.Strokes.Count < InfluenceCount && rig.PounceLayers == null,
                        "Imported animals must use a non-pounce rig on their new icon: " + path);
                    if (importedRigs.TryGetValue(source, out WolfStrokeRig existing))
                        Require(existing == rig, "The juvenile does not share the rig baked for its source artwork: " + path);
                    else
                        importedRigs.Add(source, rig);
                }
                var selected = new HashSet<SpriteRenderer>(f.Bodies);
                Require(selected.Count == 1, "Body renderer is listed twice: " + path);
                foreach (SpriteRenderer body in f.Bodies)
                    Require(body != null && body.transform.IsChildOf(f.Visual)
                        && (body.name == "Body Fill" || body.name == "Body Outline"),
                        "Only fill and outline may be deformed: " + path);
                foreach (SpriteRenderer renderer in f.Root.GetComponentsInChildren<SpriteRenderer>(true))
                    if (renderer.name.Contains("Direction") || renderer.name.Contains("Unknown"))
                        Require(!selected.Contains(renderer), "Direction / unknown visual was selected for bending: " + path);
                SpriteRenderer[] known = Field<SpriteRenderer[]>(f.Root.GetComponent<AnimalDiscoveryVisual>(), "knownRenderers");
                var photo = f.Root.GetComponent<AnimalPhotoSubject>();
                Require(known.Length == 1 && known[0] == f.Bodies[0] && photo != null
                    && photo.BodyRenderers.Count == 1 && photo.BodyRenderers[0] == f.Bodies[0],
                    "Discovery and photos must use only the combined body Sprite: " + path);
                f.Tick(1f / 60f);
                PlayerUiOrganicVisibility.RegisterRenderers(f.Bodies);
                try
                {
                    foreach (SpriteRenderer body in f.Bodies)
                        Require(body.sharedMaterial == assigned, "Player UI visibility replaced the animal shader: " + path);
                }
                finally { PlayerUiOrganicVisibility.UnregisterRenderers(f.Bodies); }
            }
            Require(importedRigs.Count == 8 && new HashSet<WolfStrokeRig>(importedRigs.Values).Count == 8,
                "Expected eight different source images and eight independently baked rigs");
        }

        private static bool IsStrokeWeightMap(Texture2D texture) => texture != null && texture.isReadable
            && texture.width == StrokeColumns + 1 && texture.height == StrokeRows + 1;

        private static void ValidateTiming(Report report)
        {
            using var f = new Fixture(Prefabs[0]);
            f.Reset();
            f.Rotate(90);
            Require(f.Turn.CurrentBendDegrees < -1 && f.Turn.CurrentBendDegrees >= -22.001f, "Left turn did not produce bounded tail lag");
            float left = f.Turn.CurrentBendDegrees;
            for (int i = 0; i < 30; i++) f.Tick(0);
            Require(Mathf.Abs(f.Turn.CurrentBendDegrees - left) < .00001f, "Pause continued relaxing the tail");
            for (int i = 0; i < 120; i++)
            {
                f.Tick(1f / 60f);
                Require(f.Turn.CurrentBendDegrees <= .00001f, "Settling overshot or rebounded");
            }
            Require(Mathf.Abs(f.Turn.CurrentBendDegrees) < .01f, "Body did not return straight after a turn");
            f.Reset();
            f.Rotate(-90);
            Require(f.Turn.CurrentBendDegrees > 1 && f.Turn.CurrentBendDegrees <= 22.001f, "Right turn did not produce the opposite bounded tail lag");
            f.Reset(359);
            f.Rotate(1);
            Require(f.Turn.CurrentBendDegrees < 0 && Mathf.Abs(f.Turn.CurrentBendDegrees) <= 2.001f,
                "359 to 1 degree wrap was interpreted as a full turn");
            f.Reset();
            f.Rotate(180);
            Require(Mathf.Abs(f.Turn.CurrentBendDegrees) > 1 && Mathf.Abs(f.Turn.CurrentBendDegrees) <= 22.001f,
                "180 degree reversal produced invalid / missing bend");
            f.Reset();
            for (int i = 1; i <= 30; i++) f.Rotate(i * 3);
            Require(f.Turn.CurrentBendDegrees < -1, "Sustained left turn lost lag");
            for (int i = 1; i <= 30; i++) f.Rotate(90 - i * 3);
            Require(f.Turn.CurrentBendDegrees > 1, "Continuous reverse turn did not change bend direction");
            float minimum = float.MaxValue, maximum = float.MinValue;
            foreach (int fps in new[] { 30, 60, 120 })
            {
                f.Reset();
                for (int frame = 1; frame <= fps; frame++) f.Rotate(90f * frame / fps, 1f / fps);
                float bend = f.Turn.CurrentBendDegrees;
                Require(bend < -1 && bend > -22, "Ordinary turn was either rigid or permanently clamped at " + fps + " FPS");
                report.measurements.Add(fps + " FPS constant 90 deg/s turn: tail lag " + bend.ToString("F4") + " deg");
                minimum = Mathf.Min(minimum, bend); maximum = Mathf.Max(maximum, bend);
            }
            Require(maximum - minimum < 1f, "Frame rates disagree by more than 1 degree: " + (maximum - minimum));
            f.Turn.ResetDeformation();
            Require(Mathf.Abs(f.Turn.CurrentBendDegrees) < .0001f, "Explicit spawn / teleport reset retained turn history");

            // Camera/debug Update can query before simulation; LateUpdate must still see the final heading.
            const float deltaTime = 1f / 60f;
            f.Reset();
            Invoke(f.Turn, "SynchronizeFrame", deltaTime, 100);
            f.Root.transform.rotation = Quaternion.Euler(0, 0, 10);
            Invoke(f.Turn, "SynchronizeFrame", deltaTime, 100);
            float finalPose = f.Turn.CurrentBendDegrees;
            Require(finalPose < -1, "An early bounds query locked the animal to its old pose for the rest of the frame");
            Invoke(f.Turn, "SynchronizeFrame", deltaTime, 100);
            Require(Mathf.Abs(f.Turn.CurrentBendDegrees - finalPose) < .00001f,
                "Repeated same-frame query integrated lag twice");
            Invoke(f.Turn, "SynchronizeFrame", deltaTime, 101);
            float nextPose = f.Turn.CurrentBendDegrees;
            Require(nextPose > finalPose && nextPose < 0, "Next-frame stationary query did not relax exactly once");
            Invoke(f.Turn, "SynchronizeFrame", deltaTime, 101);
            Require(Mathf.Abs(f.Turn.CurrentBendDegrees - nextPose) < .00001f,
                "Repeated second-frame query continued relaxing the lag");
            f.Reset(); f.Rotate(10, deltaTime);
            Require(Mathf.Abs(f.Turn.CurrentBendDegrees - finalPose) < .00001f,
                "Early / late queries changed the result compared with one final-pose integration");
        }

        private static void ValidateCacheAndLifecycle()
        {
            foreach (string path in Prefabs)
            {
                if (path == WolfPath) continue;
                Sprite[] generated;
                using (var first = new Fixture(path))
                using (var second = new Fixture(path))
                {
                    first.Tick(1f / 60f); second.Tick(1f / 60f);
                    generated = new[] { first.Bodies[0].sprite };
                    for (int i = 0; i < first.Bodies.Length; i++)
                    {
                        first.Sources[i].CheckRuntime(generated[i], StrokeColumns, StrokeRows);
                        Require(second.Bodies[i].sprite == generated[i], "Identical source Sprite was not cached across animals: " + path);
                        var block = new MaterialPropertyBlock();
                        first.Bodies[i].GetPropertyBlock(block);
                        block.SetFloat(Sentinel, 13 + i);
                        first.Bodies[i].SetPropertyBlock(block);
                    }
                    first.Reset(); first.Rotate(45);
                    // Wait for the turn to reach at least one authored stroke.
                    for (int step = 0; step < 4; step++) first.Tick(1f / 60f);
                    var firstPose = new StrokePose(first.Bodies[0]);
                    second.Reset(); second.Rotate(-45);
                    for (int step = 0; step < 4; step++) second.Tick(1f / 60f);
                    var secondPose = new StrokePose(second.Bodies[0]);
                    var after = new MaterialPropertyBlock(); first.Bodies[0].GetPropertyBlock(after);
                    Require(first.Turn.CurrentBendDegrees < 0 && second.Turn.CurrentBendDegrees > 0
                        && firstPose.Difference(secondPose) > .0001f
                        && firstPose.Difference(new StrokePose(first.Bodies[0])) < .000001f,
                        "Shared material leaked turn parameters between animals");
                    for (int i = 0; i < first.Bodies.Length; i++)
                    {
                        first.Bodies[i].GetPropertyBlock(after);
                        Require(after.GetFloat(Sentinel) == 13 + i, "Turn update erased another component's property block");
                        Require(first.Bodies[i].sprite == generated[i], "Runtime Sprite was recreated on an ordinary frame");
                    }
                    first.Stop();
                    for (int i = 0; i < first.Bodies.Length; i++)
                    {
                        Require(first.Bodies[i].sprite == first.Sources[i].Sprite
                            && first.Bodies[i].sharedMaterial == first.Sources[i].Material,
                            "Disable did not restore source Sprite / material: " + path);
                        Require(generated[i] != null && second.Bodies[i].sprite == generated[i], "Disable destroyed a cache entry another animal uses");
                        first.Sources[i].CheckSourceUnmodified();
                    }
                    first.Turn.enabled = true;
                    Invoke(first.Turn, "OnEnable");
                    first.Tick(1f / 60f);
                    Require(Mathf.Abs(first.Turn.CurrentBendDegrees) < .0001f, "Re-enable reused stale heading history");
                    for (int i = 0; i < first.Bodies.Length; i++)
                        Require(first.Bodies[i].sprite == generated[i], "Re-enable missed an existing shared cache entry");
                }
                foreach (Sprite sprite in generated)
                    if (Application.isPlaying) PendingDestroyedSprites.Add(sprite);
                    else Require(sprite == null, "Last animal did not release its generated Sprite: " + path);
            }
        }

        private static void ValidateBounds()
        {
            foreach (string path in Prefabs)
            {
                if (path == WolfPath) continue;
                using var f = new Fixture(path, legacyBody: true);
                foreach (int direction in new[] { -1, 1 })
                foreach (int flips in new[] { 0, 1, 2, 3 })
                {
                    foreach (SpriteRenderer body in f.Bodies) { body.flipX = (flips & 1) != 0; body.flipY = (flips & 2) != 0; }
                    f.Reset(); f.Rotate(direction * 90f);
                    foreach (SpriteRenderer body in f.Bodies) CheckRendererBounds(f, body);
                }
                f.Visual.localPosition += new Vector3(.027f, -.018f, 0f); // Peck / body offsets do not change the shared axis.
                f.Visual.localScale *= .65f;
                f.Tick(1f / 60f);
                foreach (SpriteRenderer body in f.Bodies) CheckRendererBounds(f, body);
            }
        }

        private static void CheckRendererBounds(Fixture f, SpriteRenderer renderer)
        {
            var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
            Matrix4x4 toVisual = block.GetMatrix(RendererToVisual), fromVisual = block.GetMatrix(VisualToRenderer);
            Matrix4x4 expected = f.Visual.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            for (int i = 0; i < 16; i++) Require(Mathf.Abs(toVisual[i] - expected[i]) < .0001f, "Uploaded renderer-to-Visual Root matrix is incorrect");
            Vector4 headTail = block.GetVector(HeadTail);
            Require(Vector2.Distance(new Vector2(headTail.x, headTail.y), f.Turn.HeadAnchor) < .0001f
                && Vector2.Distance(new Vector2(headTail.z, headTail.w), f.Turn.TailAnchor) < .0001f,
                "Fill / outline did not receive the shared head and tail anchors");
            Bounds local = renderer.localBounds, world = renderer.bounds;
            local.Expand(.0002f); world.Expand(.0002f);
            foreach (Vector2 vertex in renderer.sprite.vertices)
            {
                Vector3 point = new Vector3(vertex.x * (renderer.flipX ? -1 : 1), vertex.y * (renderer.flipY ? -1 : 1), 0);
                Vector3 reference = Deform(point, toVisual, fromVisual, headTail, block.GetFloat(Bend));
                Require(local.Contains(reference), "Shader-deformed vertex lies outside SpriteRenderer.localBounds: " + renderer.name);
                Require(world.Contains(renderer.transform.TransformPoint(reference)), "Shader-deformed vertex lies outside world rendering / photo bounds");
            }
        }

        private static void ValidateReplacementAndDeath()
        {
            using var f = new Fixture(Prefabs[3], legacyBody: true);
            var texture = new Texture2D(24, 40, TextureFormat.RGBA32, false);
            Sprite replacement = Sprite.Create(texture, new Rect(2, 3, 18, 31), new Vector2(.3f, .6f), 100);
            replacement.name = "Validation replacement body";
            try
            {
                f.Reset(); f.Rotate(90);
                f.Bodies[0].sprite = replacement;
                var replacementSource = new SpriteSnapshot(f.Bodies[0]);
                f.Visual.localScale *= .65f;
                f.Visual.localPosition += Vector3.up * .03f;
                f.Tick(1f / 60f);
                replacementSource.CheckRuntime(f.Bodies[0].sprite);
                CheckRendererBounds(f, f.Bodies[0]);
                f.Stop();
                Require(f.Bodies[0].sprite == replacement, "Disable lost an externally replaced juvenile body Sprite");
                f.Turn.enabled = true; Invoke(f.Turn, "OnEnable"); f.Tick(1f / 60f);
                AnimalAgent agent = f.Root.GetComponent<AnimalAgent>();
                Require(agent != null && agent.Config != null, "Juvenile has no health configuration");
                var health = new AnimalHealth(agent.Config);
                Set(agent, "<Health>k__BackingField", health);
                health.Damage(float.MaxValue);
                f.Tick(1f / 60f);
                Require(f.Bodies[0].sprite == replacement, "Death did not restore the latest undeformed body Sprite");
                Require(Mathf.Abs(f.Turn.CurrentBendDegrees) < .0001f, "Dead animal retained turn lag");
                f.Bodies[0].sprite = f.Sources[0].Sprite; // A corpse swap must remain authoritative on subsequent ticks.
                f.Tick(1f / 60f);
                Require(f.Bodies[0].sprite == f.Sources[0].Sprite, "Dead tick overwrote the corpse Sprite swap");
            }
            finally { Object.DestroyImmediate(replacement); Object.DestroyImmediate(texture); }
        }

        private static void ValidateWeightedStrokes()
        {
            const float step = 1f / 60f;
            foreach (string path in Prefabs)
            {
                if (path == WolfPath) continue;
                using var f = new Fixture(path);
                var agent = f.Root.GetComponent<AnimalAgent>();
                var motor = f.Root.GetComponent<AnimalMotor>();
                Require(agent != null && agent.Config != null && motor != null, "Missing stroke motion inputs: " + path);
                Set(agent, "<Motor>k__BackingField", motor);
                var body = f.Bodies[0];
                Sprite original = f.Sources[0].Sprite;
                f.Reset();
                var rest = new StrokePose(body);
                Require(rest.Block.GetFloat(StrokeEnabled) == 1f && rest.Pounce == null
                    && rest.DistanceFromRest() < .0001f,
                    "The new animal must use the weighted stroke shader and retain its rest silhouette: " + path);
                f.Sources[0].CheckRuntime(body.sprite, StrokeColumns, StrokeRows);
                foreach (float speed in new[] { agent.Config.DailyMoveSpeedMetersPerSecond, agent.Config.FleeSpeedMetersPerSecond })
                {
                    Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", speed);
                    for (int frame = 0; frame < 18; frame++) f.Tick(step);
                    var stride = new StrokePose(body);
                    Require(stride.Block.GetFloat(StrokeEnabled) == 1f && stride.Pounce == null
                        && stride.Difference(rest) > .0001f, "Travel did not animate the imported stroke weights: " + path);
                    CheckStrokeBounds(body, stride);
                    f.Tick(0f);
                    Require(stride.Difference(new StrokePose(body)) < .00001f, "A paused weighted pose changed: " + path);
                }

                bool isBison = path.StartsWith("Assets/Prefabs/Animals/AmericanBison/", StringComparison.Ordinal);
                if (isBison || path.StartsWith("Assets/Prefabs/Animals/Pronghorn/", StringComparison.Ordinal))
                    CheckWeightedGallop(f, body, motor, agent.Config.DailyMoveSpeedMetersPerSecond,
                        isBison ? 4 : 3, isBison ? 1.4f : 2.1f);

                Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", 0f);
                foreach (int direction in new[] { -1, 1 })
                    CheckWeightedTurn(f, body, rest, direction);

                f.Turn.ResetDeformation();
                Require(new StrokePose(body).Difference(rest) < .0001f, "Reset retained a weighted pose: " + path);
                var health = new AnimalHealth(agent.Config);
                Set(agent, "<Health>k__BackingField", health);
                health.Damage(float.MaxValue);
                f.Tick(step);
                var dead = new MaterialPropertyBlock();
                body.GetPropertyBlock(dead);
                Require(body.sprite == original && dead.GetFloat(StrokeEnabled) == 0f,
                    "Death did not restore the original imported sprite: " + path);
            }
        }

        private static void CheckWeightedTurn(Fixture f, SpriteRenderer body, StrokePose rest, int direction)
        {
            const float step = 1f / 120f;
            var rig = Field<WolfStrokeRig>(f.Turn, "strokeRig");
            Sprite sprite = rig.Source;
            float height = sprite.rect.height / sprite.pixelsPerUnit;
            int head = 1, tail = rig.Strokes.Count;
            Vector2 tailPivot = (Vector2.Scale(rig.Strokes[tail - 1].Pivot, sprite.rect.size)
                - sprite.pivot) / sprite.pixelsPerUnit;
            float TailTravel(StrokePose pose) => Vector2.Distance(pose.TransformStroke(tail, tailPivot),
                rest.TransformStroke(tail, tailPivot));

            f.Reset();
            StrokePose turn = rest;
            for (int frame = 1; frame <= 30; frame++)
            {
                f.Rotate(direction * frame * 3.5f, step);
                turn = new StrokePose(body);
                if (frame == 9)
                    Require(Mathf.Abs(Mathf.DeltaAngle(rest.Angle(head), turn.Angle(head))) > .25f
                        && TailTravel(turn) < height * .0001f,
                        f.Root.name + " should turn the front stroke before the tail");
                if (frame % 6 == 0) CheckStrokeBounds(body, turn);
            }
            Require(TailTravel(turn) > height * .001f,
                f.Root.name + " should carry the turn through to the tail stroke");

            var torso = new Color32(255, 0, 0, 0);
            Vector2 Centerline(float position) => turn.Transform(
                new Vector2(0f, (position * sprite.rect.height - sprite.pivot.y) / sprite.pixelsPerUnit), torso, default);

            Vector2 bottom = Centerline(0f), chord = Centerline(1f) - bottom;
            float midpointOffset = Mathf.Abs(Cross(chord.normalized, Centerline(.5f) - bottom));
            Require(turn.Difference(rest) > .0001f && midpointOffset > height * .001f,
                f.Root.name + " should curve the torso through its depth during a turn");
        }

        private static void CheckWeightedGallop(Fixture f, SpriteRenderer body, AnimalMotor motor,
            float walkSpeed, int leftStroke, float cyclesPerSecond)
        {
            const float step = 1f / 60f;
            float previousPhase = Field<float>(f.Turn, "gallopPhase");
            f.Tick(step);
            float phaseStep = Mathf.Repeat(Field<float>(f.Turn, "gallopPhase") - previousPhase, 1f);
            Require(Mathf.Abs(phaseStep - cyclesPerSecond * step) < .0001f,
                $"{f.Root.name} gallop should cycle at {cyclesPerSecond} Hz at full speed");

            var rig = Field<WolfStrokeRig>(f.Turn, "strokeRig");
            Sprite sprite = rig.Source;
            Vector2 Pivot(int stroke) => (Vector2.Scale(rig.Strokes[stroke - 1].Pivot, sprite.rect.size)
                - sprite.pivot) / sprite.pixelsPerUnit;
            int rightStroke = leftStroke + 1;
            Vector2 left = Pivot(leftStroke), right = Pivot(rightStroke);
            float HorizontalGap(StrokePose pose) => pose.TransformStroke(rightStroke, right).x - pose.TransformStroke(leftStroke, left).x;

            Require(At(0f).Stretch(0) > .1f && At(.5f).Stretch(0) < -.1f,
                $"{f.Root.name} gallop should stretch and compress the torso");
            Require(HorizontalGap(At(.25f)) - HorizontalGap(At(.75f)) > (right.x - left.x) * .25f,
                $"{f.Root.name} shoulder strokes should move apart and back together");
            for (int i = 0; i < 12; i++)
                CheckStrokeBounds(body, At(i / 12f), requireUnfolded: true);

            Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", walkSpeed);
            for (int i = 0; i < 18; i++) f.Tick(step);
            Require(At(0f).Difference(At(.5f)) < .00001f, $"{f.Root.name} gallop should fade out at a walk");

            StrokePose At(float phase)
            {
                Set(f.Turn, "gallopPhase", phase);
                f.Tick(0f);
                return new StrokePose(body);
            }
        }

        private static void ValidateStrokeAnimation(Report report)
        {
            const int leftFlank = 4;
            const int rightFlank = 5;
            RequireGraphics();
            using var f = new Fixture(WolfPath);
            using var other = new Fixture(WolfPath);
            foreach (var renderer in other.Root.GetComponentsInChildren<SpriteRenderer>(true))
                renderer.enabled = false;
            SpriteRenderer body = f.Bodies[0];
            ShowOnlyBodies(f);
            var agent = f.Root.GetComponent<AnimalAgent>();
            var motor = f.Root.GetComponent<AnimalMotor>();
            Require(agent != null && agent.Config != null && motor != null, "Wolf fixture is missing its authored movement data");
            Require(Mathf.Approximately(agent.Config.TurnSpeedDegreesPerSecond, 210f), "Wolf facing should turn at 210°/s");
            Set(agent, "<Motor>k__BackingField", motor);

            f.Stop();
            float framing = Framing(f);
            Pixels source = Capture(f.Scene, f.Visual, framing);
            f.Turn.enabled = true;
            f.Reset();
            other.Reset();
            Sprite mesh = body.sprite;
            var wolfRig = Field<WolfStrokeRig>(f.Turn, "strokeRig");
            Require(Mathf.Abs(body.transform.localScale.x / body.transform.localScale.y - 1.2f) < .001f,
                "Wolf sprite should be 20% wider in its local horizontal axis");
            Sprite art = wolfRig.Source;
            Vector2 Pivot(int stroke) => (Vector2.Scale(wolfRig.Strokes[stroke - 1].Pivot, art.rect.size)
                - art.pivot) / art.pixelsPerUnit;
            Require(mesh.texture == wolfRig.PounceLayers && mesh.vertices.Length == 340 && mesh.triangles.Length == 960
                && other.Bodies[0].sprite == mesh, "Grounded Wolves must share the authored ten-strip sprite");
            var neutral = new StrokePose(body);
            Pixels idle = Capture(f.Scene, f.Visual, framing);
            Require(VisiblePixels(idle) > 30 && PixelDifference(source, idle) > .0001f,
                "The idle Wolf must display the living strokes on the source silhouette");
            WritePng(idle, "wolf-stroke-idle.png", report);
            ValidateRelaxedStrokes(f, body, wolfRig, report);
            f.Reset();

            AnimalPhotoSubject photo = f.Root.GetComponent<AnimalPhotoSubject>();
            Require(photo != null && photo.BodyRenderers.Count == 1 && photo.BodyRenderers[0] == body,
                "Discovery and photo framing must still use the single Wolf body renderer");

            const float step = 1f / 60f;
            Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", 0f);
            Invoke(f.Turn, "SynchronizeFrame", step, 1000);
            Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", agent.Config.DailyMoveSpeedMetersPerSecond);
            Invoke(f.Turn, "SynchronizeFrame", step, 1000);
            var firstStep = new StrokePose(body);
            Require(firstStep.DistanceFromRest() > .0001f, "The later simulation speed did not reach the shader this frame");
            Invoke(f.Turn, "SynchronizeFrame", step, 1000);
            Require(firstStep.Difference(new StrokePose(body)) < .00001f, "Repeated pose queries in one frame integrated the gait twice");
            Require(photo.TryGetWorldBounds(out Bounds photoBounds) && photoBounds == body.bounds,
                "The photo query did not get the deformed Wolf's bounds");
            var photoPose = new StrokePose(body);
            Require(photo.TryGetWorldBounds(out Bounds repeatedBounds) && repeatedBounds == photoBounds
                && photoPose.Difference(new StrokePose(body)) < .00001f, "Repeated photo queries changed the same-frame pose");

            float maxWalk = 0f;
            float previousStride = 0f, stridePeriod = 0f;
            int lastStrideCrossing = -1;
            bool leftExtended = false, rightExtended = false;
            Pixels walk = null, run = null;
            for (int phase = 0; phase < 2; phase++)
            {
                f.Reset();
                Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", phase == 0
                    ? agent.Config.DailyMoveSpeedMetersPerSecond : agent.Config.FleeSpeedMetersPerSecond);
                for (int frame = 0; frame < 90; frame++)
                {
                    f.Tick(step);
                    var pose = new StrokePose(body);
                    if (phase == 0)
                    {
                        float left = pose.Stretch(leftFlank), right = pose.Stretch(rightFlank);
                        leftExtended |= left > .005f && right < -.005f;
                        rightExtended |= right > .005f && left < -.005f;
                        if (frame >= 15)
                            maxWalk = Mathf.Max(maxWalk, Mathf.Abs(left), Mathf.Abs(right));
                    }
                    else if (frame >= 15)
                    {
                        float stride = Field<float>(f.Turn, "gallopPhase");
                        if (stride < previousStride)
                        {
                            if (lastStrideCrossing >= 0)
                                stridePeriod = (frame - lastStrideCrossing) * step;
                            lastStrideCrossing = frame;
                        }
                        previousStride = stride;
                    }
                    if (frame == 42)
                    {
                        Require(body.sprite == mesh && pose.Pounce != null,
                            "The Wolf lost a stroke layer while changing gait");
                        CheckStrokeBounds(body, pose);
                        if (phase == 0) walk = Capture(f.Scene, f.Visual, framing);
                        else run = Capture(f.Scene, f.Visual, framing);
                    }
                }
            }
            Require(leftExtended && rightExtended && maxWalk >= .027f && maxWalk <= .032f,
                $"Expected alternating walking flanks with 3% stretch, got {maxWalk:P2}");
            Require(Mathf.Abs(stridePeriod - 1f / 2.1f) <= step,
                $"Expected a 2.1 Hz longitudinal gallop cycle, got a {stridePeriod:F3}s period");
            ValidatePounce(f, body, report);
            Require(VisiblePixels(walk) > 30 && VisiblePixels(run) > 30
                && PixelDifference(idle, walk) > .0003f && PixelDifference(idle, run) > .0003f,
                "The new shader did not render visible moving strokes at walk and run speeds");
            WritePng(walk, "wolf-stroke-walk.png", report);
            WritePng(run, "wolf-stroke-run.png", report);

            var held = new StrokePose(body);
            for (int i = 0; i < 10; i++) f.Tick(0);
            Require(held.Difference(new StrokePose(body)) < .00001f, "Paused gait continued to advance");
            Require(neutral.Difference(new StrokePose(other.Bodies[0])) < .00001f,
                "One Wolf's animated property block leaked into another");
            Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", 0f);
            for (int i = 0; i < 13; i++) f.Tick(step);
            Require(body.sprite == mesh && new StrokePose(body).DistanceFromRest() < .001f,
                "Wolf stride did not settle back into the layered idle after 0.2 seconds");

            var originalBrain = agent.Brain;
            var retreatBrain = new AnimalBrain(null, null);
            Set(agent, "<Brain>k__BackingField", retreatBrain);
            motor.LockFacing(Vector2.up);
            try
            {
                Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", agent.Config.DailyMoveSpeedMetersPerSecond * .4f);
                Set(retreatBrain, "<State>k__BackingField", AnimalState.Daily);
                f.Reset();
                for (int i = 0; i < 16; i++) f.Tick(step);
                var originalPose = new StrokePose(body);

                Set(retreatBrain, "<State>k__BackingField", AnimalState.Curious);
                f.Reset();
                f.Tick(step);
                Require(new StrokePose(body).Stretch(0) is < 0f and > -.05f,
                    "Wolf retreat compaction should blend in gradually");
                for (int i = 0; i < 15; i++) f.Tick(step);
                var retreatPose = new StrokePose(body);
                CheckStrokeBounds(body, retreatPose, requireUnfolded: true);
                Vector2 origin = retreatPose.TransformStroke(0, Vector2.zero);
                float width = Vector2.Distance(origin, retreatPose.TransformStroke(0, Vector2.right));
                float height = Vector2.Distance(origin, retreatPose.TransformStroke(0, Vector2.up));
                Require(Mathf.Abs(width - 1f) < .002f && Mathf.Abs(height - .86f) < .002f,
                    $"Only the Wolf's length should shrink during retreat, got {width:P1} width and {height:P1} length");
                var originalX = originalPose.Block.GetVectorArray(StrokeRowsX);
                var retreatX = retreatPose.Block.GetVectorArray(StrokeRowsX);
                for (int stroke = 0; stroke < InfluenceCount; stroke++)
                    Require(Vector4.Distance(originalX[stroke], retreatX[stroke]) < .0001f,
                        "Wolf retreat changed a stroke's horizontal position or shape");
                float shiverMin = origin.y, shiverMax = origin.y;
                for (int i = 0; i < 12; i++)
                {
                    f.Tick(step);
                    float y = new StrokePose(body).TransformStroke(0, Vector2.zero).y;
                    shiverMin = Mathf.Min(shiverMin, y);
                    shiverMax = Mathf.Max(shiverMax, y);
                }
                Require(shiverMax - shiverMin is > .022f and < .03f,
                    "The retreat shiver should oscillate quickly within a small longitudinal range");
                Set(retreatBrain, "<State>k__BackingField", AnimalState.Fleeing);
                for (int i = 0; i < 15; i++) f.Tick(step);
                Require(Mathf.Abs(new StrokePose(body).Stretch(0)) < .001f,
                    "Wolf compaction persisted after switching from retreat to fleeing");
            }
            finally
            {
                motor.ClearMovementOverrides();
                Set(agent, "<Brain>k__BackingField", originalBrain);
            }

            Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", agent.Config.FleeSpeedMetersPerSecond);
            foreach (string state in new[] { "<IsAerialMovement>k__BackingField", "<IsPerchedMovement>k__BackingField", "wasDisplaced" })
            {
                Set(motor, state, true);
                f.Reset();
                for (int i = 0; i < 20; i++) f.Tick(step);
                var nonGround = new StrokePose(body);
                Require(body.sprite.texture == art.texture && nonGround.Pounce == null && nonGround.DistanceFromRest() < .00001f,
                    "A non-ground movement played the gait: " + state);
                Set(motor, state, false);
            }

            // Stress both lag signs across several full running cycles without relying
            // on which foot happens to be loaded in the exported frame.
            Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", agent.Config.FleeSpeedMetersPerSecond);
            foreach (int direction in new[] { -1, 1 })
            {
                f.Reset();
                for (int frame = 0; frame < 63; frame++)
                {
                    f.Rotate(direction * (frame + 1) * 75f, step);
                    if (frame < 15 || frame % 3 != 0) continue;
                    Require(f.Turn.CurrentBendDegrees * direction < -21.9f,
                        "Combined Wolf test did not reach its maximum turn lag");
                    CheckStrokeBounds(body, new StrokePose(body), requireUnfolded: true);
                }
            }
            Set(motor, "<CurrentSpeedMetersPerSecond>k__BackingField", 0f);

            var unturned = new StrokePose[14];
            f.Reset();
            for (int frame = 0; frame < unturned.Length; frame++)
            {
                f.Tick(step);
                unturned[frame] = new StrokePose(body);
            }
            foreach (int direction in new[] { -1, 1 })
            {
                f.Reset();
                for (int frame = 1; frame <= unturned.Length; frame++)
                {
                    f.Rotate(direction * frame * 3.5f, step);
                    if (frame != 2 && frame != 5 && frame != 10) continue;
                    var pose = new StrokePose(body);
                    StrokePose baseline = unturned[frame - 1];
                    float headDelta = Vector2.Distance(pose.Ink(3, .5f, .5f), baseline.Ink(3, .5f, .5f));
                    float bodyDelta = Vector2.Distance(pose.Ink(6, .5f, .5f), baseline.Ink(6, .5f, .5f));
                    float tailDelta = Vector2.Distance(pose.Ink(9, .5f, .5f), baseline.Ink(9, .5f, .5f));
                    Require(headDelta > .001f && (frame >= 5 ? bodyDelta > .001f : bodyDelta < .0001f)
                        && (frame >= 10 ? tailDelta > .001f : tailDelta < .0001f),
                        $"Turn reveal out of order at frame {frame}: head={headDelta:F4}, body={bodyDelta:F4}, tail={tailDelta:F4}");
                    CheckStrokeBounds(body, pose, requireUnfolded: true);
                }
            }

            f.Reset();
            f.Rotate(5);
            float shallowCompression = new StrokePose(body).Stretch(leftFlank);
            StrokePose TurnAtSpeed(int direction, int frames)
            {
                f.Reset();
                for (int frame = 1; frame <= frames; frame++) f.Rotate(direction * frame * 3.5f, step);
                return new StrokePose(body);
            }
            StrokePose slightLeft = TurnAtSpeed(1, 12);
            StrokePose turnLeft = TurnAtSpeed(1, 26), turnRight = TurnAtSpeed(-1, 26);
            float TorsoBend(StrokePose pose)
            {
                Vector2 upper = pose.Ink(0, .5f, .05f) - pose.Ink(0, .5f, .25f);
                Vector2 lower = pose.Ink(0, .5f, .72f) - pose.Ink(0, .5f, .96f);
                upper.x *= body.transform.localScale.x / body.transform.localScale.y;
                lower.x *= body.transform.localScale.x / body.transform.localScale.y;
                return Vector2.SignedAngle(lower, upper);
            }
            float leftCurve = TorsoBend(turnLeft), rightCurve = TorsoBend(turnRight);
            float slightCurve = TorsoBend(slightLeft);
            Require(slightCurve > 0f && slightCurve < leftCurve - 5f,
                $"A 42° turn should bend less sharply than a full turn: {slightCurve:F1}°/{leftCurve:F1}°");
            Require(leftCurve > 45f && rightCurve < -45f,
                $"Expected a large bend across the torso in both directions: {leftCurve:F1}°/{rightCurve:F1}°");
            report.measurements.Add($"Wolf torso curve during sharp turns: {leftCurve:F1}°/{rightCurve:F1}°");
            float headAngle = turnLeft.Angle(1), bodyAngle = turnLeft.Angle(leftFlank), tailAngle = turnLeft.Angle(7);
            Require(Mathf.Abs(tailAngle) > 26f && Mathf.Abs(tailAngle) > Mathf.Abs(bodyAngle) + 4f
                && Mathf.Abs(bodyAngle) > Mathf.Abs(headAngle) + 3f
                && tailAngle * turnRight.Angle(7) < 0,
                "Left and right turns did not lead with the head and follow with the tail");
            Vector2 leftPivot = Pivot(leftFlank), rightPivot = Pivot(rightFlank);
            float restingSpread = Vector2.Distance(leftPivot, rightPivot);
            foreach (StrokePose turningPose in new[] { turnLeft, turnRight })
                Require(Vector2.Distance(turningPose.TransformStroke(leftFlank, leftPivot), turningPose.TransformStroke(rightFlank, rightPivot)) > restingSpread * 1.15f,
                    "The Wolf flank strokes did not spread apart during a sharp turn");
            CheckTurnCompression(turnLeft, leftFlank, rightFlank);
            CheckTurnCompression(turnRight, rightFlank, leftFlank);
            Require(shallowCompression < -.001f && shallowCompression > turnLeft.Stretch(leftFlank),
                "A shallow turn should shorten its inside flank less than a sharp turn");
            report.measurements.Add($"Wolf flank compression: shallow left={-shallowCompression:P2}, "
                + $"sharp left={-turnLeft.Stretch(leftFlank):P2}, sharp right={-turnRight.Stretch(rightFlank):P2}");
            for (int flips = 0; flips < 4; flips++)
            {
                body.flipX = (flips & 1) != 0;
                body.flipY = (flips & 2) != 0;
                f.Tick(0);
                var pose = new StrokePose(body);
                bool mirrored = body.flipX ^ body.flipY;
                CheckTurnCompression(pose, mirrored ? leftFlank : rightFlank, mirrored ? rightFlank : leftFlank);
                CheckStrokeBounds(body, pose);
            }
            body.flipX = body.flipY = false;
            f.Tick(0);
            Pixels turn = Capture(f.Scene, f.Visual, framing);
            RectInt visible = VisibleBounds(turn);
            float radius = visible.height * .3f;
            PlayerUiOrganicVisibility.SetClip(visible.center, radius, 3f);
            try
            {
                Pixels clipped = Capture(f.Scene, f.Visual, framing);
                long alpha = TotalAlpha(clipped);
                Require(alpha > 0 && alpha < TotalAlpha(turn) * .9f, "The Wolf did not fade at the player vision circle");
                for (int y = 0; y < clipped.Height; y++)
                for (int x = 0; x < clipped.Width; x++)
                    if (Vector2.Distance(new Vector2(x + .5f, y + .5f), visible.center) > radius + 5)
                        Require(clipped.Colors[y * clipped.Width + x].a <= 1, "A Wolf brushstroke leaked outside the player vision circle");
                WritePng(clipped, "wolf-stroke-ui-clip.png", report);
            }
            finally { PlayerUiOrganicVisibility.DisableClip(); }

            // After the motor settles into the new heading, the tail is still
            // catching up to the body, then all parts settle at the same heading.
            for (int i = 0; i < 15; i++) f.Tick(step);
            double bodyHeading = Field<double>(f.Turn, "followingHeading");
            double tailHeading = Field<double>(f.Turn, "wolfTailHeading");
            Require(tailHeading - bodyHeading > 4.0, "The Wolf tail caught up to the turn before the body finished");
            for (int i = 0; i < 105; i++) f.Tick(step);
            Require(new StrokePose(body).DistanceFromRest() < .001f, "The Wolf head-to-tail turn did not settle");

            var health = new AnimalHealth(agent.Config);
            Set(agent, "<Health>k__BackingField", health);
            health.Damage(float.MaxValue);
            f.Tick(step);
            var restored = new MaterialPropertyBlock();
            body.GetPropertyBlock(restored);
            Require(body.sprite == f.Sources[0].Sprite && body.sharedMaterial == f.Sources[0].Material
                && restored.GetFloat(StrokeEnabled) == 0f, "Death did not restore the static Wolf body");
            f.Sources[0].CheckSourceUnmodified();
        }

        private static void CheckTurnCompression(StrokePose pose, int insideFlank, int outsideFlank)
        {
            float inside = pose.Stretch(insideFlank), outside = pose.Stretch(outsideFlank);
            Require(inside <= -.10f && inside >= -.14f && outside >= .02f && outside <= .04f,
                $"A sharp turn should shorten the inside flank and elongate the outside: {inside:P2}/{outside:P2}");
        }

        private static void ValidateRelaxedStrokes(Fixture f, SpriteRenderer body, WolfStrokeRig rig, Report report)
        {
            // Measured visible-ink travel in the approved eight-second idle, in aspect-corrected art pixels.
            float[] expected = { 9.96f, 9.18f, 4.95f, 6.98f, 12.64f, 5.42f, 27.53f };
            Vector2[] outward = { new(-.82f, -.57f), new(.82f, -.57f), new(.99f, .13f),
                Vector2.left, Vector2.right, new(-.43f, .90f), new(.36f, .93f) };
            var minimum = new Vector2[expected.Length];
            var maximum = new Vector2[expected.Length];
            using var rigData = new SerializedObject(rig);
            var serializedMass = rigData.FindProperty("ribbonMass");
            const int rows = WolfStrokeRig.RibbonSections + 1;
            Require(serializedMass.arraySize == expected.Length * rows, "Incomplete visible-ink weights");
            var masses = new Vector3[serializedMass.arraySize];
            for (int i = 0; i < masses.Length; i++) masses[i] = serializedMass.GetArrayElementAtIndex(i).vector3Value;
            float aspect = Mathf.Abs(body.transform.localScale.x / body.transform.localScale.y);
            Vector2 artPixels = new Vector2(aspect, -1f) * rig.Source.pixelsPerUnit;
            f.Turn.ResetDeformation();
            for (int frame = 0; frame < 400; frame++)
            {
                if (frame > 0) f.Tick(.02f);
                var pose = new StrokePose(body);
                for (int ink = 0; ink < expected.Length; ink++)
                {
                    int first = (ink + 3) * rows;
                    Vector2 center = Vector2.zero;
                    for (int i = 0; i < rows; i++)
                    {
                        Vector4 row = pose.Pounce[first + i];
                        Vector3 mass = masses[ink * rows + i];
                        center += new Vector2(row.x, row.y) * mass.x + new Vector2(row.z, row.w) * mass.y;
                    }
                    float radial = Vector2.Dot(Vector2.Scale(center, artPixels), outward[ink].normalized);
                    Vector2 span = pose.Ink(ink + 3, .5f, 1f) - pose.Ink(ink + 3, .5f, 0f);
                    Vector2 sample = new Vector2(radial, Vector2.Scale(span, artPixels).magnitude);
                    minimum[ink] = frame == 0 ? sample : Vector2.Min(minimum[ink], sample);
                    maximum[ink] = frame == 0 ? sample : Vector2.Max(maximum[ink], sample);
                }
                if (frame % 50 == 0) CheckStrokeBounds(body, pose, requireUnfolded: true);
            }
            for (int ink = 0; ink < expected.Length; ink++)
            {
                Vector2 span = maximum[ink] - minimum[ink];
                Require(Mathf.Abs(span.x - expected[ink]) < .30f && span.y > 1.5f,
                    $"Idle {rig.Strokes[ink].Name}: travel {span.x:F2}px, length change {span.y:F2}px");
            }
            var held = new StrokePose(body);
            f.Tick(0f);
            Require(held.Difference(new StrokePose(body)) < .00001f, "Pausing advanced relaxed strokes or tail");
            report.measurements.Add("Seven independent idle strokes match the approved outward travel and all visibly stretch.");
        }

        private static void ValidatePounce(Fixture f, SpriteRenderer body, Report report)
        {
            StrokePose At(float t, float finePhase)
            {
                Set(f.Turn, "gallopPhase", t / .76f);
                Set(f.Turn, "gaitPhase", finePhase);
                Invoke(f.Turn, "ApplyToBody");
                return new StrokePose(body);
            }
            // Sample the ink itself in local units (100 original pixels per unit).
            Vector2 Fore(StrokePose p, bool right, bool root = false) => right
                ? p.Ink(7, .5f, (root ? 83.5f : 1.5f) / 85f)
                : p.Ink(6, .5f, (root ? 55.5f : 1.5f) / 57f);
            // Follow the actual pelvis on the torso; the crossing tail stroke now swings independently.
            Vector2 Hip(StrokePose p) => p.Ink(0, 36.5f / 82f, 191.5f / 193f);
            var start = At(0f, 0f);
            var leftArc = At(.13f, .2f);
            var rightArc = At(.142f, .2f);
            var plant = At(.30f, 0f);
            double time = Field<double>(f.Turn, "wolfMotionTime"), swish = Field<double>(f.Turn, "wolfSwishPhase");
            StrokePose AtContact(float t, float finePhase)
            {
                double elapsed = (t - .30f) / (.76f * 2.1f);
                Set(f.Turn, "wolfMotionTime", time + elapsed);
                Set(f.Turn, "wolfSwishPhase", swish + elapsed * 1.05d);
                return At(t, finePhase);
            }
            var midway = AtContact(.39f, .47f);
            var release = AtContact(.48f, .93f);
            for (int side = 0; side < 2; side++)
            {
                bool right = side != 0;
                foreach (bool root in new[] { false, true })
                    Require(Vector2.Distance(Fore(plant, right, root), Fore(midway, right, root)) < .0001f
                        && Vector2.Distance(Fore(plant, right, root), Fore(release, right, root)) < .0001f,
                        "The foreleg drifted during planted contact");
                float sign = right ? 1f : -1f;
                Vector2 tip = Fore(plant, right), initial = Fore(start, right);
                float arc = sign * (Fore(right ? rightArc : leftArc, right).x - initial.x);
                float landing = sign * (tip.x - initial.x);
                float advance = (tip.y - Hip(plant).y) - (initial.y - Hip(start).y);
                float length = (tip.y - Fore(plant, right, true).y) / (initial.y - Fore(start, right, true).y);
                Require(Mathf.Abs(arc - (right ? .216f : .198f)) < .004f && Mathf.Abs(landing - .0288f) < .004f,
                    $"Wolf foreleg {side} missed its outward sweep or inward landing: {arc:F3}/{landing:F3}");
                Require(Mathf.Abs(advance - .672f) < .004f && Mathf.Abs(length - (right ? 1.38f : 1.40f)) < .006f,
                    $"Wolf foreleg {side} missed its planted reach/stretch: {advance:F3}/{length:F3}");
            }
            var caught = At(.624f, .15f);
            float closed = (Fore(plant, false) - Hip(plant)).y - (Fore(caught, false) - Hip(caught)).y;
            Require(Mathf.Abs(closed - .672f) < .006f, "The hips did not finish their catch within 0.09 real seconds");
            Set(f.Turn, "wolfMotionTime", time);
            Set(f.Turn, "wolfSwishPhase", swish);
            Require(At(.76f, .2f).Difference(At(0f, .2f)) < .0001f, "Wolf pose snapped across the stride seam");
            report.measurements.Add("Full run: 19.8/21.6 px outward, 67.2 px reach, 40/38% foreleg stretch, 0.113 s plant and 0.090 s hip catch.");
        }

        private sealed class StrokePose
        {
            private readonly Vector4[] rowsX;
            private readonly Vector4[] rowsY;
            public readonly Vector4[] Pounce;
            public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
            public readonly Vector4 Curve;

            public StrokePose(SpriteRenderer renderer)
            {
                renderer.GetPropertyBlock(Block);
                Require(Block.GetFloat(StrokeEnabled) > .5f, "Stroke deformation is inactive on the configured Wolf body");
                rowsX = Block.GetVectorArray(StrokeRowsX);
                rowsY = Block.GetVectorArray(StrokeRowsY);
                Curve = Block.GetVector(StrokeTurnCurve);
                if (Block.GetFloat(StrokeEnabled) > 1.5f)
                {
                    Pounce = Block.GetVectorArray("_PounceRows");
                    Require(Pounce?.Length == 170, "Missing posed wolf ribbons");
                }
                Require(rowsX?.Length == InfluenceCount && rowsY?.Length == InfluenceCount,
                    "The Wolf did not upload all eight affine influences");
            }

            public Vector2 Ink(int part, float x, float y)
            {
                float v = Mathf.Clamp01(y) * 16f;
                int a = Mathf.FloorToInt(v), b = Mathf.Min(a + 1, 16);
                Vector4 row = Vector4.Lerp(Pounce[17 * part + a], Pounce[17 * part + b], v - a);
                return new Vector2(Mathf.Lerp(row.x, row.z, x), Mathf.Lerp(row.y, row.w, x));
            }

            public float Stretch(int index) => rowsX[index].x * rowsY[index].y - rowsX[index].y * rowsY[index].x - 1f;
            public float Angle(int index) => Mathf.Atan2(rowsY[index].x, rowsX[index].x) * Mathf.Rad2Deg;

            public Vector2 TransformStroke(int index, Vector2 vertex)
            {
                var point = new Vector4(vertex.x, vertex.y, 1f, 0f);
                return new Vector2(Vector4.Dot(rowsX[index], point), Vector4.Dot(rowsY[index], point));
            }

            public float DistanceFromRest()
            {
                float largest = Mathf.Max(Mathf.Abs(Curve.z), Mathf.Abs(Curve.w));
                for (int i = 0; i < InfluenceCount; i++)
                    largest = Mathf.Max(largest, Vector4.Distance(rowsX[i], new Vector4(1, 0, 0, 0)),
                        Vector4.Distance(rowsY[i], new Vector4(0, 1, 0, 0)));
                return largest;
            }

            public float Difference(StrokePose other)
            {
                if ((Pounce == null) != (other.Pounce == null)) return float.PositiveInfinity;
                float largest = Mathf.Max(Mathf.Abs(Curve.z - other.Curve.z), Mathf.Abs(Curve.w - other.Curve.w));
                if (Pounce != null)
                    for (int i = 0; i < Pounce.Length; i++)
                        largest = Mathf.Max(largest, Vector4.Distance(Pounce[i], other.Pounce[i]));
                for (int i = 0; i < InfluenceCount; i++)
                    largest = Mathf.Max(largest, Vector4.Distance(rowsX[i], other.rowsX[i]), Vector4.Distance(rowsY[i], other.rowsY[i]));
                return largest;
            }

            public Vector2 Transform(Vector2 vertex, Color32 low, Color32 high)
            {
                Vector2 result = Vector2.zero;
                float sum = 0f;
                var point = new Vector4(vertex.x, vertex.y, 1, 0);
                for (int bone = 0; bone < InfluenceCount; bone++)
                {
                    float weight = Component(bone < 4 ? low : high, bone % 4);
                    result.x += weight * Vector4.Dot(rowsX[bone], point);
                    result.y += weight * Vector4.Dot(rowsY[bone], point);
                    sum += weight;
                }
                Vector2 deformed = sum > 0f ? result / sum : TransformStroke(0, vertex);
                float depth = Mathf.Clamp01((Curve.x - deformed.y) * Curve.y);
                deformed.x += depth * depth * Mathf.LerpUnclamped(Curve.z, Curve.w, depth);
                return deformed;
            }

            private static byte Component(Color32 color, int channel)
                => channel == 0 ? color.r : channel == 1 ? color.g : channel == 2 ? color.b : color.a;
        }

        private static void CheckStrokeBounds(SpriteRenderer renderer, StrokePose pose, bool requireUnfolded = false)
        {
            if (pose.Pounce != null)
            {
                Vector2[] uv = renderer.sprite.uv;
                var stripPoints = new Vector2[uv.Length];
                Bounds bounds = renderer.localBounds, worldBounds = renderer.bounds;
                bounds.Expand(.001f);
                worldBounds.Expand(.001f);
                for (int i = 0; i < uv.Length; i++)
                {
                    float column = uv[i].x * 10f;
                    int part = Mathf.FloorToInt(column);
                    Vector2 p = pose.Ink(part, column - part > .5f ? 1f : 0f, 1f - uv[i].y);
                    stripPoints[i] = p;
                    if (renderer.flipX) p.x = -p.x;
                    if (renderer.flipY) p.y = -p.y;
                    Require(bounds.Contains(p) && worldBounds.Contains(renderer.transform.TransformPoint(p)),
                        "A pounce vertex lies outside the rendering or photo bounds");
                }
                if (requireUnfolded)
                {
                    ushort[] indices = renderer.sprite.triangles;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                        int part = Mathf.FloorToInt(uv[a].x * 10f);
                        // The black shoulder joins bridge overlapping shapes and may change handedness.
                        if (part == 1 || part == 2) continue;
                        Require(Cross(stripPoints[b] - stripPoints[a], stripPoints[c] - stripPoints[a]) < 0f,
                            "A pouncing Wolf's torso or ink stroke folded during a sharp turn");
                    }
                }
                return;
            }
            var low = pose.Block.GetTexture(StrokeWeights0) as Texture2D;
            var high = pose.Block.GetTexture(StrokeWeights1) as Texture2D;
            const int width = StrokeColumns + 1, height = StrokeRows + 1;
            Require(low != null && high != null && low.width == width && high.width == width && low.height == height && high.height == height,
                "Missing baked Wolf weights matching the stroke grid");
            Color32[] weights0 = low.GetPixels32(), weights1 = high.GetPixels32();
            Vector4 rect = pose.Block.GetVector(StrokeRect);
            Bounds local = renderer.localBounds, world = renderer.bounds;
            local.Expand(.001f);
            world.Expand(.001f);
            Vector2[] vertices = renderer.sprite.vertices;
            Vector2[] deformedMesh = requireUnfolded ? new Vector2[vertices.Length] : null;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector2 vertex = vertices[i];
                int column = Mathf.RoundToInt(Mathf.Clamp01(vertex.x * rect.x + rect.z) * StrokeColumns);
                int row = Mathf.RoundToInt(Mathf.Clamp01(vertex.y * rect.y + rect.w) * StrokeRows);
                int index = row * width + column;
                Vector3 deformed = pose.Transform(vertex, weights0[index], weights1[index]);
                if (renderer.flipX) deformed.x = -deformed.x;
                if (renderer.flipY) deformed.y = -deformed.y;
                Require(local.Contains(deformed) && world.Contains(renderer.transform.TransformPoint(deformed)),
                    "A weighted stroke vertex lies outside the rendering and photo bounds");
                if (deformedMesh != null) deformedMesh[i] = deformed;
            }

            if (deformedMesh == null) return;
            ushort[] triangles = renderer.sprite.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                float sourceArea = Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                float deformedArea = Cross(deformedMesh[b] - deformedMesh[a], deformedMesh[c] - deformedMesh[a]);
                Require(sourceArea * deformedArea > 0f,
                    "A weighted stroke triangle folded or collapsed during deformation");
            }
        }

        private static void ExportAnimals(Report report)
        {
            RequireGraphics();
            foreach (string path in Prefabs)
            {
                using var f = new Fixture(path);
                ShowOnlyBodies(f);
                float framing = Framing(f);
                Pixels straight = null;
                foreach (int direction in new[] { 0, 1, -1 })
                {
                    f.Reset();
                    if (direction != 0)
                    {
                        if (path == WolfPath) f.Rotate(direction * 90);
                        else
                            for (int step = 1; step <= 6; step++) f.Rotate(direction * 15f * step);
                    }
                    string label = direction == 0 ? "straight" : direction > 0 ? "left" : "right";
                    string file = Path.GetFileNameWithoutExtension(path) + "-" + label + ".png";
                    Pixels pixels = Capture(f.Scene, f.Visual, framing);
                    Require(VisiblePixels(pixels) > 30, "Animal was invisible in GPU sample: " + file);
                    Require(!TouchesEdge(pixels), "Animal was clipped at the camera edge: " + file);
                    if (direction == 0) straight = pixels;
                    else Require(PixelDifference(straight, pixels) > (path == WolfPath ? .0008f : .002f), "Turn did not change rendered body pixels: " + file);
                    WritePng(pixels, file, report);
                }
            }
        }

        private static void ValidateGpuReference(Report report)
        {
            RequireGraphics();
            using var f = new Fixture(Prefabs[0], legacyBody: true);
            ShowOnlyBodies(f);
            SpriteRenderer body = f.Bodies[0];
            Texture2D texture = MakeGrid();
            Sprite grid = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 64);
            grid.name = "Turn validation grid";
            GameObject cpuObject = null;
            Mesh cpuMesh = null;
            try
            {
                body.sprite = grid;
                body.color = Color.white;
                body.transform.localScale = new Vector3(.08f, .12f, 1);
                body.transform.localRotation = Quaternion.Euler(0, 0, 13);
                f.Turn.HeadAnchor = new Vector2(0, .12f);
                f.Turn.TailAnchor = new Vector2(0, -.12f);
                f.Reset(); f.Rotate(90);
                Sprite runtime = body.sprite;
                var block = new MaterialPropertyBlock(); body.GetPropertyBlock(block);
                float framing = Framing(f);
                Pixels gpu = Capture(f.Scene, f.Visual, framing);
                WritePng(gpu, "grid-gpu-bend.png", report);
                Require(VisiblePixels(gpu) > 1000, "GPU reference fixture is too small to distinguish bend / clipping");

                // Independent CPU mesh preserves the runtime UVs and compares the shader's actual rendered result.
                Vector2[] vertices = runtime.vertices;
                var positions = new Vector3[vertices.Length];
                var colors = new Color[vertices.Length];
                for (int i = 0; i < vertices.Length; i++)
                {
                    positions[i] = Deform(vertices[i], block.GetMatrix(RendererToVisual), block.GetMatrix(VisualToRenderer), block.GetVector(HeadTail), block.GetFloat(Bend));
                    colors[i] = body.color;
                }
                ushort[] indices = runtime.triangles;
                var meshIndices = new int[indices.Length];
                for (int i = 0; i < indices.Length; i++) meshIndices[i] = indices[i];
                cpuMesh = new Mesh { name = "CPU turn reference", hideFlags = HideFlags.HideAndDontSave };
                cpuMesh.vertices = positions; cpuMesh.uv = runtime.uv; cpuMesh.colors = colors; cpuMesh.triangles = meshIndices; cpuMesh.RecalculateBounds();
                cpuObject = new GameObject("CPU deformed reference") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(cpuObject, f.Scene);
                cpuObject.transform.SetParent(body.transform, false);
                cpuObject.AddComponent<MeshFilter>().sharedMesh = cpuMesh;
                var cpuRenderer = cpuObject.AddComponent<MeshRenderer>();
                cpuRenderer.sharedMaterial = body.sharedMaterial;
                var cpuBlock = new MaterialPropertyBlock();
                cpuBlock.SetTexture("_MainTex", texture);
                cpuBlock.SetColor("_RendererColor", Color.white);
                cpuBlock.SetFloat(Bend, 0);
                cpuRenderer.SetPropertyBlock(cpuBlock);
                body.enabled = false;
                Pixels cpu = Capture(f.Scene, f.Visual, framing);
                WritePng(cpu, "grid-cpu-reference.png", report);
                float difference = PixelDifference(gpu, cpu);
                report.measurements.Add("CPU mesh / GPU shader mean byte difference: " + difference.ToString("F6"));
                Require(difference < .008f, "GPU bend disagreed with the CPU reference mesh: " + difference);

                cpuObject.SetActive(false); body.enabled = true;
                body.color = new Color(.8f, .9f, .7f, .35f);
                Pixels faded = Capture(f.Scene, f.Visual, framing);
                Require(TotalAlpha(faded) < TotalAlpha(gpu) * .7f && VisiblePixels(faded) > 20,
                    "Renderer alpha did not fade the turn material");
                WritePng(faded, "grid-alpha.png", report);
                body.color = Color.white;
                Pixels clipBaseline = Capture(f.Scene, f.Visual, framing);
                WritePng(clipBaseline, "grid-ui-clip-before.png", report);
                RectInt visibleBounds = VisibleBounds(clipBaseline);
                Vector2 clipCenter = visibleBounds.center;
                float clipRadius = Mathf.Max(4, Mathf.Max(visibleBounds.width, visibleBounds.height) * .18f);
                const float clipSoftness = 3f;
                PlayerUiOrganicVisibility.SetClip(clipCenter, clipRadius, clipSoftness);
                Pixels clipped = Capture(f.Scene, f.Visual, framing);
                WritePng(clipped, "grid-ui-clip.png", report);
                float alphaRatio = (float)TotalAlpha(clipped) / Mathf.Max(1, TotalAlpha(clipBaseline));
                report.measurements.Add("GPU grid framing=" + framing.ToString("F5") + ", baseline bounds=" + visibleBounds +
                    ", clip center=" + clipCenter + ", radius=" + clipRadius.ToString("F2") +
                    ", alpha ratio=" + alphaRatio.ToString("F5") +
                    ", visible before/after=" + VisiblePixels(clipBaseline) + "/" + VisiblePixels(clipped) +
                    ", globals after render: enabled=" + Shader.GetGlobalFloat("_PlayerUiClipEnabled") +
                    ", center=" + Shader.GetGlobalVector("_PlayerUiClipCenterPixels") +
                    ", radius=" + Shader.GetGlobalFloat("_PlayerUiClipRadiusPixels"));
                Require(VisiblePixels(clipped) > 100 && alphaRatio > .05f && alphaRatio < .5f,
                    "Player UI circle should preserve a visible center and mask at least half of fixture alpha; alpha ratio=" + alphaRatio);
                for (int y = 0; y < clipped.Height; y++)
                for (int x = 0; x < clipped.Width; x++)
                    if (Vector2.Distance(new Vector2(x + .5f, y + .5f), clipCenter) > clipRadius + clipSoftness + 2)
                        Require(clipped.Colors[y * clipped.Width + x].a <= 1, "Deformed pixels leaked outside the player UI circle");
                PlayerUiOrganicVisibility.DisableClip();
            }
            finally
            {
                PlayerUiOrganicVisibility.DisableClip();
                if (cpuObject != null) Object.DestroyImmediate(cpuObject);
                if (cpuMesh != null) Object.DestroyImmediate(cpuMesh);
                f.Stop();
                Object.DestroyImmediate(grid); Object.DestroyImmediate(texture);
            }
        }

        private static Vector3 Deform(Vector3 point, Matrix4x4 toVisual, Matrix4x4 fromVisual, Vector4 anchors, float bend)
        {
            if (Mathf.Abs(bend) < .000001f) return point;
            Vector3 visual = toVisual.MultiplyPoint3x4(point);
            Vector2 head = new Vector2(anchors.x, anchors.y), tail = new Vector2(anchors.z, anchors.w);
            Vector2 axis = head - tail;
            float length = Mathf.Max(axis.magnitude, .0001f);
            float t = Mathf.Clamp01(Vector2.Dot(head - (Vector2)visual, axis / length) / length);
            float angle = bend * t * t * (3 - 2 * t);
            Vector2 offset = (Vector2)visual - head;
            float sine = Mathf.Sin(angle), cosine = Mathf.Cos(angle);
            Vector2 rotated = head + new Vector2(cosine * offset.x - sine * offset.y, sine * offset.x + cosine * offset.y);
            Vector3 local = fromVisual.MultiplyPoint3x4(new Vector3(rotated.x, rotated.y, visual.z));
            return new Vector3(local.x, local.y, point.z);
        }

        private static void ValidateShader()
        {
            foreach (string name in new[] { ShaderName, StrokeShaderName })
            {
                Shader shader = Shader.Find(name);
                Require(shader != null && shader.isSupported, "Animal shader is missing or unsupported: " + name);
                foreach (var message in ShaderUtil.GetShaderMessages(shader))
                    Require(message.severity.ToString() != "Error", message.message);
            }
        }

        private static void ValidateExistingAnimalRegressions()
        {
            AnimalGame.Editor.AnimalAIRegressionChecks.Run();
            AnimalGame.Editor.AnimalSpeciesRegressionChecks.Run();
        }

        private static void ShowOnlyBodies(Fixture f)
        {
            var selected = new HashSet<SpriteRenderer>(f.Bodies);
            foreach (SpriteRenderer renderer in f.Root.GetComponentsInChildren<SpriteRenderer>(true))
                renderer.enabled = selected.Contains(renderer);
            foreach (SpriteRenderer body in f.Bodies) { body.gameObject.SetActive(true); body.color = Color.white; }
        }

        private static float Framing(Fixture f)
        {
            float radius = 0;
            foreach (SpriteRenderer body in f.Bodies)
            {
                if (!body.enabled || !body.gameObject.activeInHierarchy) continue;
                Bounds bounds = body.sprite.bounds;
                foreach (int x in new[] { -1, 1 })
                foreach (int y in new[] { -1, 1 })
                {
                    Vector3 point = bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, 0));
                    radius = Mathf.Max(radius, (body.transform.TransformPoint(point) - f.Visual.position).magnitude);
                }
            }
            return Mathf.Max(.001f, radius * 1.5f);
        }

        private static Pixels Capture(Scene scene, Transform visual, float halfHeight)
        {
            const int size = 384;
            GameObject cameraObject = new GameObject("Animal turn validation camera") { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var output = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                { hideFlags = HideFlags.HideAndDontSave, antiAliasing = 1 };
            RenderTexture previous = RenderTexture.active;
            var readable = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.scene = scene;
                camera.enabled = false;
                camera.orthographic = true; camera.orthographicSize = halfHeight;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.clear;
                camera.nearClipPlane = .01f; camera.farClipPlane = 100;
                camera.transform.rotation = visual.rotation;
                camera.transform.position = visual.position - camera.transform.forward * 10;
                camera.targetTexture = output;
                output.Create(); camera.Render();
                RenderTexture.active = output;
                readable.ReadPixels(new Rect(0, 0, size, size), 0, 0, false); readable.Apply(false, false);
                return new Pixels { Width = size, Height = size, Colors = readable.GetPixels32() };
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(readable); Object.DestroyImmediate(cameraObject);
                output.Release(); Object.DestroyImmediate(output);
            }
        }

        private static Texture2D MakeGrid()
        {
            const int width = 64, height = 128;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false)
                { name = "Animal turn colored grid", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var colors = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                colors[y * width + x] = x < 2 || x >= width - 2 || y < 2 || y >= height - 2
                    ? new Color32(0, 0, 0, 0)
                    : (x % 8 == 0 || y % 8 == 0 ? new Color32(245, 245, 245, 255)
                    : new Color32((byte)(30 + x * 3), (byte)(30 + y), (byte)((x / 8 + y / 8) % 2 == 0 ? 60 : 210), 255));
            texture.SetPixels32(colors); texture.Apply(false, false); return texture;
        }

        private static void WritePng(Pixels pixels, string file, Report report)
        {
            var texture = new Texture2D(pixels.Width, pixels.Height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(pixels.Colors); texture.Apply();
                File.WriteAllBytes(Path.Combine(OutputDirectory, file), texture.EncodeToPNG());
                report.samples.Add(file);
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static void WriteGallery(Report report)
        {
            var html = new StringBuilder("<!doctype html><meta charset='utf-8'><title>Animal turn deformation validation</title><style>body{font:15px system-ui;background:#17212b;color:#eee;margin:2rem}main{display:flex;flex-wrap:wrap;gap:1rem}figure{margin:0;width:28rem}img{width:100%;background:repeating-conic-gradient(#39434c 0% 25%,#29333c 0% 50%) 0 0/24px 24px}figcaption{padding:.4rem;overflow-wrap:anywhere}</style>");
            html.Append("<h1>Animal turn deformation: ").Append(report.passed ? "PASS" : "FAIL").Append("</h1><p>Full results: report.json</p><main>");
            foreach (string file in report.samples)
                html.Append("<figure><img src='").Append(file).Append("'><figcaption>").Append(file).Append("</figcaption></figure>");
            html.Append("</main>"); File.WriteAllText(Path.Combine(OutputDirectory, "index.html"), html.ToString());
        }

        private static long TotalAlpha(Pixels pixels)
        {
            long total = 0; foreach (Color32 color in pixels.Colors) total += color.a; return total;
        }
        private static int VisiblePixels(Pixels pixels)
        {
            int count = 0; foreach (Color32 color in pixels.Colors) if (color.a > 5) count++; return count;
        }
        private static RectInt VisibleBounds(Pixels pixels)
        {
            int left = pixels.Width, right = -1, bottom = pixels.Height, top = -1;
            for (int y = 0; y < pixels.Height; y++)
            for (int x = 0; x < pixels.Width; x++)
                if (pixels.Colors[y * pixels.Width + x].a > 5)
                { left = Math.Min(left, x); right = Math.Max(right, x); bottom = Math.Min(bottom, y); top = Math.Max(top, y); }
            Require(right >= left && top >= bottom, "GPU reference image has no visible alpha bounds");
            return new RectInt(left, bottom, right - left + 1, top - bottom + 1);
        }
        private static bool TouchesEdge(Pixels pixels)
        {
            for (int i = 0; i < pixels.Width; i++)
                if (pixels.Colors[i].a > 1 || pixels.Colors[(pixels.Height - 1) * pixels.Width + i].a > 1) return true;
            for (int i = 0; i < pixels.Height; i++)
                if (pixels.Colors[i * pixels.Width].a > 1 || pixels.Colors[i * pixels.Width + pixels.Width - 1].a > 1) return true;
            return false;
        }
        private static float PixelDifference(Pixels first, Pixels second)
        {
            Require(first.Width == second.Width && first.Height == second.Height, "GPU image dimensions differ");
            long total = 0;
            for (int i = 0; i < first.Colors.Length; i++)
            {
                Color32 a = first.Colors[i], b = second.Colors[i];
                total += Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) + Math.Abs(a.a - b.a);
            }
            return total / (first.Colors.Length * 4f * 255f);
        }
        private static void RequireGraphics() => Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "GPU checks require a graphics device; omit -nographics");
        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        private static T Field<T>(object owner, string name)
        {
            FieldInfo field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Require(field != null, "Missing integration field: " + name); return (T)field.GetValue(owner);
        }
        private static void Set(object owner, string name, object value)
        {
            FieldInfo field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Require(field != null, "Missing integration field: " + name); field.SetValue(owner, value);
        }
        private static void Invoke(object owner, string name, params object[] args)
        {
            MethodInfo method = owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Require(method != null, "Missing integration method: " + name);
            try { method.Invoke(owner, args); }
            catch (TargetInvocationException exception) { throw exception.InnerException ?? exception; }
        }
        private static void Equal<T>(T[] first, T[] second, string message)
        {
            Require(first.Length == second.Length, message);
            for (int i = 0; i < first.Length; i++) Require(EqualityComparer<T>.Default.Equals(first[i], second[i]), message);
        }
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
