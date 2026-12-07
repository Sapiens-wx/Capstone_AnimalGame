using AnimalGame.World;
using UnityEngine;

namespace AnimalGame.Garbage
{
    internal sealed class GarbagePrefabs : ScriptableObject
    {
        [SerializeField] private GameObject small;
        [SerializeField] private GameObject medium;
        [SerializeField] private GameObject big;

        internal GameObject For(RecyclableSize size) => size switch
        {
            RecyclableSize.Small => small,
            RecyclableSize.Medium => medium,
            RecyclableSize.Big => big,
            _ => throw new System.ArgumentOutOfRangeException(nameof(size))
        };
    }
}
