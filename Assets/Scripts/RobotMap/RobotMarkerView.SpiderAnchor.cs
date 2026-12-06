using System.Collections.Generic;
using AnimalGame.RobotArm;
using UnityEngine;
using UnityEngine.Rendering;

namespace AnimalGame.RobotMap
{
    public sealed partial class RobotMarkerView
    {
        [SerializeField] private Shader spiderAnchorArtworkShader;

        private const float SpiderLegExtendedAt = .18f / .34f;
        private const float SpiderLegCockedAt = .30f / .34f;
        private SpiderAnchorArtwork spiderAnchorArtwork;
        private Vector2 spiderAnchorVisualOffset;
        private float spiderAnchorVisualRotation;
        private bool spiderAnchorArtworkSettled;

        private void LateUpdate()
        {
            if (mover == null || mover.AnchorPhase == SpiderAnchorPhase.Stowed || openingMarkerPresentation)
            {
                HideSpiderAnchorArtwork();
                return;
            }

            SpiderAnchorPhase phase = mover.AnchorPhase;
            float elapsed = mover.AnchorPhaseSeconds;
            bool settled = phase == SpiderAnchorPhase.Anchored && elapsed >= RobotMover.SpiderAnchorRockSeconds
                && mediumRecycleVisualOffset == Vector2.zero && mediumRecycleVisualRotation == 0f;
            if (settled && spiderAnchorArtworkSettled) return;
            spiderAnchorArtworkSettled = settled;

            float radius = VisualBodyDiameter * .5f;
            float fold = SpiderEase(elapsed / RobotMover.SpiderAnchorFoldSeconds);
            float prepTime = phase == SpiderAnchorPhase.Deploying ? elapsed
                : phase == SpiderAnchorPhase.Folding && mover.AnchorCancelledWindupSeconds > 0f
                    ? mover.AnchorCancelledWindupSeconds * (1f - fold) : -1f;
            float drawingTime = prepTime / RobotMover.SpiderAnchorWindupSeconds;
            float load = drawingTime < 0f ? 0f : SpiderEase((drawingTime - SpiderLegExtendedAt)
                / (SpiderLegCockedAt - SpiderLegExtendedAt)) * (1f - SpiderEase((drawingTime - SpiderLegCockedAt)
                / (1f - SpiderLegCockedAt)));
            float impact = mover.AnchorImpactProgress;
            float compression = impact < 1f ? Mathf.Sin(Mathf.PI * impact) : 0f;
            float rockingTime = phase == SpiderAnchorPhase.Anchored ? elapsed : mover.AnchorRockSecondsAtLift + elapsed;
            float rockProgress = Mathf.Clamp01(rockingTime / RobotMover.SpiderAnchorRockSeconds);
            float rock = Mathf.Sin(rockProgress * (2f * Mathf.PI)) * Mathf.Pow(1f - rockProgress, 1.1f);
            if (phase == SpiderAnchorPhase.Lifting) rock *= 1f - SpiderEase(elapsed / RobotMover.SpiderAnchorLiftSeconds);
            else if (phase != SpiderAnchorPhase.Anchored) rock = 0f;
            spiderAnchorVisualOffset = new Vector2(.042f * rock, -.025f * load - .043f * compression) * radius;
            spiderAnchorVisualRotation = 2f * rock;
            ApplyChassisVisualOffsets();

            spiderAnchorArtwork ??= new SpiderAnchorArtwork(
                markerVisualRoot, spiderAnchorArtworkShader, bodyArtwork.sortingLayerID, foregroundSpriteMaterial, armController);
            spiderAnchorArtwork.Begin(radius);
            DrawSpiderAnchorLeg(-1f, radius, drawingTime, fold, phase, elapsed, impact);
            DrawSpiderAnchorLeg(1f, radius, drawingTime, fold, phase, elapsed, impact);
            spiderAnchorArtwork.Draw();
        }

        private void DrawSpiderAnchorLeg(float side, float radius, float drawingTime, float fold,
            SpiderAnchorPhase phase, float elapsed, float impact)
        {
            var restHip = new Vector2(side * .84f, -.35f);
            var hip = (Vector2)(bodyVisualRoot.localPosition / radius + bodyVisualRoot.localRotation * (Vector3)restHip);
            var foldedKnee = new Vector2(side * .74f, -.52f);
            var foldedToe = new Vector2(side * .49f, -.73f);
            Vector2 lengths = spiderAnchorArtwork.LinkLengths / radius;
            float reach = (lengths.x + lengths.y) / 1.90f;
            Vector2 Extend(float x, float y) => restHip + (new Vector2(side * x, y) - restHip) * reach;
            Vector2 pinOffset = Extend(2.08f, -1f);
            Vector2 knee, toe;
            float height = 0f;
            float width = 1f;
            bool planted = phase == SpiderAnchorPhase.Braking || phase == SpiderAnchorPhase.Anchored;
            if (drawingTime >= 0f)
            {
                Vector2 openKnee = Extend(1.53f, -.04f), openToe = Extend(1.83f, -.68f);
                Vector2 cockedKnee = Extend(1.50f, .15f), cockedToe = Extend(1.66f, -.48f);
                if (drawingTime <= SpiderLegExtendedAt)
                {
                    float t = SpiderEase(drawingTime / SpiderLegExtendedAt);
                    knee = Vector2.Lerp(foldedKnee, openKnee, t);
                    toe = Vector2.Lerp(foldedToe, openToe, t);
                    height = .11f * t;
                    width = Mathf.Lerp(.18f, 1f, t);
                }
                else if (drawingTime <= SpiderLegCockedAt)
                {
                    float t = SpiderEase((drawingTime - SpiderLegExtendedAt) / (SpiderLegCockedAt - SpiderLegExtendedAt));
                    knee = Vector2.Lerp(openKnee, cockedKnee, t);
                    toe = Vector2.Lerp(openToe, cockedToe, t);
                    height = Mathf.Lerp(.11f, .24f, t);
                }
                else
                {
                    float t = Mathf.Pow(Mathf.Clamp01((drawingTime - SpiderLegCockedAt)
                        / (1f - SpiderLegCockedAt)), 2.5f);
                    toe = Vector2.Lerp(cockedToe, pinOffset, t);
                    knee = Vector2.Lerp(cockedKnee, SpiderAnchorKnee(restHip, pinOffset, side, lengths), t);
                    height = .24f * (1f - t);
                }
            }
            else
            {
                Pose plant = mover.AnchorPlantPose;
                Vector3 visualScale = markerVisualRoot.lossyScale;
                Vector3 pinWorld = plant.position + plant.rotation * new Vector3(
                    pinOffset.x * radius * visualScale.x, pinOffset.y * radius * visualScale.y, 0f);
                var liftOffset = new Vector2(-side * .16f, .24f);
                if (phase == SpiderAnchorPhase.Folding)
                {
                    Pose lift = mover.AnchorLiftPose;
                    Vector3 positionAtLift = Quaternion.Inverse(lift.rotation) * (pinWorld - lift.position);
                    var liftedToe = new Vector2(positionAtLift.x / visualScale.x, positionAtLift.y / visualScale.y)
                        / radius + liftOffset;
                    knee = Vector2.Lerp(SpiderAnchorKnee(restHip, liftedToe, side, lengths), foldedKnee, fold);
                    toe = Vector2.Lerp(liftedToe, foldedToe, fold);
                    height = .18f * (1f - fold);
                    width = Mathf.Lerp(1f, .18f, fold);
                }
                else
                {
                    toe = (Vector2)markerVisualRoot.InverseTransformPoint(pinWorld) / radius;
                    if (phase == SpiderAnchorPhase.Lifting)
                    {
                        float lift = SpiderEase(elapsed / RobotMover.SpiderAnchorLiftSeconds);
                        toe += liftOffset * lift;
                        height = .18f * lift;
                    }
                    knee = SpiderAnchorKnee(hip, toe, side, lengths);
                }
            }
            spiderAnchorArtwork.Leg(side, hip, knee, toe, width, height, planted, impact);
        }

        private static Vector2 SpiderAnchorKnee(Vector2 hip, Vector2 toe, float side, Vector2 lengths)
        {
            // Two fixed-length links bend towards the front when the toe is planted.
            Vector2 offset = toe - hip;
            float distance = offset.magnitude;
            Vector2 axis = offset / distance;
            float along = (lengths.x * lengths.x - lengths.y * lengths.y + distance * distance) / (2f * distance);
            float height = Mathf.Sqrt(Mathf.Max(0f, lengths.x * lengths.x - along * along));
            return hip + axis * along + Vector2.Perpendicular(axis) * (height * side);
        }

        private static float SpiderEase(float t) => Mathf.SmoothStep(0f, 1f, t);

        private void HideSpiderAnchorArtwork()
        {
            spiderAnchorArtworkSettled = false;
            if (spiderAnchorArtwork == null) return;
            spiderAnchorArtwork.Hide();
            if (spiderAnchorVisualOffset == Vector2.zero && spiderAnchorVisualRotation == 0f) return;
            spiderAnchorVisualOffset = Vector2.zero;
            spiderAnchorVisualRotation = 0f;
            ApplyChassisVisualOffsets();
        }

        // Share the mechanical arm sprites, with a hollow pointed end in place of the grasping hand.
        private sealed class SpiderAnchorArtwork
        {
            private readonly List<Vector3> vertices = new(256);
            private readonly List<Color> colors = new(256);
            private readonly List<int> triangles = new(480);
            private readonly Mesh mesh;
            private readonly MeshRenderer renderer;
            private readonly Material material;
            private readonly SpriteRenderer[] bodyLinks = new SpriteRenderer[2], footLinks = new SpriteRenderer[2];
            private readonly Vector2 widthScales;
            private readonly Color pointColor;
            private readonly Color pin = Gray(30), contact = Gray(206);
            private readonly float spikeHalfWidth, spikeStroke;
            private float radius;
            public Vector2 LinkLengths { get; }

            public SpiderAnchorArtwork(Transform parent, Shader shader, int sortingLayer, Material spriteMaterial,
                RobotArmController armController)
            {
                var view = new GameObject("Spider Anchor Legs") { hideFlags = HideFlags.DontSave, layer = parent.gameObject.layer };
                view.transform.SetParent(parent, false);
                view.transform.localPosition = new Vector3(0f, 0f, .005f);
                var arms = armController.GetAnchorArtwork();
                widthScales = arms.WidthScales;
                LinkLengths = arms.Lengths;
                pointColor = QualitySettings.activeColorSpace == ColorSpace.Linear ? arms.Upper.color.linear : arms.Upper.color;
                float distalWidth = arms.Upper.sprite.bounds.size.x * widthScales.y;
                spikeHalfWidth = .20f * distalWidth;
                spikeStroke = .10f * distalWidth;
                for (int i = 0; i < bodyLinks.Length; i++)
                {
                    bodyLinks[i] = CreateLink(view.transform, arms.Lower, spriteMaterial, sortingLayer, -4, "Anchor body link");
                    footLinks[i] = CreateLink(view.transform, arms.Upper, spriteMaterial, sortingLayer, -3, "Anchor shaft");
                }
                mesh = new Mesh { name = "Spider Anchor Leg Mesh", hideFlags = HideFlags.DontSave };
                mesh.MarkDynamic();
                view.AddComponent<MeshFilter>().sharedMesh = mesh;
                material = new Material(shader) { name = "Spider Anchor Leg Material", hideFlags = HideFlags.DontSave };
                renderer = view.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.sortingLayerID = sortingLayer;
                renderer.sortingOrder = -2;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;
            }

            private static SpriteRenderer CreateLink(Transform parent, SpriteRenderer source, Material spriteMaterial,
                int sortingLayer, int sortingOrder, string name)
            {
                var link = new GameObject(name, typeof(SpriteRenderer)) { layer = parent.gameObject.layer };
                link.transform.SetParent(parent, false);
                var sprite = link.GetComponent<SpriteRenderer>();
                sprite.sprite = source.sprite;
                sprite.color = source.color;
                sprite.sharedMaterial = spriteMaterial;
                sprite.sortingLayerID = sortingLayer;
                sprite.sortingOrder = sortingOrder;
                sprite.enabled = false;
                return sprite;
            }

            private static Color Gray(byte tone)
            {
                Color srgb = new Color32(tone, tone, tone, 255);
                return QualitySettings.activeColorSpace == ColorSpace.Linear ? srgb.linear : srgb;
            }

            public void Begin(float bodyRadius)
            {
                radius = bodyRadius;
                vertices.Clear();
                colors.Clear();
                triangles.Clear();
            }

            public void Leg(float side, Vector2 hip, Vector2 knee, Vector2 toe, float width, float height, bool planted, float impact)
            {
                if (planted)
                {
                    Color markedGround = pin;
                    markedGround.a = .62f;
                    Disc(toe, new Vector2(.105f, .080f), markedGround);
                }
                else if (height > .015f)
                {
                    Color shadow = pin;
                    shadow.a = .42f * (1f - height);
                    Disc(toe + Vector2.down * height, new Vector2(.09f, .04f), shadow);
                }
                int index = side < 0f ? 0 : 1;
                Vector2 spikeBase = Vector2.Lerp(knee, toe, .81f);
                PoseLink(bodyLinks[index], hip, knee, -side * widthScales.x * width);
                PoseLink(footLinks[index], knee, spikeBase, -side * widthScales.y * width);
                Vector2 shaftAxis = (toe - knee).normalized;
                float stroke = spikeStroke * width / radius;
                Vector2 spikeEdge = Vector2.Perpendicular(shaftAxis) * (spikeHalfWidth * width / radius);
                Vector2 overlap = spikeBase - shaftAxis * stroke;
                Stroke(overlap - spikeEdge, toe, stroke, pointColor);
                Stroke(overlap + spikeEdge, toe, stroke, pointColor);

                if (impact >= 1f) return;
                Color mark = contact;
                mark.a = .68f * (1f - impact) * (1f - impact);
                for (int i = 0; i < 7; i++)
                {
                    float angle = i * (2f * Mathf.PI / 7f) + .4f;
                    var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    float spread = .11f + impact * (.27f + .04f * (i % 3));
                    Stroke(toe + direction * spread, toe + direction * (spread + .046f), .021f, mark);
                }
            }

            private void PoseLink(SpriteRenderer sprite, Vector2 start, Vector2 end, float widthScale)
            {
                Vector2 axis = end - start;
                sprite.transform.localPosition = start * radius;
                sprite.transform.localRotation = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.up, axis));
                sprite.transform.localScale = new Vector3(widthScale, axis.magnitude * radius / sprite.sprite.bounds.max.y, 1f);
                sprite.enabled = true;
            }

            private void Stroke(Vector2 start, Vector2 end, float width, Color color)
            {
                Vector2 side = Vector2.Perpendicular((end - start).normalized) * (width * .5f);
                int first = vertices.Count;
                Vertex(start - side, color);
                Vertex(end - side, color);
                Vertex(end + side, color);
                Vertex(start + side, color);
                Fan(first, 4);
            }

            private void Disc(Vector2 center, Vector2 radii, Color color)
            {
                const int count = 12;
                int first = vertices.Count;
                for (int i = 0; i < count; i++)
                {
                    float angle = i * (2f * Mathf.PI / count);
                    Vertex(center + new Vector2(Mathf.Cos(angle) * radii.x, Mathf.Sin(angle) * radii.y), color);
                }
                Fan(first, count);
            }

            private void Vertex(Vector2 position, Color color)
            {
                vertices.Add(position * radius);
                colors.Add(color);
            }

            private void Fan(int first, int count)
            {
                for (int i = 1; i < count - 1; i++)
                {
                    triangles.Add(first);
                    triangles.Add(first + i);
                    triangles.Add(first + i + 1);
                }
            }

            public void Draw()
            {
                mesh.Clear(false);
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
                mesh.SetTriangles(triangles, 0);
                renderer.enabled = true;
            }

            public void Hide()
            {
                if (!renderer.enabled) return;
                renderer.enabled = false;
                for (int i = 0; i < bodyLinks.Length; i++)
                {
                    bodyLinks[i].enabled = false;
                    footLinks[i].enabled = false;
                }
            }

            public void Dispose()
            {
                Destroy(mesh);
                Destroy(material);
            }
        }
    }
}
