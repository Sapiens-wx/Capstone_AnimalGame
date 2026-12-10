using System.Collections.Generic;
using AnimalGame.MapTest;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AnimalGame.World
{
    [AddComponentMenu("Animal Game/World/Animal Indoor Area")]
    public sealed class AnimalIndoorArea : MonoBehaviour
    {
        [SerializeField, Tooltip("Closed room footprint in local XY. Keep this component on a root that stays active when floors change.")]
        private Vector2[] outline = System.Array.Empty<Vector2>();

        private static readonly HashSet<AnimalIndoorArea> active = new();
        private Rect localBounds;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActiveAreas() => active.Clear();

        private void OnEnable()
        {
            if (outline.Length < 3) return;
            Vector2 minimum = outline[0], maximum = outline[0];
            foreach (Vector2 vertex in outline)
            {
                minimum = Vector2.Min(minimum, vertex);
                maximum = Vector2.Max(maximum, vertex);
            }
            localBounds = Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y);
            active.Add(this);
        }

        private void OnDisable() => active.Remove(this);

        // Animal bodies and sweeps are measured in logical map meters.
        internal static bool Blocks(InteractionShape capsule, MapTestSceneController map, Scene scene)
        {
            if (active.Count == 0) return false;
            Vector2 scale = InteractionShape.WorldUnitsPerQueryUnit(map);
            Vector2 origin = map != null && map.HasGeneratedMap ? (Vector2)map.WorldBounds.min : Vector2.zero;
            Vector2 worldStart = origin + Vector2.Scale(capsule.A, scale);
            Vector2 worldEnd = origin + Vector2.Scale(capsule.B, scale);
            Vector2 radius = scale * capsule.Radius;

            foreach (AnimalIndoorArea area in active)
            {
                if (area.gameObject.scene == scene && area.NearLocalBounds(worldStart, worldEnd, radius)
                    && area.Overlaps(capsule, origin, scale)) return true;
            }
            return false;
        }

        private bool NearLocalBounds(Vector2 worldStart, Vector2 worldEnd, Vector2 worldRadius)
        {
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            Vector2 a = toLocal.MultiplyPoint3x4(worldStart);
            Vector2 b = toLocal.MultiplyPoint3x4(worldEnd);
            // Transform the world ellipse's two axes into the room's local AABB.
            float x = new Vector2(toLocal.m00 * worldRadius.x, toLocal.m01 * worldRadius.y).magnitude;
            float y = new Vector2(toLocal.m10 * worldRadius.x, toLocal.m11 * worldRadius.y).magnitude;
            return Mathf.Max(a.x, b.x) + x >= localBounds.xMin && Mathf.Min(a.x, b.x) - x <= localBounds.xMax
                && Mathf.Max(a.y, b.y) + y >= localBounds.yMin && Mathf.Min(a.y, b.y) - y <= localBounds.yMax;
        }

        private bool Overlaps(InteractionShape capsule, Vector2 origin, Vector2 scale)
        {
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            Vector2 toQuery = new(1f / scale.x, 1f / scale.y);
            Vector2 previous = Vertex(outline[^1]);
            float radiusSquared = capsule.Radius * capsule.Radius;
            bool startsInside = false;
            foreach (Vector2 local in outline)
            {
                Vector2 next = Vertex(local);
                if (WorldInteractionQuery.SegmentDistanceSquared(capsule.A, capsule.B, previous, next) <= radiusSquared)
                    return true;

                // The sweep can also start entirely inside a concave room without touching its walls.
                Vector2 start = capsule.A;
                if ((previous.y > start.y) != (next.y > start.y)
                    && start.x < previous.x + (start.y - previous.y) * (next.x - previous.x) / (next.y - previous.y))
                    startsInside = !startsInside;
                previous = next;
            }
            return startsInside;

            Vector2 Vertex(Vector2 local) => Vector2.Scale((Vector2)toWorld.MultiplyPoint3x4(local) - origin, toQuery);
        }
    }
}
