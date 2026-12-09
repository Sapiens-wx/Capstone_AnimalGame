using System;
using System.Globalization;
using AnimalGame.Animals;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace AnimalGame.MainUI.Inventory
{
    internal sealed class WildlifeObservationPostView : IDisposable
    {
        private readonly VisualElement stage, root, card, cameraSlot;
        private readonly Image photoImage;
        private readonly Label time, location, status;
        private readonly Button download, takeCamera;
        private readonly Action downloadPhoto, takeItem, close;
        private readonly Camera camera;
        private readonly Transform anchor;
        private readonly float stickDeadzone;
        private readonly bool previousCursor;
        private readonly CursorLockMode previousCursorLock;
        private Button selected;
        private RenderTexture preview;
        private AnimalPhotoRecord displayedPhoto;
        private int lastActionFrame = Time.frameCount;
        private bool waitForConfirmRelease = ConfirmHeld();
        private bool stickHeld;

        internal WildlifeObservationPostView(MainUI hud, Camera camera, Transform anchor,
            Action downloadPhoto, Action takeItem, Action close)
        {
            this.camera = camera;
            this.anchor = anchor;
            this.downloadPhoto = downloadPhoto;
            this.takeItem = takeItem;
            this.close = close;
            stickDeadzone = hud.InventoryController.Settings.StickDeadzone;
            stage = hud.GetComponent<UIDocument>().rootVisualElement.Q("Stage");
            root = Resources.Load<VisualTreeAsset>("UI/Main/WildlifeObservationPost").Instantiate();
            root.name = "WildlifeObservationPostView";
            root.StretchToParentSize();
            root.focusable = true;
            card = root.Q("PostCard");
            cameraSlot = root.Q("PostCameraSlot");
            var cameraName = cameraSlot.Q<Label>("ItemName");
            cameraName.style.fontSize = 12;
            cameraName.style.height = 30;
            cameraName.style.bottom = 4;
            cameraName.style.whiteSpace = WhiteSpace.Normal;
            cameraSlot.Q<Image>("ItemImage").style.bottom = 35;
            photoImage = root.Q<Image>("PostPhoto");
            photoImage.scaleMode = ScaleMode.ScaleToFit;
            time = root.Q<Label>("PostTime");
            location = root.Q<Label>("PostLocation");
            status = root.Q<Label>("PostStatus");
            download = root.Q<Button>("PostDownload");
            takeCamera = root.Q<Button>("PostTakeCamera");
            download.clicked += () => Use(download);
            takeCamera.clicked += () => Use(takeCamera);
            root.Q<Button>("PostClose").clicked += Back;
            download.RegisterCallback<PointerEnterEvent>(_ => Select(download));
            takeCamera.RegisterCallback<PointerEnterEvent>(_ => Select(takeCamera));
            root.RegisterCallback<NavigationMoveEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            card.RegisterCallback<GeometryChangedEvent>(_ => PositionCard());
            stage.Add(root);
            root.Focus();
            previousCursor = Cursor.visible;
            previousCursorLock = Cursor.lockState;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        internal void Refresh(AnimalPhotoRecord photo, InventoryItem cameraItem, string message = null)
        {
            if (displayedPhoto != photo)
            {
                photoImage.image = null;
                AnimalPhotoProcessing.Release(preview);
                displayedPhoto = photo;
                preview = photo?.RestorePhoto().Render(256);
                photoImage.image = preview;
            }
            time.text = photo == null ? "NO PHOTO STORED" : photo.CapturedAt.ToString("yyyy.MM.dd  HH:mm", CultureInfo.InvariantCulture);
            location.text = photo?.CaptureLocation ?? string.Empty;
            InventorySlotContent.Show(cameraSlot, cameraItem, 1, false);
            download.SetEnabled(photo != null);
            takeCamera.SetEnabled(cameraItem != null);
            if (selected == null || !selected.enabledSelf)
                Select(download.enabledSelf ? download : takeCamera.enabledSelf ? takeCamera : null);
            status.text = message ?? string.Empty;
        }

        private void PositionCard()
        {
            Vector2 area = stage.contentRect.size;
            Vector2 size = card.layout.size;
            if (stage.panel == null || !(area.x > 0f && area.y > 0f && size.x > 0f && size.y > 0f)) return;
            float fit = SideHudCard.ScreenFit(area);
            card.style.scale = new Scale(new Vector3(fit, fit, 1f));
            size *= fit;
            Vector3 screen = camera.WorldToScreenPoint(anchor.position);
            Vector2 point = stage.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stage.panel,
                new Vector2(screen.x, Screen.height - screen.y)));
            float gap = 48f * fit, inset = 18f * fit;
            float x = point.x + gap;
            if (x + size.x > area.x - inset) x = point.x - gap - size.x;
            card.style.left = Mathf.Clamp(x, inset, area.x - inset - size.x);
            card.style.top = Mathf.Clamp(point.y - size.y * .5f, inset, area.y - inset - size.y);
        }

        private void Select(Button button)
        {
            if (button != null && !button.enabledSelf) return;
            selected?.EnableInClassList("post-action-selected", false);
            selected = button;
            selected?.EnableInClassList("post-action-selected", true);
        }

        private void Use(Button button)
        {
            if (lastActionFrame == Time.frameCount || button == null || !button.enabledSelf) return;
            lastActionFrame = Time.frameCount;
            if (button == download) downloadPhoto();
            else takeItem();
        }

        private void Back()
        {
            if (lastActionFrame == Time.frameCount) return;
            lastActionFrame = Time.frameCount;
            close();
        }

        private static bool ConfirmHeld()
        {
            var keyboard = Keyboard.current;
            return AdaptiveLegacyGamepadInput.IsSouthFaceButtonHeld()
                || (keyboard != null && (keyboard.enterKey.isPressed || keyboard.numpadEnterKey.isPressed));
        }

        internal void Tick()
        {
            PositionCard();
            if (lastActionFrame == Time.frameCount) return;
            var keyboard = Keyboard.current;
            if (AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame()
                || (keyboard != null && (keyboard.escapeKey.wasPressedThisFrame || keyboard.bKey.wasPressedThisFrame))
                || (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame))
            {
                Back();
                return;
            }
            Vector2 direction = Gamepad.current != null ? Gamepad.current.dpad.ReadValue() : Vector2.zero;
            if (direction == Vector2.zero) direction = AdaptiveLegacyGamepadInput.ReadLeftStick();
            bool moved = Mathf.Max(Mathf.Abs(direction.x), Mathf.Abs(direction.y)) >= stickDeadzone;
            if (moved && !stickHeld)
                Select(direction.y > 0f || direction.x < 0f ? download : takeCamera);
            stickHeld = moved;
            if (keyboard != null)
            {
                if (keyboard.upArrowKey.wasPressedThisFrame || keyboard.leftArrowKey.wasPressedThisFrame) Select(download);
                if (keyboard.downArrowKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame) Select(takeCamera);
            }
            if (waitForConfirmRelease)
            {
                waitForConfirmRelease = ConfirmHeld();
                return;
            }
            if (AdaptiveLegacyGamepadInput.WasSouthFaceButtonPressedThisFrame()
                || (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)))
                Use(selected);
        }

        public void Dispose()
        {
            photoImage.image = null;
            AnimalPhotoProcessing.Release(preview);
            root.RemoveFromHierarchy();
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursor;
        }
    }
}
