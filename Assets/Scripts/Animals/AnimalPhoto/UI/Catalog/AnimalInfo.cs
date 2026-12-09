using UnityEngine;
using UnityEngine.Serialization;
namespace AnimalGame.Animals
{
    [CreateAssetMenu(menuName = "Animal Game/Animals/Animal Info")]
    public sealed class AnimalInfo : ScriptableObject
    {
        public string Region;
        [FormerlySerializedAs("ShoulderHeight")] public string Height;
        public string TotalLength, BodyMass;
        [TextArea] public string Classification, Distribution, Habitat, ConservationStatus;
        [TextArea] public string Lifespan, Description, ActivityPattern, Diet, SocialBehavior;
        public Texture2D Illustration, DistributionMap;
        [SerializeField, HideInInspector] private Vector2 illustrationCropCenter, illustrationCropSize;
        public float CatalogImageScale = 1f;
        public float CatalogImageRotation;
        public float CatalogImageOffsetX;
        public float CatalogImageOffsetY;

        public Rect GetIllustrationCrop()
        {
            var dimensions = new Vector2(Illustration.width, Illustration.height);
            return illustrationCropSize.x > 0f
                ? ClampIllustrationCrop(illustrationCropCenter, illustrationCropSize.x)
                : ClampIllustrationCrop(dimensions * .5f, Mathf.Min(dimensions.x, dimensions.y));
        }

        public Rect ClampIllustrationCrop(Vector2 center, float side)
        {
            side = Mathf.Clamp(side, 1f, Mathf.Min(Illustration.width, Illustration.height));
            float half = side * .5f;
            center.x = Mathf.Clamp(center.x, half, Illustration.width - half);
            center.y = Mathf.Clamp(center.y, half, Illustration.height - half);
            return new Rect(center - Vector2.one * half, Vector2.one * side);
        }

        public void SetIllustrationCrop(Vector2 center, float side)
        {
            Rect crop = ClampIllustrationCrop(center, side);
            illustrationCropCenter = crop.center;
            illustrationCropSize = crop.size;
        }
    }
}
