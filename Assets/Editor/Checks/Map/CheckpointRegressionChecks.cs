using System;
using System.IO;
using System.Reflection;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World;
using AnimalGame.World.Checkpoints;
using AnimalGame.World.Map;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AnimalGame.Editor
{
    public static class CheckpointRegressionChecks
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static void Require(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); }
        private static void Call(object target, string method) => target.GetType().GetMethod(method, Private).Invoke(target, null);

        public static void RunBatch()
        {
            CheckPins();
            CheckLocalSync();
            CheckDiscovery();
            WorldMapRegressionChecks.Run();
            Debug.Log("CHECKPOINT_CHECKS_PASS: grouped station regions, independent contact discovery, saved station coverage, cached Voronoi fog, hidden seeds, player pins and GPU map rendering.");
        }

        public static void CheckLocalSync()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Environment/Checkpoint/Checkpoint.prefab");
            var previousManager = CheckpointManager.inst;
            var previousSave = SaveSystem.Current;
            var currentSave = typeof(SaveSystem).GetProperty(nameof(SaveSystem.Current));
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".bin");
            var scene = EditorSceneManager.NewPreviewScene();
            var source = new Texture2D(128, 128, TextureFormat.RGBA32, false, true);
            CheckpointManager manager = null;
            GameObject New(string name)
            {
                var go = new GameObject(name);
                SceneManager.MoveGameObjectToScene(go, scene);
                return go;
            }
            try
            {
                currentSave.SetValue(null, new GameSave());
                source.SetPixels(new Color[128 * 128]);
                source.Apply();
                var map = New("Local survey map").AddComponent<MapTestSceneController>();
                using var fixture = new TiledMapTestFixture(map, source, 100, 1);
                var root = New("Survey points");
                Checkpoint MakePoint(float x, string stationId, string pointId)
                {
                    var checkpoint = Object.Instantiate(prefab, root.transform).GetComponent<Checkpoint>();
                    checkpoint.transform.position = map.MapPositionToWorld(new Vector2(x, 50));
                    var settings = new SerializedObject(checkpoint);
                    settings.FindProperty("stationId").stringValue = stationId;
                    settings.FindProperty("mapPointId").stringValue = pointId;
                    settings.FindProperty("coverageRadiusMeters").floatValue = 21;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                    return checkpoint;
                }
                var first = MakePoint(25, "WX-04", "");
                var point = MakePoint(50, "", "SURVEY-01");
                var second = MakePoint(75, "WX-05", "");
                manager = root.AddComponent<CheckpointManager>();
                typeof(CheckpointManager).GetField("fogShader", Private).SetValue(manager, Shader.Find("Hidden/AnimalGame/Checkpoint Fog"));
                typeof(CheckpointManager).GetField("fogResolution", Private).SetValue(manager, 256);
                Call(manager, "Awake");

                Require(manager.TryGetStationRegion(map, "WX-04", new Vector2(25, 50), out var origin, out var bounds)
                    && Vector2.Distance(origin, new Vector2(25, 50)) < .01f && Mathf.Abs(bounds.xMin - 4f) < .01f
                    && Mathf.Abs(bounds.xMax - 37.5f) < .01f && Mathf.Abs(bounds.height - 42f) < .01f,
                    "A station did not frame its distance-limited local region.");
                var fog = manager.GetFog(map);
                Require(SaveSystem.SyncStation("WX-04") && first.Visited && !second.Visited && !point.Visited
                    && Sample(fog, .25f) < .01f && Sample(fog, .02f) > .99f && Sample(fog, .5f) > .99f,
                    "WX-04 revealed beyond its cap or synchronized another point.");
                Require(SaveSystem.SyncStation("WX-05") && second.Visited && Sample(fog, .75f) < .01f
                    && Sample(fog, .5f) > .99f && Sample(fog, .98f) > .99f,
                    "The two stations revealed more than their two local regions.");
                var tryContact = typeof(Checkpoint).GetMethod("TryVisitOnContact", Private);
                Require(!(bool)tryContact.Invoke(point, null) && !point.Visited, "A survey point synchronized on contact.");
                var syncPoint = typeof(SaveSystem).GetMethod("SyncMapPoint", BindingFlags.Static | BindingFlags.NonPublic);
                Require((bool)syncPoint.Invoke(null, new object[] { point.MapPointId }) && point.Visited
                    && Sample(fog, .5f) < .01f && Sample(fog, .375f) < .01f && Sample(fog, .98f) > .99f,
                    "Synchronizing a standalone point did not connect the nearby coverage or retain the distance cap.");
                Require(!(bool)syncPoint.Invoke(null, new object[] { point.MapPointId }), "A survey point synchronized twice.");

                SaveSystem.WriteTo(path, SaveSystem.Current);
                var restored = SaveSystem.ReadSave(path);
                Require(restored.syncedStationIds.Count == 2 && restored.syncedMapPointIds.Count == 1
                    && restored.syncedMapPointIds.Contains(point.MapPointId), "Survey progress did not round-trip independently of station progress.");
                byte[] oldSave = File.ReadAllBytes(path);
                // Version 27 ends after the station-signal records, before the new count and string.
                BitConverter.GetBytes(27).CopyTo(oldSave, sizeof(int));
                int mapPointBytes = sizeof(int) + 1 + point.MapPointId.Length;
                File.WriteAllBytes(path, oldSave[..^mapPointBytes]);
                restored = SaveSystem.ReadSave(path);
                Require(restored.syncedStationIds.Count == 2 && restored.syncedMapPointIds.Count == 0,
                    "An older save lost its tower progress or unlocked an independent point.");
                Debug.Log("LOCAL_SURVEY_CHECKS_PASS: two capped tower regions, independent survey progress and version 27 save compatibility.");
            }
            finally
            {
                if (manager != null) Call(manager, "OnDestroy");
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(source);
                CheckpointManager.inst = previousManager;
                currentSave.SetValue(null, previousSave);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        private static void CheckPins()
        {
            var state = new MapViewState();
            Vector2 screen = Vector2.one * 1000;
            state.Open(Vector2.one * 500, Vector2.one * 100, Vector2.one * 1000);
            state.Snap(screen, 14);
            Require(state.DisplayCursor == state.Cursor, "An empty map must leave the cursor free.");
            state.Submit();
            Require(state.Pins.Count == 1 && state.Pins[0] == state.Cursor, "A did not place a pin at the cursor.");
            state.Snap(screen, 14);
            Require(state.SelectedPin == 0, "A player pin did not snap.");
            state.Submit();
            Require(state.Pins.Count == 0, "Second A did not remove the pin.");
        }

        private static void CheckDiscovery()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Environment/Checkpoint/Checkpoint.prefab");
            Require(prefab != null && prefab.GetComponent<Checkpoint>() != null, "Checkpoint prefab is missing.");
            Require(prefab.GetComponent<Collider2D>() == null, "Checkpoint must not have a physics collider.");
            Require(prefab.GetComponent<WorldInteraction>().Kind == WorldInteractionKind.Checkpoint, "Checkpoint kind is not exclusive.");
            Require((InteractionPushPlan.Solids & WorldInteractionKind.Checkpoint) == 0, "Checkpoint blocks movement.");
            Shader fogShader = Shader.Find("Hidden/AnimalGame/Checkpoint Fog");
            Require(fogShader != null && !ShaderUtil.ShaderHasError(fogShader), "Fog shader failed compilation.");
            var previousPlayer = HeightMapPlayerSceneBootstrap.inst;
            var previousManager = CheckpointManager.inst;
            var previousSave = SaveSystem.Current;
            var currentSave = typeof(SaveSystem).GetProperty(nameof(SaveSystem.Current));
            string testSave = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".bin");
            float previousTime = Time.timeScale;
            var scene = EditorSceneManager.NewPreviewScene();
            GameObject New(string name)
            {
                var go = new GameObject(name);
                SceneManager.MoveGameObjectToScene(go, scene);
                return go;
            }
            var source = new Texture2D(128, 128, TextureFormat.RGBA32, false, true);
            CheckpointManager testManager = null;
            RenderTexture beforeSync = null;
            var pixels = new Color[128 * 128];
            for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
                pixels[y * 128 + x] = new Color(x / 127f, 0, 0, 1);
            source.SetPixels(pixels); source.Apply();
            try
            {
                currentSave.SetValue(null, new GameSave());
                var map = New("Map").AddComponent<MapTestSceneController>();
                using (var fixture = new TiledMapTestFixture(map, source, 100, 1, 140))
                {
                    var root = New("Checkpoint manager");
                    var tower = New("Independently placed station");
                    const string stationId = "regression-station";
                    const string otherStationId = "other-station";
                    Checkpoint StationSeed(string id, float x)
                    {
                        var seed = Object.Instantiate(prefab, tower.transform).GetComponent<Checkpoint>();
                        var serialized = new SerializedObject(seed);
                        serialized.FindProperty("stationId").stringValue = id;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                        seed.transform.position = map.MapPositionToWorld(new Vector2(x, 50));
                        return seed;
                    }
                    var extension = StationSeed(stationId, 55);
                    var a = StationSeed(stationId, 20);
                    var other = StationSeed(otherStationId, 96);
                    var group = new GameObject("Nested checkpoints"); group.transform.SetParent(root.transform, false);
                    var b = Object.Instantiate(prefab, group.transform).GetComponent<Checkpoint>();
                    b.transform.position = map.MapPositionToWorld(new Vector2(84, 50));
                    b.gameObject.SetActive(false);
                    var manager = root.AddComponent<CheckpointManager>();
                    testManager = manager;
                    typeof(CheckpointManager).GetField("fogShader", Private).SetValue(manager, fogShader);
                    typeof(CheckpointManager).GetField("fogResolution", Private).SetValue(manager, 256);
                    Call(manager, "Awake");
                    var bootstrap = New("Player bootstrap").AddComponent<HeightMapPlayerSceneBootstrap>();
                    var robot = New("Robot shape").AddComponent<RobotMover>();
                    robot.ColliderRadius = .75f;
                    bootstrap.robot = robot; bootstrap.robotObject = robot.gameObject; bootstrap.map = map;
                    HeightMapPlayerSceneBootstrap.inst = bootstrap;
                    Time.timeScale = 1;
                    RenderTexture fog = manager.GetFog(map);
                    Require(manager.Checkpoints.Count == 4 && manager.TryGetStationRegion(map, stationId, new Vector2(20, 50),
                        out var center, out var bounds) && Vector2.Distance(center, new Vector2(20, 50)) < .01f
                        && Mathf.Abs(bounds.xMax - 69.5f) < .01f && Mathf.Abs(bounds.width - 69.5f) < .01f,
                        "The station did not frame both cells up to the inactive neighbor or use its closest seed for the reveal.");
                    Require(manager.TryGetStationRegion(map, otherStationId, new Vector2(96, 50), out _, out var otherBounds)
                        && Mathf.Abs(otherBounds.xMin - 90f) < .01f && Mathf.Abs(otherBounds.xMax - 100f) < .01f,
                        "The neighboring station lost its separate region.");
                    Require(RenderTexture.active != fog, "Fog bake leaked the active render target.");
                    Require(Sample(fog, .1f) > .99f && Sample(fog, .9f) > .99f, "Initial map is not fully fogged.");
                    int initialRevision = manager.Revision;
                    Require(manager.GetFog(map) == fog && manager.Revision == initialRevision, "Fog regenerated without a checkpoint change.");
                    var camera = New("Map camera").AddComponent<Camera>();
                    camera.orthographic = true; camera.orthographicSize = 10;
                    camera.transform.position = map.MapPositionToWorld(new Vector2(50, 50)) + Vector3.back * 10;
                    bootstrap.mapCamera = camera;
                    var uiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Resources/UI/Map/WorldMapUI.prefab");
                    var uiGo = Object.Instantiate(uiPrefab); SceneManager.MoveGameObjectToScene(uiGo, scene);
                    var ui = uiGo.GetComponent<WorldMapUI>();
                    Call(ui, "OnEnable");
                    var tree = uiGo.GetComponent<UIDocument>().rootVisualElement;
                    // The preview scene has no UI event loop to resolve the hidden panel's initial layout.
                    tree.panel.Pick(Vector2.zero);
                    var revealSignal = typeof(WorldMapUI).GetMethod("RevealUnknownSignal", Private);
                    var signalPosition = typeof(WorldMapUI).GetField("unknownSignalWorldPosition", Private);
                    Require((bool)revealSignal.Invoke(ui, new object[] { stationId, (Vector2)a.transform.position }),
                        "An unsynced station did not accept a signal marker.");
                    ui.Open();
                    Require(ui.IsOpen, "Map did not open.");
                    Require(tree.Q("map-checkpoints") == null && tree.Q("pin-0") != null,
                        "Survey seeds must stay hidden while player pins remain available.");
                    var stylesheet = AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/Prefabs/Resources/UI/Map/Map.uss");
                    var elements = tree.Query<VisualElement>().ToList();
                    Require(stylesheet != null && elements.Exists(element => element.styleSheets.Contains(stylesheet)),
                        "The world map must load its runtime stylesheet.");
                    ui.Close();
                    robot.transform.position = a.transform.position;
                    var shape = robot.GetCollisionShape(map);
                    Require(WorldInteractionQuery.Query(shape, WorldInteractionKind.Checkpoint, map, scene), "Robot shape did not overlap checkpoint.");
                    Require(!WorldInteractionQuery.Query(shape, InteractionPushPlan.Solids, map, scene), "Checkpoint was included in solid collision queries.");
                    Call(manager, "LateUpdate");
                    Require(!a.Visited && !extension.Visited && !b.Visited && manager.Revision == initialRevision,
                        "Walking over a station-bound seed revealed map data.");
                    beforeSync = manager.CaptureFog(map);
                    Require(SaveSystem.SyncStation(stationId) && !File.Exists(testSave),
                        "Station sync must update progress without writing a save.");
                    SaveSystem.WriteTo(testSave, SaveSystem.Current);
                    var restored = SaveSystem.ReadSave(testSave);
                    Require(restored.syncedStationIds.Count == 1 && restored.syncedStationIds.Contains(stationId),
                        "The group must persist as one station sync.");
                    Call(ui, "ClearSyncedUnknownSignal");
                    Require(signalPosition.GetValue(ui) == null
                        && !(bool)revealSignal.Invoke(ui, new object[] { stationId, (Vector2)a.transform.position }),
                        "A synced location retained or recreated an unknown signal marker.");
                    Require((bool)revealSignal.Invoke(ui, new object[] { "other-station", (Vector2)b.transform.position }),
                        "Another location could not register its unknown signal after a sync.");
                    Call(ui, "ClearSyncedUnknownSignal");
                    Require(signalPosition.GetValue(ui) is Vector2 pending && pending == (Vector2)b.transform.position,
                        "Syncing a different location removed the pending signal.");
                    fog = manager.GetFog(map);
                    Require(a.Visited && extension.Visited && !b.Visited && !other.Visited
                        && Sample(fog, .1f) < .01f && Sample(fog, .375f) < .01f && Sample(fog, .55f) < .01f
                        && Sample(fog, .84f) > .99f && Sample(fog, .96f) > .99f,
                        "Sync did not reveal both bound cells continuously while preserving their neighbors' fog.");
                    Require(Sample(beforeSync, .1f) > .99f, "The reveal lost its independent pre-sync fog snapshot.");
                    int syncedRevision = manager.Revision;
                    Call(manager, "LateUpdate");
                    Require(manager.GetFog(map) == fog && manager.Revision == syncedRevision, "Repeated access rerendered fog.");
                    b.gameObject.SetActive(true);
                    robot.transform.position = b.transform.position;
                    Call(manager, "LateUpdate");
                    Require(b.Visited && Sample(fog, .84f) < .01f && Sample(fog, .96f) > .99f,
                        "Contact discovery did not preserve the neighboring station's fog.");
                    Require(!ShaderUtil.ShaderHasError(fogShader), "Fog shader failed during rendering.");
                }
            }
            finally
            {
                if (beforeSync != null) RenderTexture.ReleaseTemporary(beforeSync);
                // Awake was invoked manually in this edit-mode fixture; release its GPU ownership explicitly.
                if (testManager != null) Call(testManager, "OnDestroy");
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(source);
                Time.timeScale = previousTime;
                HeightMapPlayerSceneBootstrap.inst = previousPlayer;
                CheckpointManager.inst = previousManager;
                currentSave.SetValue(null, previousSave);
                if (File.Exists(testSave)) File.Delete(testSave);
            }
        }

        private static float Sample(RenderTexture texture, float u)
        {
            var previous = RenderTexture.active;
            var readback = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            try
            {
                RenderTexture.active = texture;
                readback.ReadPixels(new Rect((int)(texture.width * u), texture.height / 2, 1, 1), 0, 0);
                readback.Apply();
                return readback.GetPixel(0, 0).r;
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(readback); }
        }
    }
}
