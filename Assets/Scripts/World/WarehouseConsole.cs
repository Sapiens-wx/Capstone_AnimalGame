using UnityEngine;
using GameMainUI = AnimalGame.MainUI.MainUI;

namespace AnimalGame.World
{
    [DefaultExecutionOrder(115)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class WarehouseConsole : MonoBehaviour
    {
        [SerializeField] private GameObject interactionPrompt;

        private WeatherTower tower;
        private BoxCollider2D interactionTrigger;
        private bool interactWasHeld;

        private void Awake()
        {
            tower = GetComponentInParent<WeatherTower>();
            interactionTrigger = GetComponent<BoxCollider2D>();
            if (interactionPrompt.TryGetComponent<Interaction.WorldInteractionHint>(out var hint))
                hint.SetActionLabel("OPEN WAREHOUSE");
        }

        private void OnEnable() => interactWasHeld = WorldStationInteraction.IsInteractHeld();

        private void Update()
        {
            bool held = WorldStationInteraction.IsInteractHeld();
            bool pressed = held && !interactWasHeld;
            interactWasHeld = held;

            bool inRange = CanInteract;
            bool available = inRange && (!tower.UsesStationPlugs || tower.CanPlug(WeatherTowerSocket.Cargo, tower.Player));
            if (inRange && !available) tower.IndicateSocketSide(WeatherTowerSocket.Cargo);
            if (available && pressed)
                available = !(tower.UsesStationPlugs
                    ? tower.TryPlug(WeatherTowerSocket.Cargo, tower.Player, this, TryOpen, () => WarehouseUI.IsOpenFor(this))
                    : TryOpen(null));
            if (interactionPrompt.activeSelf != available) interactionPrompt.SetActive(available);
        }

        private bool CanInteract
        {
            get
            {
                var hud = GameMainUI.Active;
                return isActiveAndEnabled && hud != null && hud.isActiveAndEnabled && hud.gameObject.scene == gameObject.scene
                    && WorldStationInteraction.CanUseGroundConsole(tower, interactionTrigger);
            }
        }

        private bool TryOpen(Vector3? socketWorld) => CanInteract && WarehouseUI.Open(this, GameMainUI.Active, socketWorld);

        private void OnDisable()
        {
            interactionPrompt.SetActive(false);
            WarehouseUI.CloseFor(this);
        }
    }
}
