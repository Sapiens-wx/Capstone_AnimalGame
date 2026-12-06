using System;
using System.Collections.Generic;
using System.Linq;
using AnimalGame.Garbage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AnimalGame.Editor
{
    [InitializeOnLoad]
    internal static class GarbageIdentityEditor
    {
        static GarbageIdentityEditor()
        {
            ObjectChangeEvents.changesPublished += OnChanges;
            EditorSceneManager.sceneSaving += OnSceneSaving;
        }

        private static void OnChanges(ref ObjectChangeEventStream changes)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var createdItems = new HashSet<GarbageItem>();
            for (int i = 0; i < changes.length; i++)
            {
                if (changes.GetEventType(i) == ObjectChangeKind.CreateGameObjectHierarchy)
                {
                    changes.GetCreateGameObjectHierarchyEvent(i, out var created);
                    if (EditorUtility.InstanceIDToObject(created.instanceId) is GameObject root
                        && IsSceneObject(root))
                        createdItems.UnionWith(root.GetComponentsInChildren<GarbageItem>(true));
                }
                else if (changes.GetEventType(i) == ObjectChangeKind.ChangeGameObjectStructure)
                {
                    changes.GetChangeGameObjectStructureEvent(i, out var changed);
                    if (EditorUtility.InstanceIDToObject(changed.instanceId) is GameObject root
                        && IsSceneObject(root) && root.TryGetComponent(out GarbageItem item)
                        && string.IsNullOrEmpty(item.PersistentId))
                        createdItems.Add(item);
                }
            }
            if (createdItems.Count == 0) return;
            var sceneItems = UnityEngine.Object.FindObjectsByType<GarbageItem>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Where(item => IsSceneObject(item.gameObject));
            AssignCreatedIdentities(createdItems, sceneItems);
        }

        internal static void AssignCreatedIdentities(HashSet<GarbageItem> createdItems, IEnumerable<GarbageItem> sceneItems)
        {
            var reserved = new HashSet<string>(StringComparer.Ordinal);
            foreach (GarbageItem item in sceneItems)
                if (!createdItems.Contains(item))
                    reserved.Add(item.PersistentId);
            foreach (GarbageItem item in createdItems) EnsureIdentity(item, reserved);
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            if (EditorApplication.isPlaying || EditorSceneManager.IsPreviewScene(scene)) return;
            var reserved = new HashSet<string>(StringComparer.Ordinal);
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (GarbageItem item in root.GetComponentsInChildren<GarbageItem>(true))
                    EnsureIdentity(item, reserved);
        }

        private static bool IsSceneObject(GameObject root) => root.scene.IsValid()
            && !EditorSceneManager.IsPreviewScene(root.scene)
            && PrefabStageUtility.GetPrefabStage(root) == null;

        private static void EnsureIdentity(GarbageItem item, HashSet<string> reserved)
        {
            if (Guid.TryParseExact(item.PersistentId, "N", out _) && reserved.Add(item.PersistentId)) return;
            string id;
            do id = Guid.NewGuid().ToString("N");
            while (!reserved.Add(id));
            var serialized = new SerializedObject(item);
            serialized.FindProperty("persistentId").stringValue = id;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(item);
            EditorSceneManager.MarkSceneDirty(item.gameObject.scene);
        }
    }
}
