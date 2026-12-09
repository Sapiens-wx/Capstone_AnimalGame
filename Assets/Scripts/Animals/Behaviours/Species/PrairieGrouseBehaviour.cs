using UnityEngine;

namespace AnimalGame.Animals
{
    [DisallowMultipleComponent]
    public sealed class PrairieGrouseBehaviour : GenericAnimalBehaviour
    {
        public override bool SupportsAggression => false;
        protected override bool FacesThreatWhileCurious => false;
        public override AnimalAction CreateEscapeAction() => new GroundBirdFlightAction(true);
    }
}
