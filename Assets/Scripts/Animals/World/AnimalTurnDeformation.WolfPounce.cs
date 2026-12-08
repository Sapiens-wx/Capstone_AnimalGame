using UnityEngine;

namespace AnimalGame.Animals
{
    public sealed partial class AnimalTurnDeformation
    {
        // The study uses top-left art pixels and a 0.76-unit clock. The motor's
        // normalized gallop phase supplies time, including on acceleration.
        private const float PouncePeriod = .76f;
        private const float ForeTravel = 84f;
        private const float ForeSideTravelScale = .9f;
        private const float HipStart = .48f;
        private const int PounceSections = WolfStrokeRig.RibbonSections;
        private const int PounceParts = 10; // torso, two shoulder joins, seven ink strokes
        private static readonly int PounceRowsId = Shader.PropertyToID("_PounceRows");
        private static readonly int PounceUvId = Shader.PropertyToID("_PounceUv");

        private Vector4[] pounceRows;
        private static readonly Vector4[] PounceUv = MakePounceUv();
        private MarkStretch[] pounceMarks;

        private struct ForeStroke
        {
            public float Out, Forward, RootOut, Extension;

            public Vector2 Move(Vector2 p, bool right)
            {
                float top = right ? 86.5f : 70.5f;
                float height = right ? 82f : 54f;
                float u = Mathf.Clamp01((p.y - top) / height);
                float outward = Mathf.Lerp(Out, RootOut, u) + .13f * Out * Mathf.Sin(Mathf.PI * u);
                return new Vector2(p.x + (right ? outward : -outward) * ForeSideTravelScale,
                    p.y - Forward + (p.y - top) * Extension);
            }
        }

        private struct MarkStretch
        {
            public Vector2 Pivot, Axis;
            public float Broad, Axial, AnchorY;

            public Vector2 Move(Vector2 p, float aspect)
            {
                Vector2 d = p - Pivot;
                Vector2 physical = new Vector2(d.x * aspect, d.y * (1f + Broad));
                Vector2 along = Axis * (Vector2.Dot(physical, Axis) * Axial);
                return p + new Vector2(along.x / aspect, (p.y - AnchorY) * Broad + along.y);
            }
        }

        private struct PouncePose
        {
            public ForeStroke Left, Right;
            public float Head, Hip, Tail, Center, Waist, Aspect, UnitsPerPixel;
            public Vector2 TailCarry, Origin;
        }

        private static float Ease(float t, float a, float b)
            => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        private static float Pulse(float t, float start, float peak, float release, float end)
        {
            float rise = .5f - .5f * Mathf.Cos(Mathf.PI * Mathf.InverseLerp(start, peak, t));
            float fall = .5f + .5f * Mathf.Cos(Mathf.PI * Mathf.InverseLerp(release, end, t));
            return 2f * rise * fall - 1f;
        }

        private static Vector2 Cubic(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
        {
            float s = 1f - t;
            return s * s * s * a + 3f * s * s * t * b + 3f * s * t * t * c + t * t * t * d;
        }

        private static Vector2 ForePath(float time, bool right)
        {
            float delay = right ? .012f : 0f;
            float u = Ease(time, delay, delay + .26f);
            float radius = right ? 24f : 22f;
            Vector2 crest = new Vector2(radius, 30.625f);
            Vector2 p = u < .5f
                ? Cubic(Vector2.zero, new Vector2(.42f * radius, .875f), new Vector2(radius, 12.25f), crest, u * 2f)
                : Cubic(crest, new Vector2(radius, 49f), new Vector2(.56f * radius, 78.75f),
                    new Vector2(3.2f, ForeTravel), u * 2f - 1f);
            p.x *= 1f - Ease(time, .50f, .72f);
            return p;
        }

        private static ForeStroke MakeFore(float t, bool right)
        {
            float delay = right ? .012f : 0f;
            Vector2 lead = ForePath(t, right);
            float extension = (right ? .38f : .40f) * Ease(t, delay, delay + .26f) * (1f - Ease(t, HipStart, .69f));
            return new ForeStroke { Out = lead.x, Forward = lead.y, Extension = extension,
                RootOut = .71f * ForePath(t - .026f, right).x + 7.2f * extension / .40f };
        }

        private PouncePose SamplePounce(SpriteMesh mesh, float aspect)
        {
            var rig = mesh.Rig;
            Vector2 spritePivot = mesh.Source.pivot;
            pounceMarks ??= new MarkStretch[WolfStrokeRig.InfluenceCount];
            float t = gallopPhase * PouncePeriod;
            float hipClock = HipStart + (t - HipStart) * 1.25f;
            float tailClock = .52f + (t - .50f) * 1.25f;
            float fore = Pulse(t, .005f, .285f, HipStart, .72f);
            float rear = .20f * fore + .80f * Pulse(hipClock, HipStart, .59f, .608f, .742f);
            float tip = .14f * fore + .86f * Pulse(tailClock, .515f, .644f, .663f, .758f);
            var pose = new PouncePose
            {
                Left = MakeFore(t, false), Right = MakeFore(t, true), Aspect = aspect,
                Head = 70f * Ease(t, .04f, .30f) + 14f * Ease(t, HipStart, .69f),
                Hip = ForeTravel * Ease(hipClock, HipStart, .66f), Tail = ForeTravel * Ease(tailClock, .52f, .73f),
                Waist = .32f * .156f * (.72f * fore + .28f * rear),
                Origin = new Vector2(spritePivot.x, mesh.Source.rect.height - spritePivot.y), UnitsPerPixel = 1f / mesh.Source.pixelsPerUnit
            };
            // Shorten only the foreleg lead over the hips. Both ends still meet at the stride seam.
            pose.Left.Forward = Mathf.LerpUnclamped(pose.Hip, pose.Left.Forward, .8f);
            pose.Right.Forward = Mathf.LerpUnclamped(pose.Hip, pose.Right.Forward, .8f);
            // Strip the net travel from the study. World displacement belongs to AnimalMotor.
            pose.Center = .38f * pose.Head + .62f * pose.Hip;
            float neck = 280f * (1f - (rig.Strokes[0].Pivot.y + rig.Strokes[1].Pivot.y) * .5f);
            float approach = 1f - Ease(t, .23f, .30f);
            for (int i = 1; i < pounceMarks.Length; i++)
            {
                if (i == 4 || i == 5) continue;
                var stroke = rig.Strokes[i - 1];
                Vector2 pivot = new Vector2(stroke.Pivot.x * 90f, (1f - stroke.Pivot.y) * 280f);
                float envelope = approach + Ease(i < 4 ? t : hipClock, HipStart, .562f);
                pounceMarks[i] = new MarkStretch
                {
                    Pivot = pivot, Axis = new Vector2(stroke.Axis.x * aspect, -stroke.Axis.y).normalized,
                    AnchorY = i < 4 ? neck : pivot.y,
                    Broad = .82f * .156f * (i < 4 ? fore : i == 6 ? rear : tip),
                    Axial = .08f * stroke.MotionWeight * stroke.RunMotionScale * envelope
                        * Mathf.Sin(2f * Mathf.PI * (gaitPhase + stroke.Phase))
                };
            }
            Vector2 joint = pounceMarks[7].Pivot;
            pose.TailCarry = pounceMarks[6].Move(joint, aspect) - joint;
            return pose;
        }

        private Vector2 PouncePoint(int ink, Vector2 p, in PouncePose pose)
        {
            if (ink == 4) return pose.Left.Move(p, false);
            if (ink == 5) return pose.Right.Move(p, true);
            if (ink == 0)
            {
                float neck = 1f - Ease(p.y, 60f, 122f);
                float pelvis = Ease(p.y, 139f, 184f);
                float stretch = neck * (p.y - pounceMarks[1].AnchorY) * pounceMarks[1].Broad
                    + (1f - neck - pelvis) * (p.y - 137f) * pose.Waist
                    + pelvis * (p.y - pounceMarks[6].Pivot.y) * pounceMarks[6].Broad;
                float band = Ease(p.y, 52f, 91f) * (1f - Ease(p.y, 126f, 173f));
                return new Vector2(p.x + (p.x - 43f) * .13f * band * (pose.Left.Out + pose.Right.Out) / 116f,
                    p.y - Mathf.Lerp(pose.Head, pose.Hip, Ease(p.y, 62f, 173f)) + stretch);
            }
            Vector2 point = pounceMarks[ink].Move(p, pose.Aspect);
            if (ink == 7) return point + pose.TailCarry - Vector2.up * pose.Tail;
            point.y -= ink == 6 ? Mathf.Lerp(pose.Hip, pose.Tail, Ease(p.y, 196f, 246f)) : pose.Head;
            return point;
        }

        private Vector2 PlaceInk(int ink, Vector2 source, in PouncePose pose, float amount)
        {
            Vector2 target = PouncePoint(ink, source, pose);
            target.y += pose.Center;
            Vector2 p = Vector2.LerpUnclamped(source, target, amount);
            p = new Vector2(p.x - pose.Origin.x, pose.Origin.y - p.y) * pose.UnitsPerPixel;
            Vector4 x = strokeRowsX[ink], y = strokeRowsY[ink];
            return new Vector2(x.x * p.x + x.y * p.y + x.z, y.x * p.x + y.y * p.y + y.z);
        }

        private static Vector4[] MakePounceUv()
        {
            var uv = new Vector4[PounceParts];
            for (int part = 0; part < PounceParts; part++)
            {
                if (part == 1 || part == 2)
                {
                    // A solid texel inside the torso supplies the two dark shoulder joins.
                    uv[part] = new Vector4(43.5f / 720f, 1f - 80.5f / 280f, 43.5f / 720f, 1f - 80.5f / 280f);
                    continue;
                }
                int ink = part == 0 ? 0 : part - 2;
                RectInt r = WolfStrokeRig.InkCrop(ink);
                uv[part] = new Vector4((90 * ink + r.xMin) / 720f, 1f - r.yMin / 280f,
                    (90 * ink + r.xMax) / 720f, 1f - r.yMax / 280f);
            }
            return uv;
        }

        // Each strip owns its triangles. A foreleg can project past the torso
        // without dragging the neighboring stroke or folding a shared sheet.
        private static Sprite CreatePounceSprite(Texture2D atlas)
        {
            Sprite sprite = Sprite.Create(atlas, new Rect(0, 0, atlas.width, atlas.height), new Vector2(.5f, .5f),
                100f, 0, SpriteMeshType.FullRect, Vector4.zero, false);
            sprite.name = "Wolf (Pounce Strokes)";
            sprite.hideFlags = HideFlags.HideAndDontSave;
            var vertices = new Vector2[PounceParts * (PounceSections + 1) * 2];
            var triangles = new ushort[PounceParts * PounceSections * 6];
            int vertex = 0, triangle = 0;
            for (int part = 0; part < PounceParts; part++)
            {
                for (int row = 0; row <= PounceSections; row++)
                {
                    float y = atlas.height * (1f - row / (float)PounceSections);
                    int a = vertex;
                    vertices[vertex++] = new Vector2((part + .25f) * atlas.width / PounceParts, y);
                    vertices[vertex++] = new Vector2((part + .75f) * atlas.width / PounceParts, y);
                    if (row == PounceSections) continue;
                    triangles[triangle++] = (ushort)a;
                    triangles[triangle++] = (ushort)(a + 1);
                    triangles[triangle++] = (ushort)(a + 2);
                    triangles[triangle++] = (ushort)(a + 1);
                    triangles[triangle++] = (ushort)(a + 3);
                    triangles[triangle++] = (ushort)(a + 2);
                }
            }
            sprite.OverrideGeometry(vertices, triangles);
            return sprite;
        }

        private static Vector4 Pair(Vector2 left, Vector2 right)
            => new Vector4(left.x, left.y, right.x, right.y);
        private static Vector2 Left(Vector4 row) => new Vector2(row.x, row.y);
        private static Vector2 Right(Vector4 row) => new Vector2(row.z, row.w);
        private static int InkRow(int ink) => (ink == 0 ? 0 : ink + 2) * (PounceSections + 1);

        // Sample the same two triangles as the shader, including points along a shoulder joint.
        private static Vector2 SampleInk(Vector4[] rows, int ink, Vector2 source)
        {
            RectInt crop = WolfStrokeRig.InkCrop(ink);
            float x = Mathf.Clamp01((source.x - crop.x) / crop.width);
            float y = Mathf.Clamp01((source.y - crop.y) / crop.height) * PounceSections;
            int row = Mathf.Min((int)y, PounceSections - 1);
            y -= row;
            float diagonal = Mathf.Max(0f, x + y - 1f);
            Vector4 a = rows[InkRow(ink) + row], b = rows[InkRow(ink) + row + 1];
            return Left(a) * (1f - x - y + diagonal) + Right(a) * (x - diagonal)
                + Left(b) * (y - diagonal) + Right(b) * diagonal;
        }

        private static Vector2 RevealTurn(Vector2 point, Matrix4x4 turned, Matrix4x4 retreat, float reveal)
        {
            if (reveal >= 1f) return turned.MultiplyPoint3x4(point);
            Vector2 resting = retreat.MultiplyPoint3x4(point);
            return reveal > 0f ? Vector2.LerpUnclamped(resting, turned.MultiplyPoint3x4(point), reveal) : resting;
        }

        private void CurlWolfTorso(in PouncePose pose, Matrix4x4 retreatMap, Vector3 flip)
        {
            float turnStrength = Mathf.SmoothStep(0f, 1f, Mathf.Abs(bendDegrees) / 18f);
            if (turnStrength < .001f) return;

            // Bring the hinge from the neck down to the hips as the turn arrives.
            float arrival = Mathf.SmoothStep(0f, 1f, wolfTurnSweep / WolfTurnTravelTime);
            Vector2 hingeArt = new Vector2(43f, Mathf.Lerp(54f, 177f, arrival));
            Matrix4x4 removeRetreat = retreatBlend > 0f ? retreatMap.inverse : Matrix4x4.identity;
            Vector2 hinge = removeRetreat.MultiplyPoint3x4(SampleInk(pounceRows, 0, hingeArt));
            float halfWidth = 0f;
            foreach (Vector4 row in pounceRows)
            {
                Vector2 left = removeRetreat.MultiplyPoint3x4(Left(row));
                Vector2 right = removeRetreat.MultiplyPoint3x4(Right(row));
                if (left.y > hinge.y) halfWidth = Mathf.Max(halfWidth, Mathf.Abs(left.x - hinge.x));
                if (right.y > hinge.y) halfWidth = Mathf.Max(halfWidth, Mathf.Abs(right.x - hinge.x));
            }

            const float curlLimit = 88f * Mathf.Deg2Rad;
            float arcLength = 140f * pose.UnitsPerPixel;
            // A quick look to the side can generate as much heading lag as a
            // long turn. Reserve the full curl for a larger heading change.
            float turnExtent = Mathf.Abs((float)(continuousHeading - wolfTurnStartHeading));
            float largeTurn = Mathf.InverseLerp(45f, 70f, turnExtent);
            float curlScale = Mathf.SmoothStep(.78f, 1f, largeTurn);
            float headCurlScale = Mathf.SmoothStep(.6f, 1f, largeTurn);
            // Keep the inside of the arc beyond every visible ribbon, even when
            // the forelegs are splayed at the peak of a running stride.
            float curvature = Mathf.Min(curlLimit * turnStrength / arcLength, .72f / Mathf.Max(.001f, halfWidth * pose.Aspect)) * curlScale;
            curvature *= -Mathf.Sign(bendDegrees) * flip.x * flip.y;

            for (int row = 0; row < pounceRows.Length; row++)
            {
                Vector4 pair = pounceRows[row];
                Vector2 left = CurlWolfPoint(removeRetreat.MultiplyPoint3x4(Left(pair)), hinge, pose.Aspect,
                    arcLength, curvature, headCurlScale);
                Vector2 right = CurlWolfPoint(removeRetreat.MultiplyPoint3x4(Right(pair)), hinge, pose.Aspect,
                    arcLength, curvature, headCurlScale);
                pounceRows[row] = Pair(retreatMap.MultiplyPoint3x4(left), retreatMap.MultiplyPoint3x4(right));
            }
        }

        private static Vector2 CurlWolfPoint(Vector2 point, Vector2 hinge, float aspect, float arcLength,
            float curvature, float headCurlScale)
        {
            float depth = point.y - hinge.y;
            if (depth <= 0f) return point;

            float arcDepth = Mathf.Min(depth, arcLength);
            float bodyDepth = headCurlScale < 1f ? Mathf.Min(arcDepth, .6f * arcLength) : arcDepth;
            float angle = curvature * bodyDepth;
            Vector2 center = CurlArcCenter(angle, curvature);
            if (bodyDepth < arcDepth)
            {
                // Begin the gentler head arc along the neck's existing tangent.
                float headCurvature = curvature * headCurlScale;
                float headAngle = headCurvature * (arcDepth - bodyDepth);
                center += RotateStroke(CurlArcCenter(headAngle, headCurvature), angle);
                angle += headAngle;
            }
            float sine = Mathf.Sin(angle), cosine = Mathf.Cos(angle);
            float lateral = (point.x - hinge.x) * aspect;
            float beyondArc = depth - arcDepth;
            float x = center.x + cosine * lateral - sine * beyondArc;
            float y = center.y + sine * lateral + cosine * beyondArc;
            return hinge + new Vector2(x / aspect, y);
        }

        private static Vector2 CurlArcCenter(float angle, float curvature)
        {
            float halfSine = Mathf.Sin(.5f * angle);
            return new Vector2(-2f * halfSine * halfSine / curvature, Mathf.Sin(angle) / curvature);
        }

        private void ApplyPounce(SpriteRenderer renderer, SpriteMesh mesh, Vector3 flip, float amount,
            Matrix4x4[] turnMap, Matrix4x4 retreatMap)
        {
            pounceRows ??= new Vector4[PounceParts * (PounceSections + 1)];
            Vector3 scale = renderer.transform.localScale;
            PouncePose pose = SamplePounce(mesh, Mathf.Abs(scale.x / scale.y));
            for (int ink = 0; ink < WolfStrokeRig.InfluenceCount; ink++)
            {
                RectInt crop = WolfStrokeRig.InkCrop(ink);
                int start = InkRow(ink);
                for (int row = 0; row <= PounceSections; row++)
                {
                    float y = Mathf.Lerp(crop.yMin, crop.yMax, row / (float)PounceSections);
                    pounceRows[start + row] = Pair(
                        PlaceInk(ink, new Vector2(crop.xMin, y), pose, amount),
                        PlaceInk(ink, new Vector2(crop.xMax, y), pose, amount));
                }
            }

            ApplyLivingStrokes(mesh, pose.Aspect, pose.UnitsPerPixel);
            if (turnMap != null)
            {
                // Read the depth from the original art, so running or bending
                // cannot move a stroke ahead of the head-to-tail reveal.
                float artHeight = mesh.Source.rect.height;
                for (int ink = 0; ink < turnMap.Length; ink++)
                {
                    RectInt crop = WolfStrokeRig.InkCrop(ink);
                    int start = InkRow(ink);
                    for (int row = 0; row <= PounceSections; row++)
                    {
                        float reveal = WolfTurnReveal(Mathf.Lerp(crop.yMin, crop.yMax, row / (float)PounceSections) / artHeight);
                        Vector4 pair = pounceRows[start + row];
                        pounceRows[start + row] = Pair(RevealTurn(Left(pair), turnMap[ink], retreatMap, reveal),
                            RevealTurn(Right(pair), turnMap[ink], retreatMap, reveal));
                    }
                }
            }
            for (int side = 0; side < 2; side++)
            {
                bool right = side == 1;
                int ink = right ? 5 : 4;
                Vector2 shoulder = right ? new Vector2(53, 109) : new Vector2(30, 89);
                Vector2 a = PlaceInk(0, shoulder - Vector2.up * 10f, pose, amount);
                Vector2 d = PlaceInk(0, shoulder + Vector2.up * 13f, pose, amount);
                if (turnMap != null)
                {
                    float artHeight = mesh.Source.rect.height;
                    a = RevealTurn(a, turnMap[0], retreatMap, WolfTurnReveal((shoulder.y - 10f) / artHeight));
                    d = RevealTurn(d, turnMap[0], retreatMap, WolfTurnReveal((shoulder.y + 13f) / artHeight));
                }
                Vector2 b = SampleInk(pounceRows, ink, right ? new Vector2(52, 131.5f) : new Vector2(19, 99.5f));
                Vector2 c = SampleInk(pounceRows, ink, right ? new Vector2(57, 151.5f) : new Vector2(19, 113.5f));
                Vector2 bow = Vector2.down * ((right ? pose.Right.Out : pose.Left.Out) * .23f * amount * pose.UnitsPerPixel);
                for (int row = 0; row <= PounceSections; row++)
                {
                    float u = row / (float)PounceSections;
                    pounceRows[(side + 1) * (PounceSections + 1) + row] = Pair(
                        Cubic(a, Vector2.Lerp(a, b, .29f) + bow, Vector2.Lerp(a, b, .80f) + bow * .61f, b, u),
                        Cubic(d, Vector2.Lerp(d, c, .29f) + bow * 1.35f, Vector2.Lerp(d, c, .77f) + bow * .68f, c, u));
                }
            }

            if (turnMap != null)
                CurlWolfTorso(pose, retreatMap, flip);

            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (Vector4 row in pounceRows)
            {
                min = Vector2.Min(min, Vector2.Min(Left(row), Right(row)));
                max = Vector2.Max(max, Vector2.Max(Left(row), Right(row)));
            }
            binding.Properties.SetVectorArray(PounceRowsId, pounceRows);
            binding.Properties.SetVectorArray(PounceUvId, PounceUv);
            Vector2 v0 = Vector2.Scale(min, flip), v1 = Vector2.Scale(max, flip);
            Bounds bounds = new Bounds();
            bounds.SetMinMax(Vector2.Min(v0, v1), Vector2.Max(v0, v1));
            bounds.Expand(new Vector3(.0002f, .0002f, .01f));
            renderer.localBounds = bounds;
        }
    }
}
