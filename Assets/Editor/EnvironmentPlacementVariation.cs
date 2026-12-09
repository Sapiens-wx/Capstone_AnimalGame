using AnimalGame.Garbage;
using AnimalGame.MapTest;
using AnimalGame.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AnimalGame.Editor
{
    [InitializeOnLoad]
    internal static class EnvironmentPlacementVariation
    {
        internal const string LeavesGroup = "Canopy";
        internal const string TrunkGroup = "Solid Core";

        private static Transform[] objectsAfterUndo;

        static EnvironmentPlacementVariation()
        {
            Undo.undoRedoEvent += (in UndoRedoInfo info) =>
            {
                objectsAfterUndo = info.isRedo ? null : Object.FindObjectsByType<Transform>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
            };
            ObjectChangeEvents.changesPublished += OnChangesPublished;
        }

        private static void OnChangesPublished(ref ObjectChangeEventStream changes)
        {
            // Undoing a deletion restores authored transforms. A new placement can
            // share that event batch, so skip only objects already present after undo.
            var restored = objectsAfterUndo;
            objectsAfterUndo = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            for (int i = 0; i < changes.length; i++)
            {
                if (changes.GetEventType(i) != ObjectChangeKind.CreateGameObjectHierarchy)
                    continue;

                changes.GetCreateGameObjectHierarchyEvent(i, out var created);
                if (!created.scene.IsValid() || EditorSceneManager.IsPreviewScene(created.scene))
                    continue;

                var root = EditorUtility.InstanceIDToObject(created.instanceId) as GameObject;
                if (root == null || PrefabStageUtility.GetPrefabStage(root) != null)
                    continue;

                foreach (var instance in root.GetComponentsInChildren<Transform>(true))
                {
                    bool isTree = instance.TryGetComponent<TreeHabitat>(out _);
                    bool isBush = instance.TryGetComponent(out Vegetation vegetation)
                        && vegetation.vegetationKind == VegetationKind.Bush;
                    if (!isTree && !isBush && !instance.TryGetComponent<GarbageItem>(out _))
                        continue;
                    if (restored != null && System.Array.IndexOf(restored, instance) >= 0)
                        continue;

                    ApplyVariation(instance, isTree, isBush);
                }
            }
        }

        private static void ApplyVariation(Transform instance, bool isTree, bool isBush)
        {
            // Redo can restore a snapshot from before this callback. The instance ID
            // gives the placement the same samples when that happens.
            var random = new System.Random(instance.GetInstanceID());
            if (isTree)
            {
                RandomizeScale(instance.Find(LeavesGroup), random, 0.7f, 1.3f);
                RandomizeScale(instance.Find(TrunkGroup), random, 0.85f, 1.15f);
            }
            Vector3 rotation = instance.localEulerAngles;
            rotation.z = (float)(random.NextDouble() * 360f);
            instance.localEulerAngles = rotation;
            if (isBush)
                RandomizeScale(instance, random, 0.8f, 1.2f);
            else
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
            WorldInteraction.MarkHierarchySpatialDirty(instance);
        }

        private static void RandomizeScale(Transform target, System.Random random, float min, float max)
        {
            if (target == null)
                return;

            // Sample from the prefab so a duplicate gets its own absolute scale.
            var source = PrefabUtility.GetCorrespondingObjectFromSource(target);
            var baseScale = source != null ? source.localScale : Vector3.one;
            target.localScale = baseScale * Mathf.Lerp(min, max, (float)random.NextDouble());
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }
    }
}
