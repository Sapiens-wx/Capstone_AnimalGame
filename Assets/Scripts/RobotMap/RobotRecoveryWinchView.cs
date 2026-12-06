using AnimalGame.Interaction;
using UnityEngine;
using UnityEngine.Rendering;

namespace AnimalGame.RobotMap
{
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(RobotMover), typeof(RobotMarkerView))]
    public sealed class RobotRecoveryWinchView : MonoBehaviour
    {
        private const int CablePointCount = 9;
        private const float WinchSizeMultiplier = 1.2f;
        private static readonly Color32 CableShadow = new(28, 28, 28, 240);
        private static readonly Color32 SlackCable = new(186, 186, 186, 217);
        private static readonly Color32 TautCable = new(212, 184, 84, 255);

        [SerializeField] private Sprite winchSprite;
        [SerializeField] private Shader cableShader;

        internal Sprite WinchSprite => winchSprite;

        private RobotMover mover;
        private RobotMarkerView marker;
        private Transform winch;
        private Material cableMaterial;
        private LineRenderer cableEdge, cable;
        private WorldInteractionHint hint;
        private readonly Vector3[] cablePoints = new Vector3[CablePointCount];
        private string lastHint;
        private bool lastPickupHint;

        private void Awake()
        {
            mover = GetComponent<RobotMover>();
            marker = GetComponent<RobotMarkerView>();
        }

        private void LateUpdate()
        {
            if (mover.EquippedBackModule != RobotBackModule.RecoveryWinch)
            {
                Hide();
                return;
            }

            if (winch == null) CreateArtwork();
            winch.gameObject.SetActive(true);
            float diameter = marker.VisualBodyDiameter;
            Vector3 body = marker.MarkerVisualRoot.position;
            Vector3 mount = body - (Vector3)mover.Forward * (diameter * .51f);
            Vector2? anchor = mover.RecoveryWinchAnchorWorld;
            Vector3 drum = anchor.HasValue ? new Vector3(anchor.Value.x, anchor.Value.y, body.z) : mount;
            winch.SetPositionAndRotation(drum, anchor.HasValue ? Quaternion.identity : transform.rotation);
            // The sprite's visible 224 pixels occupy one unit at its import scale.
            winch.localScale = Vector3.one * (diameter * (anchor.HasValue ? .59f : .47f) * WinchSizeMultiplier);

            cable.enabled = cableEdge.enabled = anchor.HasValue;
            if (anchor.HasValue) DrawCable(mount, drum, diameter, mover.IsRecoveryWinchPulling);
            UpdateHint(anchor, diameter);
        }

        private void DrawCable(Vector3 mount, Vector3 drum, float diameter, bool taut)
        {
            Vector2 offset = drum - mount;
            Vector2 bend = taut ? Vector2.zero : Vector2.Perpendicular(offset.normalized)
                * Mathf.Min(diameter * .16f, offset.magnitude * .14f);
            for (int i = 0; i < cablePoints.Length; i++)
            {
                float along = (float)i / (cablePoints.Length - 1);
                cablePoints[i] = Vector3.Lerp(mount, drum, along) + (Vector3)(bend * (4f * along * (1f - along)));
            }
            cableEdge.widthMultiplier = diameter * .086f;
            cable.widthMultiplier = diameter * .046f;
            cable.startColor = cable.endColor = taut ? TautCable : SlackCable;
            cableEdge.SetPositions(cablePoints);
            cable.SetPositions(cablePoints);
        }

        private void UpdateHint(Vector2? anchor, float diameter)
        {
            hint.enabled = mover.CanUseRecoveryWinch();
            if (!hint.enabled) return;

            bool canPickUp = anchor.HasValue && mover.CanPickUpRecoveryWinch(anchor.Value);
            string action;
            if (!anchor.HasValue) action = "PLACE WINCH";
            else if (mover.RecoveryWinchAssistsClimb) action = "END CLIMB ASSIST";
            else action = mover.IsRecoveryWinchPulling ? "RELEASE TENSION" : "APPLY TENSION";

            if (lastHint != action || lastPickupHint != canPickUp)
            {
                lastHint = action;
                lastPickupHint = canPickUp;
                hint.SetPrompt("Y", action, bottomLeft: !anchor.HasValue,
                    alternateKey: canPickUp ? "HOLD Y" : null, alternateAction: canPickUp ? "RECOVER WINCH" : null);
            }
            if (anchor.HasValue)
            {
                Vector2 point = canPickUp ? anchor.Value : (Vector2)transform.position;
                hint.transform.position = new Vector3(point.x, point.y + diameter * .67f, transform.position.z);
            }
        }

        private void CreateArtwork()
        {
            cableMaterial = new Material(cableShader) { name = "Recovery winch cable" };
            SortingGroup bodySorting = marker.MarkerVisualRoot.GetComponent<SortingGroup>();
            int layer = bodySorting.sortingLayerID;
            int order = bodySorting.sortingOrder;
            GameObject drum = AddPart("Recovery Winch Drum");
            winch = drum.transform;
            SpriteRenderer drumRenderer = drum.AddComponent<SpriteRenderer>();
            drumRenderer.sprite = winchSprite;
            drumRenderer.sharedMaterial = marker.ForegroundSpriteMaterial;
            drumRenderer.sortingLayerID = layer;
            drumRenderer.sortingOrder = order - 1;
            cableEdge = CreateCable("Recovery Winch Cable Edge", layer, order - 3);
            cableEdge.startColor = cableEdge.endColor = CableShadow;
            cable = CreateCable("Recovery Winch Cable", layer, order - 2);
            hint = AddPart("Recovery Winch Hint").AddComponent<WorldInteractionHint>();
        }

        private LineRenderer CreateCable(string partName, int layer, int order)
        {
            LineRenderer renderer = AddPart(partName).AddComponent<LineRenderer>();
            renderer.sharedMaterial = cableMaterial;
            renderer.sortingLayerID = layer;
            renderer.sortingOrder = order;
            renderer.useWorldSpace = true;
            renderer.positionCount = CablePointCount;
            return renderer;
        }

        private GameObject AddPart(string partName)
        {
            var part = new GameObject(partName) { layer = gameObject.layer };
            part.transform.SetParent(transform, false);
            return part;
        }

        private void Hide()
        {
            if (winch == null) return;
            winch.gameObject.SetActive(false);
            cable.enabled = cableEdge.enabled = false;
            hint.enabled = false;
        }

        private void OnDisable() => Hide();

        private void OnDestroy()
        {
            Destroy(cableMaterial);
            if (winch == null) return;
            Destroy(winch.gameObject);
            Destroy(cableEdge.gameObject);
            Destroy(cable.gameObject);
            Destroy(hint.gameObject);
        }
    }
}
