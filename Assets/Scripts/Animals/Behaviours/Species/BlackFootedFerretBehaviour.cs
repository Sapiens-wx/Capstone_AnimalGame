using UnityEngine;

namespace AnimalGame.Animals
{
    [DisallowMultipleComponent]
    public sealed class BlackFootedFerretBehaviour : GenericAnimalBehaviour
    {
        public override bool SupportsAggression => false;
    }
}
