using System;
using AnimalGame.Interaction;
using AnimalGame.MainUI.Inventory;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.Rendering;

namespace AnimalGame.World
{
    [DisallowMultipleComponent]
    public sealed class FieldSampleCase : MonoBehaviour
    {
        private const float LatchBlinkPeriod = 1.8f;
        private const float LatchLitDuration = 1.1f;

        [Serializable]
        private struct Slot
        {
            public InventoryItem item;
            public Transform clawTarget;
        }

        [SerializeField] private SpriteRenderer tray;
        [SerializeField] private SpriteRenderer latchLight;
        [SerializeField] private Transform lidHinge;
        [SerializeField] private GameObject openPrompt;
        [SerializeField] private InventoryItem definition;
        [SerializeField] private Slot[] contents;
        private int groundSortingOrder;
        private WorldInteractionHint hint;
        private RobotArmController carrier;
        private Quaternion carryRotation;
        private MediumRecycleInletClip hatchClip;

        public InventoryStore Contents { get; private set; }
        public InventoryItem Definition => definition;
        internal bool PromptVisible => openPrompt.activeSelf;
        internal WorldInteraction Body { get; private set; }
        internal event Action Interacted;

        private void Awake()
        {
            Body = GetComponent<WorldInteraction>();
            hint = openPrompt.GetComponent<WorldInteractionHint>();
            groundSortingOrder = GetComponent<SortingGroup>().sortingOrder;
            Contents = InventoryStore.CreateCase();
            for (int i = 0; i < Contents.Capacity; i++) Contents.Set(i, contents[i].item);
        }

        internal void BindContents(InventoryStore store) => Contents = store;
        internal void NotifyInteracted() => Interacted?.Invoke();

        internal Vector2 SlotWorld(int slot) => contents[slot].clawTarget.position;

        internal float ForwardExtent(Transform frame, Quaternion caseRotation)
        {
            // Cargo measures the prefab in its spawn orientation before the claws bring it out.
            Quaternion rotation = caseRotation * Quaternion.Inverse(transform.rotation);
            Matrix4x4 toFrame = frame.worldToLocalMatrix * Matrix4x4.Rotate(rotation) * tray.transform.localToWorldMatrix;
            Bounds bounds = tray.sprite.bounds;
            Vector3 root = tray.transform.InverseTransformPoint(transform.position);
            return toFrame.MultiplyVector(bounds.center - root).y + Mathf.Abs(toFrame.m10) * bounds.extents.x
                + Mathf.Abs(toFrame.m11) * bounds.extents.y;
        }

        internal void SetCarrier(RobotArmController arms)
        {
            ReleaseHatchClip();
            carrier = arms;
            Body.enabled = arms == null;
            if (arms != null) carryRotation = Quaternion.Inverse(arms.transform.rotation) * transform.rotation;
            GetComponent<SortingGroup>().sortingOrder = arms != null
                ? arms.GetComponentInChildren<SortingGroup>().sortingOrder - 1 : groundSortingOrder;
        }

        private void LateUpdate()
        {
            float lightAlpha = Mathf.Repeat(Time.time, LatchBlinkPeriod) < LatchLitDuration ? 1f : .2f;
            latchLight.color = new Color(1f, 1f, 1f, lightAlpha);
            if (carrier != null && carrier.CaseCarryGripped)
            {
                var center = carrier.CaseCarryCenterWorld;
                transform.SetPositionAndRotation(new Vector3(center.x, center.y, transform.position.z),
                    carrier.transform.rotation * carryRotation);
                if (carrier.CaseAtHatchTransfer)
                {
                    UpdateHatchClip();
                    return;
                }
            }
            ReleaseHatchClip();
        }

        private void UpdateHatchClip()
        {
            var marker = carrier.GetComponent<RobotMarkerView>();
            var frame = marker.MarkerVisualRoot;
            float inletY = marker.VisualBodyDiameter * .5f;
            if (hatchClip == null)
            {
                hatchClip = new MediumRecycleInletClip(Body);
                if (!hatchClip.Begin(frame, inletY))
                    throw new InvalidOperationException("The field case requires the recycling inlet shader.");
            }
            else hatchClip.Update(frame, inletY);
        }

        private void ReleaseHatchClip()
        {
            hatchClip?.Dispose();
            hatchClip = null;
        }

        private void OnDisable() => ReleaseHatchClip();

        // Reach into the half of the tray facing the robot, also on rotated/scaled instances.
        internal Vector2 ReachPoint(Vector2 player)
        {
            Vector2 local = transform.InverseTransformPoint(player);
            return transform.TransformPoint(local.normalized * .10f);
        }

        internal void ShowPrompt(string action, string alternateKey = null, string alternateAction = null,
            bool ownsInput = false, bool showKey = true)
        {
            if (action != null) hint.SetActionLabel(action, alternateKey, alternateAction, ownsInput, showKey);
            openPrompt.SetActive(action != null);
        }

        internal void SetLid(float progress) =>
            lidHinge.localScale = new Vector3(1f, Mathf.SmoothStep(1f, -.72f, progress), 1f);
    }
}
