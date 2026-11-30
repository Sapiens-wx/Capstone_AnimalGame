using UnityEngine;

namespace AnimalGame.RobotArm
{
    public sealed partial class RobotArmController
    {
        [SerializeField] private Material stationPlugLipMaterial;
        private static readonly int SocketPlaneId = Shader.PropertyToID("_SocketPlane");
        private Material originalPlugHandMaterial;
        private MaterialPropertyBlock plugProperties;

        private void ShowStationPlugArt(Arm arm)
        {
            if (arm.HandSprite.sprite == stationPlugSprite) return;
            ShowStationPlugArt(arm, stationSocketWorld, stationInsertionWorld);
        }

        private void ShowStationPlugArt(Arm arm, Vector2 socketWorld, Vector2 insertionWorld)
        {
            if (arm.HandSprite.sprite != stationPlugSprite)
            {
                arm.HandSprite.sprite = stationPlugSprite;
                originalPlugHandMaterial = arm.HandSprite.sharedMaterial;
            }
            plugProperties ??= new MaterialPropertyBlock();
            arm.HandSprite.GetPropertyBlock(plugProperties);
            plugProperties.SetVector(SocketPlaneId, new Vector4(
                socketWorld.x, socketWorld.y, insertionWorld.x, insertionWorld.y));
            arm.HandSprite.SetPropertyBlock(plugProperties);
        }

        private void SetStationPlugLip(Arm arm, bool active)
        {
            Material material = active ? stationPlugLipMaterial : originalPlugHandMaterial;
            if (arm.HandSprite.sharedMaterial != material)
                arm.HandSprite.sharedMaterial = material;
        }

        private void RestoreStationClawArt(Arm arm)
        {
            if (arm.HandSprite.sprite != stationPlugSprite) return;
            arm.HandSprite.sprite = arm.OpenHandSprite;
            arm.HandSprite.sharedMaterial = originalPlugHandMaterial;
            arm.HandSprite.SetPropertyBlock(null);
            originalPlugHandMaterial = null;
        }
    }
}
