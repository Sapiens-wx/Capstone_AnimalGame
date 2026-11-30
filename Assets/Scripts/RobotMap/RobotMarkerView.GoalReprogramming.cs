using UnityEngine;

namespace AnimalGame.RobotMap
{
    public sealed partial class RobotMarkerView
    {
        private const int GoalWaveformColumns = 11;
        private const int GoalWaveformRows = 9;
        private const int GoalWaveformCellWidth = 8;
        private const int GoalWaveformCellHeight = 5;
        private const float GoalWaveformFramesPerSecond = 15f;

        private SpriteRenderer goalWaveformArtwork;
        private Texture2D goalWaveformTexture;
        private Color32[] goalWaveformPixels;
        private float goalWaveformTime;
        private int goalWaveformFrame = -1;

        private void UpdateGoalReprogrammingWaveform(float dt)
        {
            bool visible = armController != null && armController.GoalReprogrammingPlugSeated;
            if (!visible)
            {
                HideGoalReprogrammingWaveform();
                return;
            }

            if (goalWaveformArtwork == null) BindGoalReprogrammingWaveform();
            goalWaveformArtwork.enabled = true;
            innerRingArtwork.enabled = false;
            goalWaveformTime += dt;
            int frame = Mathf.FloorToInt(goalWaveformTime * GoalWaveformFramesPerSecond);
            if (frame == goalWaveformFrame) return;
            goalWaveformFrame = frame;
            PaintGoalReprogrammingWaveform();
        }

        private void BindGoalReprogrammingWaveform()
        {
            int width = GoalWaveformColumns * GoalWaveformCellWidth;
            int height = GoalWaveformRows * GoalWaveformCellHeight;
            goalWaveformTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "Goal Reprogramming Waveform",
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            goalWaveformPixels = new Color32[width * height];

            var layer = new GameObject("Goal Reprogramming Waveform", typeof(SpriteRenderer));
            layer.transform.SetParent(bodyVisualRoot, false);
            layer.transform.localPosition = Vector3.forward * ArtworkDepth;
            layer.transform.localScale = Vector3.one * (VisualBodyDiameter * .82f);

            goalWaveformArtwork = layer.GetComponent<SpriteRenderer>();
            var sprite = Sprite.Create(goalWaveformTexture, new Rect(0f, 0f, width, height),
                new Vector2(.5f, .5f), width, 0, SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.DontSave;
            goalWaveformArtwork.sprite = sprite;
            goalWaveformArtwork.sharedMaterial = bodyArtwork.sharedMaterial;
            goalWaveformArtwork.sortingLayerID = bodyArtwork.sortingLayerID;
            goalWaveformArtwork.sortingOrder = bodyArtwork.sortingOrder + 1;
        }

        private void PaintGoalReprogrammingWaveform()
        {
            int width = goalWaveformTexture.width;
            int centerRow = GoalWaveformRows / 2;
            for (int column = 0; column < GoalWaveformColumns; column++)
            {
                // Separate packets of tall columns travel down an otherwise level carrier line.
                float phase = goalWaveformFrame * .4f - column * .62f;
                float burst = Mathf.Pow(.5f + .5f * Mathf.Sin(phase), 4f);
                float gain = .6f + .4f * Mathf.Sin(phase * .37f + column * .8f);
                int peak = Mathf.RoundToInt(centerRow * burst * gain);
                for (int row = 0; row < GoalWaveformRows; row++)
                {
                    int distance = Mathf.Abs(row - centerRow);
                    byte alpha = distance <= peak ? (byte)(255 - 18 * distance) : (byte)0;
                    for (int y = 0; y < GoalWaveformCellHeight; y++)
                    for (int x = 0; x < GoalWaveformCellWidth; x++)
                    {
                        byte cellAlpha = x > 0 && x < GoalWaveformCellWidth - 1 && y > 0 ? alpha : (byte)0;
                        int offset = (row * GoalWaveformCellHeight + y) * width + column * GoalWaveformCellWidth + x;
                        goalWaveformPixels[offset] = new Color32(255, 255, 255, cellAlpha);
                    }
                }
            }
            goalWaveformTexture.SetPixels32(goalWaveformPixels);
            goalWaveformTexture.Apply();
        }

        private void HideGoalReprogrammingWaveform()
        {
            if (goalWaveformArtwork == null || !goalWaveformArtwork.enabled) return;
            goalWaveformArtwork.enabled = false;
            innerRingArtwork.enabled = true;
            goalWaveformTime = 0f;
            goalWaveformFrame = -1;
        }

        private void DisposeGoalReprogrammingWaveform()
        {
            if (goalWaveformArtwork == null) return;
            Destroy(goalWaveformArtwork.sprite);
            Destroy(goalWaveformTexture);
        }
    }
}
