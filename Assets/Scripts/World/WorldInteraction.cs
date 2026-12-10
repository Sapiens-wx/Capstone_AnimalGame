using System.Collections.Generic;
using AnimalGame.Garbage;
using AnimalGame.MainUI.Inventory;
using AnimalGame.MapTest;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

namespace AnimalGame.World
{
    [System.Flags]
    public enum WorldInteractionKind
    {
        None = 0,
        Collision = 1 << 0,
        Grabbable = 1 << 1,
        BodyCollision = 1 << 2, // Blocks bodies but not the mechanical arm.
        Pushable = 1 << 3,       // Add to Collision or BodyCollision on the same component.
        Climbable = 1 << 4,
        Actor = 1 << 5, // Bodies: flight ignores props while retaining actor separation.
        Checkpoint = 1 << 6, // Non-blocking arrival regions.
        Vegetation = 1 << 7,
        SightBlocking = 1 << 8,
        VegetationDeformation = 1 << 9,
        TerrainScanBlocker = 1 << 10, // Shows this authored footprint as impassable in terrain scans.
        SampleCase = 1 << 11
    }
    public enum SightBlockingMode { MatchTraversal, AlwaysBlock }
    public enum RecyclableSize { Small, Medium, Big }
    public enum WorldInteractionColliderShape { Box, Circle, Capsule }
    public enum ColliderType { Sprite, Collider2D, Custom }

    // Multiple components are intentional: a prop can have separate solid and grab bounds.
    [ExecuteAlways]
    public class WorldInteraction : MonoBehaviour
    {
        private static readonly HashSet<WorldInteraction> active = new();
        public static IEnumerable<WorldInteraction> Active => active;
        private static readonly List<WorldInteraction> hierarchyItems = new();
        private static readonly List<WorldInteraction> rootItems = new();
        private static readonly List<WorldInteraction> ownerItems = new();
        // SPATIAL INDEX: kind, sightBlockingMode, colliderType, shape, box, sprite, colliderCenter, colliderRadius, colliderLength and localSize affect the cache. Use the
        // public setters at runtime; direct/serialized writes require MarkSpatialDirty().
        [SerializeField] private WorldInteractionKind kind = WorldInteractionKind.Collision;
        [SerializeField] private SightBlockingMode sightBlockingMode;
        public SightBlockingMode SightBlockingMode
        {
            get => sightBlockingMode;
            set { sightBlockingMode = value; MarkSpatialDirty(); }
        }
        // Changes to the referenced collider/renderer (including their transforms,
        // sprite assets, draw mode, size, or bounds) require notifying every dependent
        // WorldInteraction, even when the source lives outside this object's hierarchy.
        [SerializeField] private BoxCollider2D box;
        [SerializeField] private SpriteRenderer sprite;
        [SerializeField] private ColliderType colliderType = ColliderType.Sprite;
        [SerializeField] private WorldInteractionColliderShape colliderShape = WorldInteractionColliderShape.Box;
        [FormerlySerializedAs("localCenter")]
        [SerializeField] private Vector2 colliderCenter;
        [Tooltip("Custom circle/capsule radius in this Transform's local units. Uses the largest XY scale in query coordinates.")]
        [SerializeField, Min(0f)] private float colliderRadius = .5f;
        [Tooltip("Total capsule length along local Y, including round caps. Minimum effective length is the diameter.")]
        [SerializeField, Min(0f)] private float colliderLength = 2f;
        [SerializeField] private Vector2 localSize = Vector2.one;
        [Tooltip("Circular climbable radius in local units. Uses the largest XY scale in map coordinates; remains circular.")]
        [SerializeField, Min(0.001f)] private float climbableRadius = 1f;
        [Tooltip("Virtual slope strength. 1 is the code-defined maximum safe climbing experience.")]
        [SerializeField, Range(0f, 1f)] private float slopeStrength01 = 0.5f;
        [Tooltip("Flat top radius divided by the outer radius. Endpoints are excluded.")]
        [SerializeField, Range(0.001f, 0.999f)] private float topRadiusRatio01 = 0.5f;
        [Tooltip("Retained movement speed. Whole Area applies this throughout contact; otherwise only entry is resisted. 1 disables resistance.")]
        [SerializeField, Range(0.05f, 1f)] private float climbableEntrySpeedMultiplier = 1f;
        [Tooltip("Keep resistance active on the flat top and until completely outside this prop.")]
        [SerializeField] private bool climbableAffectsWholeArea;
        [Tooltip("Use the robot's body circle for contact, rather than only its centre.")]
        [SerializeField] private bool climbableUseBodyOverlap;
        [Tooltip("Maximum seconds to establish the entry speed cap. Short inbound bands finish the blend sooner.")]
        [SerializeField, Min(0.001f)] private float climbableEntryBlendDuration = 0.08f;
        [Tooltip("Scales this prop's virtual landing and automatic climbing camera feedback.")]
        [SerializeField, Range(0f, 1f)] private float climbableCameraMultiplier = 1f;
        [Tooltip("Scales this prop's virtual landing controller pulse.")]
        [SerializeField, Range(0f, 1f)] private float climbableRumbleMultiplier = 1f;
        [Tooltip("Duration relative to the normal virtual landing pulse.")]
        [SerializeField, Range(0.05f, 1f)] private float climbableLandingDurationMultiplier = 1f;
        public float ClimbableRadius { get => Mathf.Max(0.001f, climbableRadius); set { climbableRadius = Mathf.Max(0.001f, value); MarkSpatialDirty(); } }
        public float SlopeStrength01 { get => Mathf.Clamp01(slopeStrength01); set => slopeStrength01 = Mathf.Clamp01(value); }
        public float TopRadiusRatio01 { get => Mathf.Clamp(topRadiusRatio01, 0.001f, 0.999f); set => topRadiusRatio01 = Mathf.Clamp(value, 0.001f, 0.999f); }
        public float ClimbableEntrySpeedMultiplier { get => Mathf.Clamp(climbableEntrySpeedMultiplier, 0.05f, 1f); set => climbableEntrySpeedMultiplier = Mathf.Clamp(value, 0.05f, 1f); }
        public bool ClimbableAffectsWholeArea { get => climbableAffectsWholeArea; set => climbableAffectsWholeArea = value; }
        public bool ClimbableUseBodyOverlap { get => climbableUseBodyOverlap; set => climbableUseBodyOverlap = value; }
        public float ClimbableEntryBlendDuration { get => Mathf.Max(0.001f, climbableEntryBlendDuration); set => climbableEntryBlendDuration = Mathf.Max(0.001f, value); }
        public float ClimbableCameraMultiplier { get => Mathf.Clamp01(climbableCameraMultiplier); set => climbableCameraMultiplier = Mathf.Clamp01(value); }
        public float ClimbableRumbleMultiplier { get => Mathf.Clamp01(climbableRumbleMultiplier); set => climbableRumbleMultiplier = Mathf.Clamp01(value); }
        public float ClimbableLandingDurationMultiplier { get => Mathf.Clamp(climbableLandingDurationMultiplier, 0.05f, 1f); set => climbableLandingDurationMultiplier = Mathf.Clamp(value, 0.05f, 1f); }
        [SerializeField, Range(1, 2)] private int requiredHands = 1;
        [SerializeField] private bool recyclable = true;
        [SerializeField] private RecyclableSize size;
        [Tooltip("Robot target-speed multiplier while pushing this object. 1 means no speed loss; 0 stops driven movement.")]
        [SerializeField, Range(0f, 1f)] private float pushSpeedMultiplier = .6f;
        [Tooltip("Speed loss while this object is held; independent of body pushing.")]
        [SerializeField, Range(0f, 1f)] private float grabResistance;
        [Tooltip("Optional movable ancestor for split grab/solid components. Otherwise the nearest grabbable ancestor, or this Transform, moves as one prop. Never assign a scene/container root.")]
        [SerializeField] private Transform motionRoot;
        public Transform MotionRoot
        {
            get
            {
                if (motionRoot != null && transform.IsChildOf(motionRoot)) return motionRoot;
                for (Transform parent = transform.parent; parent != null; parent = parent.parent)
                {
                    parent.GetComponents(rootItems);
                    foreach (WorldInteraction interaction in rootItems)
                        if ((interaction.Kind & WorldInteractionKind.Grabbable) != 0)
                            return interaction.motionRoot != null && parent.IsChildOf(interaction.motionRoot)
                                ? interaction.motionRoot : parent;
                }
                return transform;
            }
        }
        private System.Action onGrabbed;
        private System.Action onReleased;
        private System.Action onRecycled;
        /// <summary>Observes the successful native recycling path; disabling or dropping an object never raises this event.</summary>
        public event System.Action Recycled { add => onRecycled += value; remove => onRecycled -= value; }
        // Keep the configured flag serialized; expose only effective query flags to the index.
        public virtual WorldInteractionKind Kind => sightBlockingMode == SightBlockingMode.MatchTraversal
            && (kind & (WorldInteractionKind.Collision | WorldInteractionKind.BodyCollision)) == 0
                ? kind & ~WorldInteractionKind.SightBlocking : kind;
        // Elevated floors are only visible to queries scoped to that floor.
        public bool RequiresQueryScope { get; set; }
        internal bool IsInQueryScope(Transform scope) =>
            scope == null ? !RequiresQueryScope : transform.IsChildOf(scope);
        public void SetKind(WorldInteractionKind value) { kind = value; MarkSpatialDirty(); }
        public BoxCollider2D BoxSource { get => box; set { box = value; MarkSpatialDirty(); } }
        public SpriteRenderer SpriteSource { get => sprite; set { sprite = value; MarkSpatialDirty(); } }
        public ColliderType ColliderType { get => colliderType; set { colliderType = value; MarkSpatialDirty(); } }
        public WorldInteractionColliderShape ColliderShape { get => colliderShape; set { colliderShape = value; MarkSpatialDirty(); } }
        public Vector2 ColliderCenter { get => colliderCenter; set { colliderCenter = value; MarkSpatialDirty(); } }
        public float ColliderRadius { get => Mathf.Max(0f, colliderRadius); set { colliderRadius = Mathf.Max(0f, value); MarkSpatialDirty(); } }
        public Vector2 LocalSize { get => localSize; set { localSize = value; MarkSpatialDirty(); } }
        public float ColliderLength { get => Mathf.Max(0f, colliderLength); set { colliderLength = Mathf.Max(0f, value); MarkSpatialDirty(); } }

        // SPATIAL INDEX: transform position/rotation/scale, ancestors, and scene
        // membership also affect the index. Wrappers notify siblings and descendants.
        public Vector3 WorldPosition
        {
            get => transform.position;
            set { transform.position = value; MarkHierarchySpatialDirty(transform); }
        }
        public Quaternion WorldRotation
        {
            get => transform.rotation;
            set { transform.rotation = value; MarkHierarchySpatialDirty(transform); }
        }
        public Vector3 LocalPosition
        {
            get => transform.localPosition;
            set { transform.localPosition = value; MarkHierarchySpatialDirty(transform); }
        }
        public Quaternion LocalRotation
        {
            get => transform.localRotation;
            set { transform.localRotation = value; MarkHierarchySpatialDirty(transform); }
        }
        public Vector3 LocalScale
        {
            get => transform.localScale;
            set { transform.localScale = value; MarkHierarchySpatialDirty(transform); }
        }
        public void SetWorldPositionAndRotation(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            MarkHierarchySpatialDirty(transform);
        }
        public void SetParent(Transform parent, bool worldPositionStays = true)
        {
            transform.SetParent(parent, worldPositionStays);
            MarkHierarchySpatialDirty(transform);
        }
        public void MoveToScene(Scene scene)
        {
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            MarkHierarchySpatialDirty(transform);
        }
        public void SetLocalBounds(Vector2 center, Vector2 size)
        {
            colliderCenter = center;
            localSize = size;
            MarkSpatialDirty();
        }

        /// <summary>
        /// Call after external geometry/source edits or changes to overridden GetShape/Kind.
        /// Repeated calls are coalesced; the next query refreshes this component.
        /// This also queues safely from OnValidate, without reading Unity geometry.
        /// </summary>
        public void MarkSpatialDirty() => WorldInteractionQuery.MarkDirty(this);

        /// <summary>
        /// Main-thread notification after directly changing a Transform/ancestor or
        /// moving a hierarchy between scenes. Includes all interaction components on
        /// this object and descendants. External shape-source dependents must also
        /// be notified individually. This does not poll for movement.
        /// </summary>
        public static void MarkHierarchySpatialDirty(Transform root)
        {
            if (root == null) return;
            root.GetComponentsInChildren(true, hierarchyItems);
            foreach (WorldInteraction item in hierarchyItems) item.MarkSpatialDirty();
            hierarchyItems.Clear();
        }
        public int RequiredHands => Mathf.Clamp(requiredHands, 1, 2);
        public bool Recyclable => recyclable;
        public RecyclableSize Size => size;
        public float PushSpeedMultiplier => Mathf.Clamp01(pushSpeedMultiplier);
        public float GrabResistance => Mathf.Clamp01(grabResistance);
        public Object Owner { get; private set; }
        public Object MotionOwner
        {
            get
            {
                Transform root = MotionRoot;
                root.GetComponentsInChildren(false, ownerItems);
                foreach (WorldInteraction item in ownerItems)
                    if (item.Owner != null && item.MotionRoot == root) return item.Owner;
                return null;
            }
        }
        public virtual bool Available => isActiveAndEnabled && gameObject.activeInHierarchy;

        protected virtual void OnEnable()
        {
            if (gameObject.scene.IsValid()) { active.Add(this); MarkSpatialDirty(); }
        }
        protected virtual void OnDisable() { active.Remove(this); WorldInteractionQuery.Remove(this); Owner = null; }
        protected virtual void OnDestroy() { active.Remove(this); WorldInteractionQuery.Remove(this); }
        protected virtual void OnValidate() => MarkSpatialDirty();
        protected virtual void OnTransformParentChanged() => MarkHierarchySpatialDirty(transform);
        protected virtual void OnDidApplyAnimationProperties() => MarkHierarchySpatialDirty(transform);

        public virtual InteractionShape GetShape(MapTestSceneController map)
        {
            if ((Kind & WorldInteractionKind.Climbable) != 0)
            {
                Vector2 center = InteractionShape.ToQuery(transform.TransformPoint(colliderCenter), map);
                Vector2 right = InteractionShape.ToQuery(transform.TransformPoint(colliderCenter + Vector2.right), map) - center;
                Vector2 up = InteractionShape.ToQuery(transform.TransformPoint(colliderCenter + Vector2.up), map) - center;
                return InteractionShape.Circle(center,
                    ClimbableRadius * Mathf.Max(right.magnitude, up.magnitude));
            }
            if (colliderType == ColliderType.Collider2D && box != null)
                return InteractionShape.Box(box.transform, box.offset, box.size, map);
            if (colliderType == ColliderType.Sprite && sprite != null)
            {
                if (colliderShape == WorldInteractionColliderShape.Circle)
                    return SpriteCircleShape(sprite.transform.localToWorldMatrix, map);
                Bounds b = sprite.bounds;
                return InteractionShape.WorldBox(b.center, b.size, map);
            }
            if (colliderShape == WorldInteractionColliderShape.Circle)
                return CircleShape(transform.localToWorldMatrix, ColliderRadius, map);
            if (colliderShape == WorldInteractionColliderShape.Capsule)
                return CapsuleShape(transform.localToWorldMatrix, map);
            return InteractionShape.Box(transform, colliderCenter, localSize, map);
        }

        public virtual InteractionShape GetShapeAfterMotion(Matrix4x4 worldDelta, MapTestSceneController map)
        {
            InteractionShape current = GetShape(map);
            if ((Kind & WorldInteractionKind.Climbable) != 0)
            {
                Vector3 centerWorld = worldDelta.MultiplyPoint3x4(transform.TransformPoint(colliderCenter));
                Vector2 center = InteractionShape.ToQuery(centerWorld, map);
                Vector2 right = InteractionShape.ToQuery(worldDelta.MultiplyPoint3x4(
                    transform.TransformPoint(colliderCenter + Vector2.right)), map) - center;
                Vector2 up = InteractionShape.ToQuery(worldDelta.MultiplyPoint3x4(
                    transform.TransformPoint(colliderCenter + Vector2.up)), map) - center;
                return InteractionShape.Capsule(center, center, ClimbableRadius * Mathf.Max(right.magnitude, up.magnitude));
            }
            if (colliderType == ColliderType.Collider2D && box != null)
                return box.transform.IsChildOf(MotionRoot)
                    ? InteractionPushPlan.TransformShape(current, worldDelta, map) : current;
            // GetShape uses world-aligned renderer bounds. Predict those bounds from
            // the renderer's local bounds, not by rotating its already expanded AABB.
            if (colliderType == ColliderType.Sprite && sprite != null)
            {
                if (!sprite.transform.IsChildOf(MotionRoot)) return current;
                Bounds bounds = sprite.localBounds;
                Matrix4x4 matrix = worldDelta * sprite.transform.localToWorldMatrix;
                if (colliderShape == WorldInteractionColliderShape.Circle)
                    return SpriteCircleShape(matrix, map);
                Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 corner = bounds.center + new Vector3((i & 1) == 0 ? -bounds.extents.x : bounds.extents.x,
                        (i & 2) == 0 ? -bounds.extents.y : bounds.extents.y, 0f);
                    Vector2 point = matrix.MultiplyPoint3x4(corner);
                    min = Vector2.Min(min, point); max = Vector2.Max(max, point);
                }
                return InteractionShape.WorldBox((min + max) * .5f, max - min, map);
            }
            if (colliderShape == WorldInteractionColliderShape.Circle)
                return CircleShape(worldDelta * transform.localToWorldMatrix, ColliderRadius, map);
            if (colliderShape == WorldInteractionColliderShape.Capsule)
                return CapsuleShape(worldDelta * transform.localToWorldMatrix, map);
            return InteractionPushPlan.TransformShape(current, worldDelta, map);
        }

        private InteractionShape CapsuleShape(Matrix4x4 matrix, MapTestSceneController map)
        {
            Vector2 offset = Vector2.up * Mathf.Max(0f, ColliderLength * .5f - ColliderRadius);
            return InteractionShape.Capsule(
                InteractionShape.ToQuery(matrix.MultiplyPoint3x4(colliderCenter - offset), map),
                InteractionShape.ToQuery(matrix.MultiplyPoint3x4(colliderCenter + offset), map),
                CircleShape(matrix, ColliderRadius, map).Radius);
        }

        private void OnDrawGizmosSelected()
        {
            if (colliderType != ColliderType.Custom || this is Vegetation) return;
            InteractionShape shape = colliderShape == WorldInteractionColliderShape.Box
                ? InteractionShape.Box(transform, colliderCenter, localSize, null)
                : colliderShape == WorldInteractionColliderShape.Capsule
                    ? CapsuleShape(transform.localToWorldMatrix, null)
                    : CircleShape(transform.localToWorldMatrix, ColliderRadius, null);
            Color previousColor = Gizmos.color;
            Matrix4x4 previousMatrix = Gizmos.matrix;
            Gizmos.color = Color.green;
            Gizmos.matrix = Matrix4x4.identity;
            Vector3 ToWorld(Vector2 p) => new Vector3(p.x, p.y, transform.position.z);
            if (shape.IsBox)
            {
                for (int i = 0; i < 4; i++)
                    Gizmos.DrawLine(ToWorld(shape.Vertex(i)), ToWorld(shape.Vertex((i + 1) % 4)));
            }
            else
            {
                Vector2 axis = shape.B - shape.A;
                float angle = axis.sqrMagnitude > 0f ? Mathf.Atan2(axis.y, axis.x) : Mathf.PI * .5f;
                Vector2 normal = new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle)) * shape.Radius;
                Gizmos.DrawLine(ToWorld(shape.A + normal), ToWorld(shape.B + normal));
                Gizmos.DrawLine(ToWorld(shape.A - normal), ToWorld(shape.B - normal));
                for (int cap = 0; cap < 2; cap++)
                {
                    Vector2 center = cap == 0 ? shape.B : shape.A;
                    float start = angle - Mathf.PI * .5f + cap * Mathf.PI;
                    Vector2 last = center + new Vector2(Mathf.Cos(start), Mathf.Sin(start)) * shape.Radius;
                    for (int i = 1; i <= 32; i++)
                    {
                        float theta = start + i * Mathf.PI / 32f;
                        Vector2 next = center + new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)) * shape.Radius;
                        Gizmos.DrawLine(ToWorld(last), ToWorld(next));
                        last = next;
                    }
                }
            }
            Gizmos.color = previousColor;
            Gizmos.matrix = previousMatrix;
        }

        private InteractionShape CircleShape(Matrix4x4 matrix, float radius, MapTestSceneController map)
        {
            Vector2 center = InteractionShape.ToQuery(matrix.MultiplyPoint3x4(colliderCenter), map);
            Vector2 right = InteractionShape.ToQuery(matrix.MultiplyPoint3x4(colliderCenter + Vector2.right), map) - center;
            Vector2 up = InteractionShape.ToQuery(matrix.MultiplyPoint3x4(colliderCenter + Vector2.up), map) - center;
            return InteractionShape.Circle(center, radius * Mathf.Max(right.magnitude, up.magnitude));
        }

        private InteractionShape SpriteCircleShape(Matrix4x4 matrix, MapTestSceneController map)
        {
            Bounds bounds = sprite.localBounds;
            Vector2 center = InteractionShape.ToQuery(matrix.MultiplyPoint3x4(bounds.center), map);
            Vector2 right = InteractionShape.ToQuery(matrix.MultiplyPoint3x4(bounds.center + Vector3.right * bounds.extents.x), map) - center;
            Vector2 up = InteractionShape.ToQuery(matrix.MultiplyPoint3x4(bounds.center + Vector3.up * bounds.extents.y), map) - center;
            return InteractionShape.Circle(center, Mathf.Max(right.magnitude, up.magnitude));
        }

        public virtual bool TryGrab(Object owner)
        {
            if (!Available || (Kind & WorldInteractionKind.Grabbable) == 0 || MotionOwner != null) return false;
            Owner = owner;
            onGrabbed?.Invoke();
            return Owner == owner && Available;
        }
        public virtual void Release(Object owner)
        {
            if (Owner != owner) return;
            Owner = null;
            onReleased?.Invoke();
        }
        internal bool CanRecycleIntoCargo => !TryGetComponent(out GarbageItem garbage) || GarbageInventoryRewards.CanGrant(garbage);

        public virtual void Recycle(Object owner)
        {
            if (owner == null || Owner != owner || !recyclable || !Available) return;
            if (TryGetComponent(out GarbageItem garbage) && !GarbageInventoryRewards.CanGrant(garbage)) return;
            Owner = null;
            if (garbage != null) GarbageInventoryRewards.Grant(garbage);
            onRecycled?.Invoke();
            if (garbage != null) garbage.RemoveFromScene();
            else gameObject.SetActive(false);
        }
    }
}
