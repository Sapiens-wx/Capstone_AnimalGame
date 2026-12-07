using System;
using System.Collections.Generic;
using System.IO;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Tutorial;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AnimalGame.Garbage
{
    internal enum TutorialGarbageRole : byte { None, SmallTarget, LargeTarget, RequiredFragment }

    internal readonly struct SavedGarbage
    {
        internal readonly string Id;
        internal readonly RecyclableSize Size;
        internal readonly TutorialGarbageRole Role;
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;
        internal readonly Vector3 LocalScale;
        internal readonly Vector3 WorldScale;
        internal readonly bool Active;

        internal SavedGarbage(string id, RecyclableSize size, TutorialGarbageRole role,
            Vector3 position, Quaternion rotation, Vector3 localScale, Vector3 worldScale, bool active)
        {
            Id = id;
            Size = size;
            Role = role;
            Position = position;
            Rotation = rotation;
            LocalScale = localScale;
            WorldScale = worldScale;
            Active = active;
        }
    }

    internal sealed class GarbageSceneSnapshot
    {
        internal readonly List<SavedGarbage> Items = new();
        internal bool TutorialSmallRecycled;
        internal bool TutorialPileBroken;
        internal bool TutorialFragmentRecycled;
        internal RecyclingTutorialStep? TutorialStep;

        internal static IEnumerable<GarbageItem> InScene(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (GarbageItem item in root.GetComponentsInChildren<GarbageItem>(true))
                    if (!item.IsRemoved) yield return item;
        }

        internal static GarbageSceneSnapshot Capture(Scene scene)
        {
            var snapshot = new GarbageSceneSnapshot();
            foreach (GarbageItem item in InScene(scene))
            {
                item.EnsureIdentity();
                Transform transform = item.transform;
                snapshot.Items.Add(new SavedGarbage(item.PersistentId, item.Size, item.TutorialRole,
                    transform.position, transform.rotation, transform.localScale, transform.lossyScale,
                    item.gameObject.activeSelf));
            }
            return snapshot;
        }

        internal Dictionary<TutorialGarbageRole, GarbageItem> Apply(Scene scene, MapTestSceneController map, RobotMover robot)
        {
            var existing = new Dictionary<string, GarbageItem>(StringComparer.Ordinal);
            foreach (GarbageItem item in InScene(scene))
            {
                item.EnsureIdentity();
                existing.Add(item.PersistentId, item);
            }

            var prefabs = Resources.Load<GarbagePrefabs>("GarbagePrefabs");
            foreach (SavedGarbage saved in Items)
            {
                if (existing.ContainsKey(saved.Id)) continue;
                if (prefabs == null || prefabs.For(saved.Size) == null)
                    throw new InvalidDataException($"Missing prefab for {saved.Size} garbage.");
            }

            var teaching = new Dictionary<TutorialGarbageRole, GarbageItem>();
            GameObject staging = null;
            try
            {
                foreach (SavedGarbage saved in Items)
                {
                    bool reuse = existing.Remove(saved.Id, out GarbageItem item);
                    if (reuse)
                    {
                        item.gameObject.SetActive(false);
                    }
                    else
                    {
                        if (staging == null)
                        {
                            staging = new GameObject("Garbage Restore");
                            staging.SetActive(false);
                            SceneManager.MoveGameObjectToScene(staging, scene);
                        }
                        item = Object.Instantiate(prefabs.For(saved.Size), staging.transform).GetComponent<GarbageItem>();
                        item.SetSpawnedIdentity(saved.Id);
                        item.gameObject.SetActive(false);
                        item.transform.SetParent(null, false);
                    }
                    item.TutorialRole = saved.Role;
                    item.transform.SetPositionAndRotation(saved.Position, saved.Rotation);
                    item.transform.localScale = reuse ? saved.LocalScale : saved.WorldScale;
                    item.gameObject.SetActive(saved.Active);
                    if (item.TryGetComponent(out GarbageMotion motion)) motion.Initialize(map, robot);
                    WorldInteraction.MarkHierarchySpatialDirty(item.transform);
                    if (saved.Role != TutorialGarbageRole.None) teaching.Add(saved.Role, item);
                }
            }
            finally
            {
                if (staging != null) DestroyStaging(staging);
            }

            foreach (GarbageItem item in existing.Values) item.RemoveFromScene();
            return teaching;
        }

        private static void DestroyStaging(GameObject staging)
        {
            if (Application.isPlaying) Object.Destroy(staging);
            else Object.DestroyImmediate(staging);
        }
    }
}
