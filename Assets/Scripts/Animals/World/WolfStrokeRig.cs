using System;
using System.Collections.Generic;
using UnityEngine;

namespace AnimalGame.Animals
{
    [CreateAssetMenu(menuName = "Animal Game/Visuals/Wolf Stroke Rig")]
    public sealed class WolfStrokeRig : ScriptableObject
    {
        public const int GridColumns = 24;
        public const int GridRows = 64;
        public const int InfluenceCount = 8;
        public const int RibbonSections = 16;
        // Bounds of the torso and seven bright components in top-left source pixels.
        private static readonly RectInt[] InkCrops =
        {
            new RectInt(4, 1, 82, 193), new RectInt(19, 3, 22, 51), new RectInt(49, 4, 24, 47),
            new RectInt(68, 42, 19, 21), new RectInt(3, 69, 22, 57), new RectInt(44, 85, 22, 85),
            new RectInt(3, 172, 72, 75), new RectInt(32, 222, 28, 55)
        };
        public static RectInt InkCrop(int ink) => InkCrops[ink];

        [Serializable]
        public sealed class Stroke
        {
            [SerializeField] private string name;
            [Tooltip("A point on the bright stroke, in normalized sprite coordinates (lower left origin).")]
            [SerializeField] private Vector2 seed;
            [Tooltip("Attachment point, in normalized sprite coordinates (lower left origin).")]
            [SerializeField] private Vector2 pivot;
            [Tooltip("The direction of stretch in the sprite's unscaled local axes.")]
            [SerializeField] private Vector2 axis = Vector2.up;
            [SerializeField] private float phase;
            [SerializeField, Range(0f, 1f)] private float turnWeight;
            [SerializeField, Range(0f, 1f)] private float motionWeight = 1f;
            [Tooltip("Multiplier on this stroke's motion at full running speed.")]
            [SerializeField, Range(0f, 1f)] private float runMotionScale = 1f;
            [Tooltip("How much this stroke shortens when it is on the inside of a turn.")]
            [SerializeField, Range(0f, 1f)] private float turnCompressionWeight;
            [Tooltip("How much this stroke stretches when it is on the outside of a turn.")]
            [SerializeField, Range(0f, 1f)] private float turnStretchWeight;

            public string Name => name;
            public Vector2 Seed => seed;
            public Vector2 Pivot => pivot;
            public Vector2 Axis => axis.normalized;
            public float Phase => phase;
            public float TurnWeight => turnWeight;
            public float MotionWeight => motionWeight;
            public float RunMotionScale => runMotionScale;
            public float TurnCompressionWeight => turnCompressionWeight;
            public float TurnStretchWeight => turnStretchWeight;
        }

        [SerializeField] private Sprite source;
        [Tooltip("Screen-space spread of the white ink on sprites that use the weighted stroke pose.")]
        [SerializeField, Range(0f, 1.5f)] private float inkSpreadMultiplier = 1f;
        [Tooltip("Peak length change of the weighted sprite during a full-speed gallop.")]
        [SerializeField, Range(0f, .25f)] private float gallopBodyStretch;
        [Tooltip("Peak change in a stroke's sideways distance from the body center during a gallop.")]
        [SerializeField, Range(0f, .3f)] private float gallopStrokeSpread;
        [Tooltip("Gallop cycle frequency relative to the underlying gait frequency.")]
        [SerializeField, Range(.1f, 1f)] private float gallopFrequencyScale = .6f;
        [Tooltip("Bake the layered stride atlas using the original wolf artwork's stroke layout.")]
        [SerializeField] private bool bakeWolfPounce;
        [Tooltip("Torso and seven isolated ink strokes, baked from the source sprite.")]
        [SerializeField] private Texture2D pounceLayers;
        // Per ribbon row: left/right shares of the visible ink, and its center across that row.
        [SerializeField, HideInInspector] private Vector3[] ribbonMass;
        internal Vector3 RibbonMass(int ink, int row) => ribbonMass[(ink - 1) * (RibbonSections + 1) + row];
        [Tooltip("Distance from the nearest stroke where the body influence starts taking over, in source pixels.")]
        [SerializeField, Min(0)] private float neutralStartPixels = 6;
        [Tooltip("Distance from the nearest stroke where the body has full influence, in source pixels.")]
        [SerializeField, Min(1)] private float neutralEndPixels = 22;
        [SerializeField] private Stroke[] strokes = Array.Empty<Stroke>();
        [SerializeField, HideInInspector] private Texture2D weights0;
        [SerializeField, HideInInspector] private Texture2D weights1;

        public Sprite Source => source;
        public float InkSpreadMultiplier => inkSpreadMultiplier;
        public float GallopBodyStretch => gallopBodyStretch;
        public float GallopStrokeSpread => gallopStrokeSpread;
        public float GallopFrequencyScale => gallopFrequencyScale;
        public bool BakeWolfPounce => bakeWolfPounce;
        public Texture2D PounceLayers => pounceLayers;
        public float NeutralStartPixels => neutralStartPixels;
        public float NeutralEndPixels => neutralEndPixels;
        public IReadOnlyList<Stroke> Strokes => strokes;
        public Texture2D Weights0 => weights0;
        public Texture2D Weights1 => weights1;

        internal bool HasBakedWeights => MatchesWeightGrid(weights0) && MatchesWeightGrid(weights1);

        private static bool MatchesWeightGrid(Texture2D texture) => texture != null && texture.isReadable
            && texture.width == GridColumns + 1 && texture.height == GridRows + 1;
    }
}
