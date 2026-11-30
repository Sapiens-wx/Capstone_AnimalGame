using System;
using AnimalGame.Interaction;
using AnimalGame.MainUI.Inventory;
using AnimalGame.RobotArm;
using UnityEngine;
using UnityEngine.Rendering;

namespace AnimalGame.World
{
    [DisallowMultipleComponent]
    public sealed class FieldSampleCase : MonoBehaviour
    {
        [Serializable]
        private struct Slot
        {
            public InventoryItem item;
            public Transform clawTarget;
        }

        [SerializeField] private Transform lidHinge;
        [SerializeField] private GameObject openPrompt;
        [SerializeField] private InventoryItem definition;
        [SerializeField] private Slot[] contents;
        private int groundSortingOrder;
        private WorldInteractionHint hint;
        private RobotArmController carrier;
        private Quaternion carryRotation;

        public InventoryStore Contents { get; private set; }
        public InventoryItem Definition => definition;
        internal bool PromptVisible => openPrompt.activeSelf;
        internal WorldInteraction Body { get; private set; }

        private void Awake()
        {
            Body = GetComponent<WorldInteraction>();
            hint = openPrompt.GetComponent<WorldInteractionHint>();
            groundSortingOrder = GetComponent<SortingGroup>().sortingOrder;
            Contents = InventoryStore.CreateCase();
            for (int i = 0; i < Contents.Capacity; i++) Contents.Set(i, contents[i].item);
        }

        internal void BindContents(InventoryStore store) => Contents = store;

        internal Vector2 SlotWorld(int slot) => contents[slot].clawTarget.position;

        internal void SetCarrier(RobotArmController arms)
        {
            carrier = arms;
            Body.enabled = arms == null;
            if (arms != null) carryRotation = Quaternion.Inverse(arms.transform.rotation) * transform.rotation;
            GetComponent<SortingGroup>().sortingOrder = arms != null
                ? arms.GetComponentInChildren<SortingGroup>().sortingOrder - 1 : groundSortingOrder;
        }

        private void LateUpdate()
        {
            if (carrier == null || !carrier.CaseCarryGripped) return;
            var center = carrier.CaseCarryCenterWorld;
            transform.SetPositionAndRotation(new Vector3(center.x, center.y, transform.position.z),
                carrier.transform.rotation * carryRotation);
        }

        // Reach into the half of the tray facing the robot, also on rotated/scaled instances.
        internal Vector2 ReachPoint(Vector2 player)
        {
            Vector2 local = transform.InverseTransformPoint(player);
            return transform.TransformPoint(local.normalized * .10f);
        }

        internal void ShowPrompt(string action, string alternateKey = null, string alternateAction = null,
            bool ownsInput = false)
        {
            if (action != null) hint.SetActionLabel(action, alternateKey, alternateAction, ownsInput);
            openPrompt.SetActive(action != null);
        }

        internal void SetLid(float progress) =>
            lidHinge.localScale = new Vector3(1f, Mathf.SmoothStep(1f, -.72f, progress), 1f);
    }
}
