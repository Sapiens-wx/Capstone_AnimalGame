using UnityEngine;

namespace AnimalGame.Animals.UI
{
    public sealed class PhotoDeleteHold
    {
        public const float Duration = 1f;
        public float Progress => Mathf.Clamp01(elapsed / Duration);
        private float elapsed;
        private string target;
        private bool latched;

        public bool Update(bool held, string targetId, float deltaTime, bool canStart = true)
        {
            if (!held)
            {
                elapsed = 0; target = null; latched = false;
                return false;
            }
            if (latched || (target == null && !canStart)) return false;
            if (targetId == null || (target != null && target != targetId))
            {
                Cancel();
                return false;
            }
            target = targetId;
            elapsed += deltaTime;
            if (elapsed < Duration) return false;
            latched = true;
            return true;
        }

        // A new selection must wait for the button to be released.
        public void Cancel() { elapsed = 0; target = null; latched = true; }
    }
}
