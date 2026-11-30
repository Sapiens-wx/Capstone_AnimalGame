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
        public Texture2D CatalogPreview;
        public float CatalogImageScale = 1f;
        public float CatalogImageRotation;
        public float CatalogImageOffsetY;
    }
}
