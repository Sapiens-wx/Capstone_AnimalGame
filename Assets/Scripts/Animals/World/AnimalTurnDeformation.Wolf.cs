using System;
using UnityEngine;

namespace AnimalGame.Animals
{
    public sealed partial class AnimalTurnDeformation
    {
        private const float GroundSpeedDeadZone = .05f;
        private const float GaitBlendSeconds = .2f;
        private const float RetreatShiverHertz = 11f;
        private const float WolfTurnLagLimit = 22f;
        private const double WolfTailFollowTimeSeconds = .095;
        private const float WolfTurnTravelSeconds = .105f;
        private const float WolfTurnBlendSeconds = .055f;
        private const float WeightedTurnTravelSeconds = .18f;
        private const float WeightedTurnBlendSeconds = .08f;
        private static readonly int StrokeEnabledId = Shader.PropertyToID("_StrokeEnabled");
        private static readonly int StrokeWeights0Id = Shader.PropertyToID("_StrokeWeights0");
        private static readonly int StrokeWeights1Id = Shader.PropertyToID("_StrokeWeights1");
        private static readonly int StrokeRectId = Shader.PropertyToID("_StrokeRect");
        private static readonly int StrokeInkRectId = Shader.PropertyToID("_StrokeInkRect");
        private static readonly int StrokeInkSpreadId = Shader.PropertyToID("_StrokeInkSpread");
        private static readonly int StrokeFlipId = Shader.PropertyToID("_StrokeFlip");
        private static readonly int StrokeGridId = Shader.PropertyToID("_StrokeGrid");
        private static readonly int StrokeTurnCurveId = Shader.PropertyToID("_StrokeTurnCurve");
        private static readonly int StrokeRowsXId = Shader.PropertyToID("_StrokeRowsX");
        private static readonly int StrokeRowsYId = Shader.PropertyToID("_StrokeRowsY");

        private float gaitPhase;
        private float gallopPhase;
        private float gaitAmount;
        private float gaitRun;
        private float retreatBlend;
        private float retreatShiverPhase;
        private double wolfTailHeading;
        private double wolfTurnStartHeading;
        private float wolfTurnSweep;
        private float wolfTurnTimingScale = 1f;
        private Vector4[] strokeRowsX;
        private Vector4[] strokeRowsY;
        private Matrix4x4[] wolfTurnMap;
        private double wolfMotionTime, wolfSwishPhase;
        private float WolfWalkMix => Mathf.SmoothStep(0f, 1f, gaitAmount);
        private float WolfRunMix => WolfWalkMix * Mathf.SmoothStep(0f, 1f, gaitRun);
        private float WolfSwishRate => .53f + .13f * WolfWalkMix + .39f * WolfRunMix;
        private bool UsesWeightedTurn => strokeRig.PounceLayers == null;
        private float WolfTurnTravelTime => (UsesWeightedTurn ? WeightedTurnTravelSeconds : WolfTurnTravelSeconds) * wolfTurnTimingScale;
        private float TurnBlendTime => (UsesWeightedTurn ? WeightedTurnBlendSeconds : WolfTurnBlendSeconds) * wolfTurnTimingScale;

        private void AdvanceWolfTail(double previousFollowing, float deltaTime)
        {
            double followTime = WolfTailFollowTimeSeconds * wolfTurnTimingScale;
            double decay = Math.Exp(-deltaTime / followTime);
            double rampLag = (followingHeading - previousFollowing) * followTime / deltaTime;
            wolfTailHeading = followingHeading - rampLag + (wolfTailHeading - previousFollowing + rampLag) * decay;
        }

        private void AdvanceWolfTurnSweep(double headingStep, float deltaTime)
        {
            bool turning = Math.Abs(headingStep) > .001 || Mathf.Abs(bendDegrees) > .01f
                || Math.Abs(wolfTailHeading - followingHeading) > .01;
            if (turning && wolfTurnSweep == 0f)
            {
                wolfTurnStartHeading = continuousHeading - headingStep;
                // Choose the timing from the intended turn before the head moves
                // far enough to tell a small correction from a sharp turn.
                wolfTurnTimingScale = 1f;
                if (agent?.Motor != null && agent.Motor.TryGetDesiredFacingAngle(out float targetAngle))
                {
                    float extent = Mathf.Abs(Mathf.DeltaAngle((float)wolfTurnStartHeading, targetAngle));
                    wolfTurnTimingScale = Mathf.SmoothStep(UsesWeightedTurn ? .6f : .22f, 1f,
                        Mathf.InverseLerp(AnimalMotor.ShallowTurnDegrees, 70f, extent));
                }
            }
            wolfTurnSweep = turning
                ? Mathf.Min(wolfTurnSweep + deltaTime, WolfTurnTravelTime + TurnBlendTime)
                : 0f;
        }

        private float WolfTurnReveal(float depth)
            => Mathf.SmoothStep(0f, 1f, (wolfTurnSweep - depth * WolfTurnTravelTime) / TurnBlendTime);

        private void AdvanceWolfGait(float deltaTime)
        {
            float targetGait = 0f;
            float targetRetreat = 0f;
            var motor = agent?.Motor;
            var config = agent?.Config;
            float blendStep = deltaTime / GaitBlendSeconds;
            if (motor != null && config != null && !motor.IsDisplaced && !motor.IsAerialMovement
                && !motor.IsPerchedMovement && motor.CurrentSpeedMetersPerSecond > GroundSpeedDeadZone)
            {
                float walkSpeed = Mathf.Max(config.DailyMoveSpeedMetersPerSecond, GroundSpeedDeadZone + .01f);
                float runSpeed = Mathf.Max(config.FleeSpeedMetersPerSecond, walkSpeed + .01f);
                float speed = motor.CurrentSpeedMetersPerSecond;
                targetGait = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(GroundSpeedDeadZone, walkSpeed, speed));
                float targetRun = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(walkSpeed, runSpeed, speed));
                gaitRun = Mathf.MoveTowards(gaitRun, targetRun, blendStep);
                if (agent.CurrentState == AnimalState.Curious && motor.IsFacingLocked)
                    targetRetreat = 1f;
            }

            retreatBlend = Mathf.MoveTowards(retreatBlend, targetRetreat, blendStep);
            retreatShiverPhase = retreatBlend > 0f
                ? Mathf.Repeat(retreatShiverPhase + RetreatShiverHertz * deltaTime, 1f) : 0f;
            gaitAmount = Mathf.MoveTowards(gaitAmount, targetGait, blendStep);
            if (gaitAmount <= 0f)
            {
                gaitPhase = gallopPhase = gaitRun = 0f;
                return;
            }

            float cyclesPerSecond = Mathf.Lerp(1.6f, 3.5f, gaitRun) * Mathf.Lerp(.35f, 1f, gaitAmount);
            float phaseStep = cyclesPerSecond * deltaTime;
            gaitPhase = Mathf.Repeat(gaitPhase + phaseStep, 1f);
            gallopPhase = Mathf.Repeat(gallopPhase + phaseStep * strokeRig.GallopFrequencyScale, 1f);
        }

        private void ApplyWolfStrokePose(SpriteRenderer renderer)
        {
            SpriteMesh mesh = binding.Mesh;
            WolfStrokeRig rig = mesh.Rig;
            strokeRowsX ??= new Vector4[WolfStrokeRig.InfluenceCount];
            strokeRowsY ??= new Vector4[WolfStrokeRig.InfluenceCount];
            bool posed = gaitAmount > 0f || retreatBlend > 0f || Mathf.Abs(bendDegrees) > .0001f
                || Math.Abs(wolfTailHeading - followingHeading) > .0001;
            for (int i = 0; i < WolfStrokeRig.InfluenceCount; i++)
            {
                strokeRowsX[i] = new Vector4(1f, 0f, 0f, 0f);
                strokeRowsY[i] = new Vector4(0f, 1f, 0f, 0f);
            }

            Vector3 flip = new Vector3(renderer.flipX ? -1f : 1f, renderer.flipY ? -1f : 1f, 1f);
            var motor = agent?.Motor;
            bool layered = rig.PounceLayers != null && (motor == null ||
                !(motor.IsDisplaced || motor.IsAerialMovement || motor.IsPerchedMovement));
            float pounce = layered ? gaitAmount * gaitRun : 0f;
            Matrix4x4 retreatMap = posed
                ? BuildWolfStrokePose(renderer, mesh, flip, pounce, revealByStroke: !layered) : Matrix4x4.identity;
            if (layered && mesh.Pounce == null)
                mesh.Pounce = CreatePounceSprite(rig.PounceLayers);
            Sprite target = layered ? mesh.Pounce : mesh.Runtime;
            if (renderer.sprite != target)
                renderer.sprite = target;

            const int columns = WolfStrokeRig.GridColumns;
            const int rows = WolfStrokeRig.GridRows;
            Vector4 turnCurve = rig.PounceLayers == null && posed ? WeightedTurnCurve(mesh.Source, flip) : Vector4.zero;
            renderer.GetPropertyBlock(binding.Properties);
            binding.Properties.SetFloat(StrokeEnabledId, layered ? 2f : 1f);
            binding.Properties.SetVector(StrokeFlipId, new Vector4(flip.x, flip.y, 0f, 0f));
            binding.Properties.SetTexture(StrokeWeights0Id, rig.Weights0);
            binding.Properties.SetTexture(StrokeWeights1Id, rig.Weights1);
            binding.Properties.SetVector(StrokeRectId, StrokeCoordinates(mesh.Source));
            binding.Properties.SetVector(StrokeInkRectId, rig.PounceLayers == null
                ? GetInkTextureRect(mesh.Source) : Vector4.zero);
            binding.Properties.SetFloat(StrokeInkSpreadId, rig.InkSpreadMultiplier);
            binding.Properties.SetVector(StrokeGridId, new Vector4(columns, rows, 1f / (columns + 1), 1f / (rows + 1)));
            binding.Properties.SetVector(StrokeTurnCurveId, turnCurve);
            binding.Properties.SetVectorArray(StrokeRowsXId, strokeRowsX);
            binding.Properties.SetVectorArray(StrokeRowsYId, strokeRowsY);
            if (layered)
            {
                // Pose the brushstrokes in the wolf's forward frame first. Then carry each
                // finished stroke through its own turn/retreat transform, including flips.
                bool turning = retreatBlend > 0f || Mathf.Abs(bendDegrees) > .0001f
                    || Math.Abs(wolfTailHeading - followingHeading) > .0001;
                if (turning)
                {
                    wolfTurnMap ??= new Matrix4x4[WolfStrokeRig.InfluenceCount];
                    for (int ink = 0; ink < wolfTurnMap.Length; ink++)
                        wolfTurnMap[ink] = StrokeMatrix(ink);
                    BuildWolfStrokePose(renderer, mesh, flip, pounce, true);
                    for (int ink = 0; ink < wolfTurnMap.Length; ink++)
                        wolfTurnMap[ink] = RemoveWalkingPose(wolfTurnMap[ink], strokeRowsX[ink], strokeRowsY[ink]);
                }
                ApplyPounce(renderer, mesh, flip, pounce, turning ? wolfTurnMap : null, retreatMap);
            }
            else if (posed)
                SetStrokeBounds(renderer, mesh, flip, turnCurve);
            else
                SetStraightBounds(renderer);
            renderer.SetPropertyBlock(binding.Properties);
        }

        private Matrix4x4 StrokeMatrix(int ink)
        {
            Matrix4x4 m = Matrix4x4.identity;
            Vector4 x = strokeRowsX[ink], y = strokeRowsY[ink];
            m.SetRow(0, new Vector4(x.x, x.y, 0f, x.z));
            m.SetRow(1, new Vector4(y.x, y.y, 0f, y.z));
            return m;
        }

        // Remove the straight stride from the combined transform. Both are planar affine maps.
        private static Matrix4x4 RemoveWalkingPose(Matrix4x4 posed, Vector4 x, Vector4 y)
        {
            float det = x.x * y.y - x.y * y.x;
            float xx = (posed.m00 * y.y - posed.m01 * y.x) / det;
            float xy = (posed.m01 * x.x - posed.m00 * x.y) / det;
            float yx = (posed.m10 * y.y - posed.m11 * y.x) / det;
            float yy = (posed.m11 * x.x - posed.m10 * x.y) / det;
            posed.SetRow(0, new Vector4(xx, xy, 0f, posed.m03 - xx * x.z - xy * y.z));
            posed.SetRow(1, new Vector4(yx, yy, 0f, posed.m13 - yx * x.z - yy * y.z));
            return posed;
        }

        private Matrix4x4 BuildWolfStrokePose(SpriteRenderer renderer, SpriteMesh mesh, Vector3 flip, float pounce,
            bool straight = false, bool revealByStroke = false)
        {
            Matrix4x4 mirror = Matrix4x4.Scale(flip);
            Matrix4x4 rendererToVisual = visualRoot.worldToLocalMatrix * renderer.localToWorldMatrix;
            Matrix4x4 visualToRenderer = renderer.worldToLocalMatrix * visualRoot.localToWorldMatrix;
            Matrix4x4 toVisual = rendererToVisual * mirror;
            Matrix4x4 toRenderer = mirror * visualToRenderer;
            Matrix4x4 visualMirror = toVisual * visualToRenderer;
            Vector2 head = visualMirror.MultiplyPoint3x4(headAnchor);
            Vector2 tail = visualMirror.MultiplyPoint3x4(tailAnchor);
            Vector2 bodyAxis = (head - tail).normalized;
            float length = Vector2.Distance(head, tail);
            Vector2 bodyCenter = (head + tail) * .5f;
            Matrix4x4 retreatMap = Matrix4x4.identity;
            if (retreatBlend > 0f && !straight)
            {
                // Apply retreat after the stroke poses so it only changes their
                // position along the body axis, even while they are turning.
                float compression = -.14f * retreatBlend;
                float shiver = Mathf.Sin(retreatShiverPhase * (2f * Mathf.PI)) * (.005f * length * retreatBlend);
                Matrix4x4 retreat = StretchAround(bodyCenter, bodyAxis, compression);
                retreat.m03 += bodyAxis.x * shiver;
                retreat.m13 += bodyAxis.y * shiver;
                toRenderer *= retreat;
                retreatMap = toRenderer * toVisual;
            }
            float turnLag = straight ? 0f : Mathf.Clamp(bendDegrees, -WolfTurnLagLimit, WolfTurnLagLimit);
            float turnRadians = turnLag * Mathf.Deg2Rad;
            float twist = turnRadians * 2.1f;
            float turnAmount = Mathf.Abs(turnLag) / WolfTurnLagLimit;
            float tailDelay = straight ? 0f : Mathf.Clamp((float)(wolfTailHeading - followingHeading) / 6f, -2f, 2f) * Mathf.Deg2Rad;
            const float torsoTurnWeight = .45f;
            float torsoTurn = twist * torsoTurnWeight;
            Vector2 bodySide = new Vector2(-bodyAxis.y, bodyAxis.x);
            // The trailing pose bends opposite the heading change. Classify the
            // inside using the mirrored pivots so this works for flipped sprites.
            Vector2 insideSide = bodySide * -Mathf.Sign(turnRadians);
            float insideBand = Mathf.Max(.0001f, .045f * length);
            float spreadBand = Mathf.Max(.0001f, .13f * length);
            Vector2 turnSway = bodySide * (Mathf.Sin(twist) * length * .015f);

            float stridePhase = gaitPhase * (2f * Mathf.PI);
            WolfStrokeRig rig = mesh.Rig;
            float runMix = WolfRunMix;
            float runPhase = gallopPhase * (2f * Mathf.PI);
            float runStretch = rig.GallopBodyStretch * runMix;
            float runSpread = rig.GallopStrokeSpread * runMix;
            // Apply the length change before the turn, so it follows the animal's body axis.
            Matrix4x4 posedToVisual = runStretch > 0f
                ? StretchAround(bodyCenter, bodyAxis, Mathf.Cos(runPhase) * runStretch) * toVisual
                : toVisual;
            float torsoReveal = revealByStroke ? WolfTurnReveal(.5f) : 1f;
            SetStrokeRows(0, posedToVisual, toRenderer, head, head, bodyAxis, torsoTurn * torsoReveal, 0f);

            Sprite sprite = mesh.Source;
            float walk = gaitAmount - pounce;
            const float yaw = 4f * Mathf.Deg2Rad;
            const float stretch = .03f;
            float travel = .015f * length;
            float spreadDistance = .045f * length * turnAmount;
            var strokes = rig.Strokes;
            int strokeCount = Mathf.Min(strokes.Count, WolfStrokeRig.InfluenceCount - 1);
            for (int i = 0; i < strokeCount; i++)
            {
                var stroke = strokes[i];
                Vector2 pivotPixels = Vector2.Scale(stroke.Pivot, sprite.rect.size) - sprite.pivot;
                Vector2 pivot = toVisual.MultiplyPoint3x4(pivotPixels / sprite.pixelsPerUnit);
                Vector2 axis = ((Vector2)toVisual.MultiplyVector(stroke.Axis)).normalized;
                float cycle = stridePhase + stroke.Phase * (2f * Mathf.PI);
                float wave = Mathf.Sin(cycle);
                float offset = Mathf.Cos(cycle);
                float motion = walk * stroke.MotionWeight;
                float relativeLag = stroke.TurnWeight - torsoTurnWeight;
                float followTail = Mathf.SmoothStep(0f, 1f, (stroke.TurnWeight - .18f) / .82f);
                float trailingTurn = tailDelay * followTail;
                float headLead = (1f - Mathf.SmoothStep(0f, 1f, stroke.TurnWeight / .4f)) * (turnRadians * (3f / WolfTurnLagLimit));
                float localTurn = torsoTurn + twist * relativeLag * .32f + trailingTurn - headLead;
                Vector2 pivotFromHead = pivot - head;
                float sideOfTurn = Vector2.Dot(pivotFromHead, insideSide) / insideBand;
                float compression = .13f * Mathf.SmoothStep(0f, 1f, sideOfTurn) * stroke.TurnCompressionWeight;
                float extension = .03f * Mathf.SmoothStep(0f, 1f, -sideOfTurn) * stroke.TurnStretchWeight;
                float reveal = revealByStroke ? WolfTurnReveal(1f - stroke.Pivot.y) : 1f;
                float axialScale = (1f + wave * stretch * motion) * (1f + (extension - compression) * turnAmount * reveal);
                float side = Mathf.Clamp(Vector2.Dot(pivotFromHead, bodySide) / spreadBand, -1f, 1f);
                Vector2 spread = bodySide * (side * spreadDistance);
                Vector2 turningPivot = head + RotateStroke(pivotFromHead, torsoTurn + trailingTurn * .08f)
                    + turnSway * relativeLag + spread;
                Vector2 movedPivot = Vector2.LerpUnclamped(pivot, turningPivot, reveal) + bodyAxis * (offset * travel * motion);
                float angle = localTurn * reveal + wave * yaw * motion;
                if (runSpread > 0f)
                {
                    // Both sides open together. Strokes further back follow a little later.
                    float depth = 1f - stroke.Pivot.y;
                    float opening = Mathf.Sin(runPhase - depth * 1.2f);
                    float distanceFromCenter = Vector2.Dot(pivot - bodyCenter, bodySide);
                    float spreadScale = runSpread * opening * Mathf.Lerp(.5f, 1f, depth);
                    movedPivot += RotateStroke(bodySide, angle) * (distanceFromCenter * spreadScale);
                }
                SetStrokeRows(i + 1, posedToVisual, toRenderer, pivot, movedPivot, axis, angle, axialScale - 1f);
            }
            return retreatMap;
        }

        private void SetStrokeRows(int index, Matrix4x4 toVisual, Matrix4x4 toRenderer,
            Vector2 pivot, Vector2 movedPivot, Vector2 axis, float angle, float stretch)
        {
            Vector2 x = RotateStroke(StretchAlong(Vector2.right, axis, stretch), angle);
            Vector2 y = RotateStroke(StretchAlong(Vector2.up, axis, stretch), angle);
            Vector2 offset = movedPivot - x * pivot.x - y * pivot.y;
            var pose = Matrix4x4.identity;
            pose.m00 = x.x;
            pose.m10 = x.y;
            pose.m01 = y.x;
            pose.m11 = y.y;
            pose.m03 = offset.x;
            pose.m13 = offset.y;

            Matrix4x4 local = toRenderer * pose * toVisual;
            strokeRowsX[index] = new Vector4(local.m00, local.m01, local.m03, 0f);
            strokeRowsY[index] = new Vector4(local.m10, local.m11, local.m13, 0f);
        }

        private static Vector2 StretchAlong(Vector2 point, Vector2 axis, float amount)
            => point + axis * (Vector2.Dot(point, axis) * amount);

        private static Matrix4x4 StretchAround(Vector2 center, Vector2 axis, float amount)
        {
            Vector2 x = StretchAlong(Vector2.right, axis, amount);
            Vector2 y = StretchAlong(Vector2.up, axis, amount);
            Vector2 shift = center - StretchAlong(center, axis, amount);
            var transform = Matrix4x4.identity;
            transform.SetRow(0, new Vector4(x.x, y.x, 0f, shift.x));
            transform.SetRow(1, new Vector4(x.y, y.y, 0f, shift.y));
            return transform;
        }

        private static Vector2 RotateStroke(Vector2 value, float angle)
        {
            float cosine = Mathf.Cos(angle);
            float sine = Mathf.Sin(angle);
            return new Vector2(cosine * value.x - sine * value.y, sine * value.x + cosine * value.y);
        }

        private static Vector4 StrokeCoordinates(Sprite sprite)
        {
            Rect rect = sprite.rect;
            return new Vector4(sprite.pixelsPerUnit / rect.width, sprite.pixelsPerUnit / rect.height,
                sprite.pivot.x / rect.width, sprite.pivot.y / rect.height);
        }

        private static Vector4 GetInkTextureRect(Sprite sprite)
        {
            Rect rect = sprite.rect;
            Vector2 texel = sprite.texture.texelSize;
            return new Vector4((rect.xMin + .5f) * texel.x, (rect.yMin + .5f) * texel.y,
                (rect.xMax - .5f) * texel.x, (rect.yMax - .5f) * texel.y);
        }

        private static float[] ReadStrokeWeights(SpriteMesh mesh)
        {
            var first = mesh.Rig.Weights0.GetPixels32();
            var second = mesh.Rig.Weights1.GetPixels32();
            Vector4 coordinates = StrokeCoordinates(mesh.Source);
            const int columns = WolfStrokeRig.GridColumns;
            const int rows = WolfStrokeRig.GridRows;
            const int count = WolfStrokeRig.InfluenceCount;
            var weights = new float[mesh.Vertices.Length * count];
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                Vector2 p = mesh.Vertices[i];
                int x = Mathf.FloorToInt(Mathf.Clamp01(p.x * coordinates.x + coordinates.z) * columns + .5f);
                int y = Mathf.FloorToInt(Mathf.Clamp01(p.y * coordinates.y + coordinates.w) * rows + .5f);
                int texel = y * (columns + 1) + x;
                Color32 a = first[texel];
                Color32 b = second[texel];
                int start = i * count;
                int sum = a.r + a.g + a.b + a.a + b.r + b.g + b.b + b.a;
                if (sum == 0)
                {
                    weights[start] = 1f;
                    continue;
                }

                float inverseSum = 1f / sum;
                weights[start] = a.r * inverseSum;
                weights[start + 1] = a.g * inverseSum;
                weights[start + 2] = a.b * inverseSum;
                weights[start + 3] = a.a * inverseSum;
                weights[start + 4] = b.r * inverseSum;
                weights[start + 5] = b.g * inverseSum;
                weights[start + 6] = b.b * inverseSum;
                weights[start + 7] = b.a * inverseSum;
            }
            return weights;
        }

        private Vector4 WeightedTurnCurve(Sprite sprite, Vector3 flip)
        {
            float height = sprite.rect.height / sprite.pixelsPerUnit;
            float head = height - sprite.pivot.y / sprite.pixelsPerUnit;
            float tailLag = Mathf.Clamp((float)(wolfTailHeading - continuousHeading), -35f, 35f);
            float sidewaysScale = height * flip.x * flip.y;
            float torsoOffset = sidewaysScale * .55f * Mathf.Sin(bendDegrees * Mathf.Deg2Rad);
            float tailOffset = sidewaysScale * .5f * Mathf.Sin(tailLag * Mathf.Deg2Rad);
            return new Vector4(head, 1f / height, torsoOffset, tailOffset);
        }

        // Curve the weighted pose by depth. The head stays anchored and the aft
        // sections follow the delayed headings of the torso and tail.
        private static float WeightedTurnOffset(float y, Vector4 curve)
        {
            float depth = Mathf.Clamp01((curve.x - y) * curve.y);
            return depth * depth * Mathf.LerpUnclamped(curve.z, curve.w, depth);
        }

        private void SetStrokeBounds(SpriteRenderer renderer, SpriteMesh mesh, Vector3 flip, Vector4 turnCurve)
        {
            Vector2 minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            const int count = WolfStrokeRig.InfluenceCount;
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                Vector4 rowX = Vector4.zero;
                Vector4 rowY = Vector4.zero;
                int start = i * count;
                for (int j = 0; j < count; j++)
                {
                    float weight = mesh.Weights[start + j];
                    rowX += strokeRowsX[j] * weight;
                    rowY += strokeRowsY[j] * weight;
                }

                Vector2 p = mesh.Vertices[i];
                float y = rowY.x * p.x + rowY.y * p.y + rowY.z;
                float x = rowX.x * p.x + rowX.y * p.y + rowX.z;
                Vector2 deformed = new Vector2((x + WeightedTurnOffset(y, turnCurve)) * flip.x, y * flip.y);
                minimum = Vector2.Min(minimum, deformed);
                maximum = Vector2.Max(maximum, deformed);
            }

            var bounds = new Bounds();
            bounds.SetMinMax(minimum, maximum);
            bounds.Expand(new Vector3(.0002f, .0002f, .01f));
            renderer.localBounds = bounds;
        }
    }
}
