using System;
using AnimalGame.MainUI.Inventory;
using UnityEngine;

namespace AnimalGame.World
{
    [DisallowMultipleComponent]
    public sealed class FieldSampleCase : MonoBehaviour
    {
        [Serializable]
        private struct Slot
        {
            public InventoryItem item;
            public SpriteRenderer display;
        }

        [SerializeField] private Transform visuals;
        [SerializeField] private Transform lidHinge;
        [SerializeField] private GameObject openPrompt;
        [SerializeField] private Slot[] contents;

        internal InventoryItem ItemAt(int index) => (uint)index < contents.Length
            && contents[index].display.gameObject.activeSelf ? contents[index].item : null;

        internal bool IsEmpty => !Array.Exists(contents, slot => slot.display.gameObject.activeSelf);

        internal bool Take(int index, InventoryStore cargo)
        {
            InventoryItem item = ItemAt(index);
            if (item == null || cargo.Add(item, 1).Added == 0) return false;
            contents[index].display.gameObject.SetActive(false);
            return true;
        }

        // Reach into the half of the tray facing the robot, also on rotated/scaled instances.
        internal Vector2 ReachPoint(Vector2 player)
        {
            Vector2 local = transform.InverseTransformPoint(player);
            return transform.TransformPoint(local.normalized * .10f);
        }

        internal void ShowPrompt(bool show) => openPrompt.SetActive(show);

        internal void SetLid(float progress) =>
            lidHinge.localScale = new Vector3(1f, Mathf.SmoothStep(1f, -.72f, progress), 1f);

        internal void FoldInto(Vector3 receiver, float progress)
        {
            float t = Mathf.SmoothStep(0f, 1f, progress);
            visuals.localScale = new Vector3(1f - t * .75f, 1f - t * .94f, 1f);
            visuals.position = Vector3.Lerp(transform.position, receiver, t);
        }
    }
}
