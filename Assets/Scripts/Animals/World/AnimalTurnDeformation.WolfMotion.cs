using System;
using UnityEngine;

namespace AnimalGame.Animals
{
    public sealed partial class AnimalTurnDeformation
    {
        // Distances here are source pixels corrected for the wolf's wider horizontal scale.
        private readonly struct BrushMotion
        {
            public readonly float Period, Phase, Strain, Length, Drift, Curl;
            public readonly Vector2 Outward, IdleRange, WalkRange, RunRange;

            public BrushMotion(float period, float phase, float strain, float length, float drift, float curl,
                Vector2 outward, Vector2 idle, Vector2 walk, Vector2 run = default)
            {
                Period = period; Phase = phase; Strain = strain; Length = length; Drift = drift; Curl = curl;
                Outward = outward.normalized; IdleRange = idle; WalkRange = walk; RunRange = run;
            }

            public Vector2 OutwardBias(Vector2 travel, float walk, float run)
            {
                // Positive and negative excursions in the approved gait. Give most of the
                // additional range to the outside while crossing the original resting point.
                Vector2 range = IdleRange * (1f - walk) + WalkRange * (walk - run) + RunRange * run;
                float radial = Vector2.Dot(travel, Outward);
                float limit = radial >= 0f ? range.x : range.y;
                float amount = limit > 0f ? Mathf.SmoothStep(0f, 1f, Mathf.Abs(radial) / limit) : 0f;
                return Outward * (.72f * Mathf.Min(range.y, 1.4f * range.x) * amount);
            }
        }

        private static readonly BrushMotion[] BrushMotions =
        {
            new(3.48f, .11f, .054f, 49f, .66f, .66f, new(-.82f,-.57f), new(2.50842f,2.47321f), new(1.24275f,1.01823f)), // left ear
            new(4.13f, .43f, .053f, 45f, .75f, .81f, new(.82f,-.57f), new(2.39836f,2.19066f), new(1.57724f,1.30504f)),   // right ear
            new(3.75f, .73f, .063f, 21f, .47f, .45f, new(.99f,.13f), new(1.23081f,1.24494f), new(.64960f,.69368f)),      // cheek
            new(4.72f, .27f, .070f, 52f, .94f, 1.15f, Vector2.left, new(1.74154f,1.74868f), new(1.09128f,1.06707f)),     // left foreleg
            new(4.27f, .81f, .053f, 82f, 1f, 1.55f, Vector2.right, new(3.30419f,3.01630f), new(2.02902f,2.00996f)),       // right foreleg
            new(4.91f, .54f, .040f, 55f, .64f, .85f, new(-.43f,.90f), new(1.02036f,1.68905f), new(.93164f,1.72498f), new(.54784f,.69024f)), // tail base
            new(4.91f, .54f, .083f, 49f, .46f, 1.75f, new(.36f,.93f), new(5.84878f,7.91845f), new(4.10179f,10.0717f), new(2.83255f,5.24924f)) // tail tip
        };

        private readonly struct RelaxedBrush
        {
            private readonly Vector2 pivot, axis, normal, translation;
            private readonly float strain, angle, curl, tipCurl, inverseLength, aspect;

            public RelaxedBrush(int ink, WolfStrokeRig.Stroke stroke, Vector2 size, float aspect, double time, Vector2 carry)
            {
                BrushMotion motion = BrushMotions[ink - 1];
                this.aspect = aspect;
                pivot = new Vector2(stroke.Pivot.x * size.x, (1f - stroke.Pivot.y) * size.y);
                Vector2 direction = stroke.Axis;
                axis = new Vector2(direction.x * aspect, -direction.y).normalized;
                normal = new Vector2(-axis.y, axis.x);
                inverseLength = 1f / motion.Length;
                double phase = (time / motion.Period + motion.Phase) * (2d * Math.PI);
                float Wave(double offset)
                {
                    double a = phase + offset * (2d * Math.PI);
                    return (float)Math.Sin(a + .16d * Math.Sin(.61d * a + .8d * ink));
                }
                float breath = (float)Math.Sin(2d * Math.PI * time / 4.65d);
                strain = motion.Strain * (.86f * Wave(0d) + .14f * breath);
                angle = (ink == 7 ? .020f : .012f) * Wave(.29d);
                curl = motion.Curl * Wave(.35d);
                tipCurl = ink == 7 ? (float)Math.Sin(2d * Math.PI * (time / 3.65d + .14d)) : 0f;
                translation = ink == 7 ? carry : normal * (motion.Drift * Wave(.17d))
                    + axis * (.52f * Wave(.40d)) + Vector2.right * ((ink == 1 || ink == 4 ? -.25f : .25f) * breath);
            }

            public Vector2 Displacement(Vector2 pixel)
            {
                Vector2 offset = pixel - pivot;
                offset.x *= aspect;
                float along = Vector2.Dot(offset, axis), across = Vector2.Dot(offset, normal);
                float u = Mathf.Clamp(along * inverseLength, -1.2f, 1.2f);
                return translation + axis * (along * strain - across * angle)
                    + normal * (along * angle - .24f * strain * across + curl * u * Mathf.Abs(u) + tipCurl * u * u);
            }
        }

        private const int RibbonRows = PounceSections + 1;
        private const int TailSamples = 24;
        private sealed class LivingStrokeBuffers
        {
            public readonly Vector4[] Displacement = new Vector4[RibbonRows];
            public readonly Vector4[] TailRest = new Vector4[2 * RibbonRows];
            public readonly Vector4[] TailDisplacement = new Vector4[2 * RibbonRows];
            public readonly Vector2[] Tangent = new Vector2[TailSamples + 1];
            public readonly Vector2[] Centerline = new Vector2[TailSamples + 1];
        }

        private LivingStrokeBuffers livingStrokes;
        private static Vector2 MassCenter(Vector4 row, Vector3 mass) => Left(row) * mass.x + Right(row) * mass.y;

        private void ApplyLivingStrokes(SpriteMesh mesh, float aspect, float unitsPerPixel)
        {
            livingStrokes ??= new LivingStrokeBuffers();
            // Work in the wolf's forward frame, with +Y toward the tail. Restore renderer units on exit.
            Vector4 toPixels = new Vector4(aspect, -1f, aspect, -1f) / unitsPerPixel;
            Vector4 toLocal = new Vector4(1f / aspect, -1f, 1f / aspect, -1f) * unitsPerPixel;
            float relax = (1f - .4f * gaitAmount) * (1f - gaitRun);
            float walk = WolfWalkMix, run = WolfRunMix;
            Vector2 size = mesh.Source.rect.size, tailCarry = Vector2.zero;
            var rig = mesh.Rig;
            for (int ink = 1; ink < WolfStrokeRig.InfluenceCount; ink++)
            {
                bool tail = ink >= 6;
                if (!tail && relax == 0f) continue;
                int start = InkRow(ink);
                Vector2 center = Vector2.zero;
                if (relax > 0f)
                {
                    var brush = new RelaxedBrush(ink, rig.Strokes[ink - 1], size, aspect,
                        wolfMotionTime - (ink == 7 ? .31d : 0d), tailCarry);
                    if (ink == 6)
                    {
                        Vector2 joint = rig.Strokes[6].Pivot;
                        tailCarry = brush.Displacement(new Vector2(joint.x * size.x, (1f - joint.y) * size.y));
                    }
                    RectInt crop = WolfStrokeRig.InkCrop(ink);
                    // Transform a vector from physical art pixels through just the ordinary walking pose.
                    Vector4 x = strokeRowsX[ink], y = strokeRowsY[ink];
                    Vector2 basisX = new Vector2(x.x, -y.x / aspect) * relax;
                    Vector2 basisY = new Vector2(-x.y * aspect, y.y) * relax;
                    for (int row = 0; row < RibbonRows; row++)
                    {
                        float py = crop.y + crop.height * (row / (float)PounceSections);
                        Vector2 l = brush.Displacement(new Vector2(crop.xMin, py));
                        Vector2 r = brush.Displacement(new Vector2(crop.xMax, py));
                        Vector4 offset = Pair(l.x * basisX + l.y * basisY, r.x * basisX + r.y * basisY);
                        livingStrokes.Displacement[row] = offset;
                        center += MassCenter(offset, rig.RibbonMass(ink, row));
                    }
                }
                Vector2 translation = tail ? Vector2.zero
                    : 2f * center + BrushMotions[ink - 1].OutwardBias(2f * center, walk, run);
                for (int row = 0; row < RibbonRows; row++)
                {
                    Vector4 offset = relax > 0f ? livingStrokes.Displacement[row] : Vector4.zero;
                    if (tail)
                    {
                        int index = (ink - 6) * RibbonRows + row;
                        Vector4 rest = Vector4.Scale(pounceRows[start + row], toPixels);
                        livingStrokes.TailRest[index] = rest;
                        livingStrokes.TailDisplacement[index] = offset;
                        pounceRows[start + row] = rest + offset + Pair(center, center);
                    }
                    else
                        pounceRows[start + row] += Vector4.Scale(2f * offset + Pair(translation, translation), toLocal);
                }
            }
            Vector2 root = SampleInk(pounceRows, 6, new Vector2(41.1f, 193.5f));
            Vector2 tip = SampleInk(pounceRows, 7, new Vector2(57.5f, 275.5f));
            BuildTailSweep(walk, run);
            PoseTailInk(6, rig, root, tip.y - root.y, walk, run, toLocal);
            PoseTailInk(7, rig, root, tip.y - root.y, walk, run, toLocal);
        }

        private static readonly double SwishShaping = .82d / Math.Tanh(1.42d);
        private static float SwishWave(double time, double cycles)
        {
            double phase = cycles + .043d * Math.Sin(2d * Math.PI * (time / 3.78d + .09d)) + .035d;
            double s = Math.Sin(2d * Math.PI * phase);
            return (float)(SwishShaping * Math.Tanh(1.42d * s) + .18d * s);
        }

        private void BuildTailSweep(float walk, float run)
        {
            float delay = .24f - .03f * walk - .047f * run;
            float rate = WolfSwishRate;
            for (int i = 0; i <= TailSamples; i++)
            {
                float u = i / (float)TailSamples;
                float lag = delay * Mathf.Pow(u, 1.1f);
                double t = wolfMotionTime - lag, cycles = wolfSwishPhase - lag * rate;
                float wave = SwishWave(t, cycles);
                wave += .18f * u * u * (wave - SwishWave(t - .10d, cycles - .10d * rate));
                float idle = .43f + .57f * Mathf.SmoothStep(0f, 1f, ((float)Math.Cos(2d * Math.PI * (t / 4.95d + .04d)) + .58f) / 1.2f);
                float amplitude = (1f - walk) * 40f * idle
                    + (walk - run) * 34f * (.9f + .1f * (float)Math.Cos(2d * Math.PI * t / 3.07d))
                    + run * 18f * (.92f + .08f * (float)Math.Cos(2d * Math.PI * t / 2.92d));
                float flex = Mathf.SmoothStep(0f, 1f, (u - .01f) / .91f) * (.86f + .14f * u);
                float angle = amplitude * Mathf.Deg2Rad * wave * flex;
                Vector2 tangent = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                livingStrokes.Tangent[i] = tangent;
                if (i > 0)
                    livingStrokes.Centerline[i] = livingStrokes.Centerline[i - 1]
                        + (livingStrokes.Tangent[i - 1] + tangent) * (.5f / TailSamples);
            }
        }

        private Vector2 SweepPoint(Vector2 point, Vector2 root, float length)
        {
            float depth = (point.y - root.y) / length;
            if (depth <= 0f) return point;
            float s = Mathf.Min(depth, 1f) * TailSamples;
            int i = Mathf.Min((int)s, TailSamples - 1);
            Vector2 tangent = Vector2.LerpUnclamped(livingStrokes.Tangent[i], livingStrokes.Tangent[i + 1], s - i).normalized;
            Vector2 center = Vector2.LerpUnclamped(livingStrokes.Centerline[i], livingStrokes.Centerline[i + 1], s - i)
                + tangent * Mathf.Max(0f, depth - 1f);
            return root + length * center + new Vector2(tangent.y, -tangent.x) * (point.x - root.x);
        }

        private void PoseTailInk(int ink, WolfStrokeRig rig, Vector2 root, float length, float walk, float run, Vector4 toLocal)
        {
            int start = InkRow(ink), tailStart = (ink - 6) * RibbonRows;
            float bend = ink == 6 ? .30f : 1f;
            Vector2 travel = Vector2.zero, recenter = Vector2.zero;
            for (int row = 0; row < RibbonRows; row++)
            {
                Vector3 mass = rig.RibbonMass(ink, row);
                Vector4 strip = pounceRows[start + row];
                Vector4 swept = Pair(SweepPoint(Left(strip), root, length), SweepPoint(Right(strip), root, length));
                Vector4 rest = livingStrokes.TailRest[tailStart + row];
                Vector4 expanded = 2f * swept - rest;
                // Widen the path of the ink without widening the brush that drew it.
                Vector2 width = Right(expanded) - Left(expanded);
                Vector2 spine = Left(expanded) + mass.z * width;
                width = width.normalized * (2f * Vector2.Distance(Left(swept), Right(swept))
                    - Vector2.Distance(Left(rest), Right(rest)));
                Vector4 narrow = Pair(spine - mass.z * width, spine + (1f - mass.z) * width);
                Vector4 guide = swept + livingStrokes.TailDisplacement[tailStart + row];
                Vector4 final = Vector4.LerpUnclamped(guide, narrow, bend);
                pounceRows[start + row] = final;
                travel += MassCenter(swept - rest, mass);
                recenter += MassCenter(expanded - final, mass);
            }
            recenter += BrushMotions[ink - 1].OutwardBias(travel, walk, run);
            Vector4 shift = Pair(recenter, recenter);
            for (int row = start; row < start + RibbonRows; row++)
                pounceRows[row] = Vector4.Scale(pounceRows[row] + shift, toLocal);
        }
    }
}
