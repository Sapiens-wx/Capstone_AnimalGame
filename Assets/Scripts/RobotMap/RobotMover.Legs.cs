using AnimalGame.Save;
using System;
using UnityEngine;

namespace AnimalGame.RobotMap
{
    // IDs are persisted in game saves and used by the refit cards.
    public enum RobotLegType : byte { Tracks = 0, Spider = 1 }

    public sealed partial class RobotMover
    {
        public const float SpiderCruiseSpeedFraction = 0.80f;
        // Peak speed above cruise is expressed as a fraction of same-direction track speed.
        private const float SpiderPeakToMean = 1f + 0.5712f / SpiderCruiseSpeedFraction;
        private const float SpiderStrideLength = 0.5272124f;
        private const float SpiderMaxStrideSeconds = 0.268125f;
        private const float SpiderDriveAccelerationScale = 0.8f;
        private const double SpiderPeakPhase = 0.20;
        private const float SpiderFootContactPhase = 0.12f;
        private const float SpiderPivotDegreesPerStep = 22.5f;
        private const float SpiderStrideBoundaryTolerance = 0.00001f;
        private float spiderStridePhase;
        private float spiderPivotPhase;
        private float pendingArmPivotDegrees;
        private Vector2 committedCameraStride;
        internal float SpiderFootfallStrengthThisFrame { get; private set; }

        // A long frame reports at most the latest contact. Never replay a backlog of footsteps.
        private static bool AdvanceSpiderContact(ref float phase, float advance)
        {
            float next = phase + advance;
            bool planted = next >= (phase < SpiderFootContactPhase ? SpiderFootContactPhase : 1f + SpiderFootContactPhase);
            phase = Mathf.Repeat(next, 1f);
            return planted;
        }

        private void RecordSpiderPivotTurn(float degrees)
        {
            if (AdvanceSpiderContact(ref spiderPivotPhase, Mathf.Abs(degrees) / SpiderPivotDegreesPerStep))
                SpiderFootfallStrengthThisFrame = 0.45f;
        }

        private void CommitSpiderStride(float phaseAdvance, float fraction)
        {
            float advance = phaseAdvance * fraction;
            if (advance > 0f) spiderPivotPhase = 0f;
            if (!AdvanceSpiderContact(ref spiderStridePhase, advance)) return;
            float effort = Mathf.InverseLerp(0f, UnloadedCruiseSpeed(CurrentSpeed < 0f), Mathf.Abs(CurrentSpeed));
            // The constrained heavy-pull retreat is intentionally quiet, even at full trigger.
            SpiderFootfallStrengthThisFrame = fraction * Mathf.Lerp(0.25f, 1f, effort);
        }

        private void ResetSpiderStride()
        {
            pendingArmPivotDegrees = 0f;
            spiderStridePhase = spiderPivotPhase = 0f;
            committedCameraStride = Vector2.zero;
            SpiderFootfallStrengthThisFrame = 0f;
        }

        // World offset from the mean-speed path, centered over one complete stride.
        internal Vector2 SpiderCameraStrideOffset =>
            committedCameraStride.sqrMagnitude > 0f && CurrentSpeed != 0f && HasSpiderLegs
                ? committedCameraStride * (float)(SpiderStrideTravel(spiderStridePhase) - spiderStridePhase)
                : Vector2.zero;

        public RobotLegType EquippedLegs => SaveSystem.Current?.equippedLegs ?? GameSave.InitialLegs;
        public bool HasSpiderLegs => EquippedLegs == RobotLegType.Spider;
        private float MeanDriveFraction => HasSpiderLegs ? SpiderCruiseSpeedFraction : 1f;
        private bool FinishingSpiderStride => HasSpiderLegs && CurrentThrottleInput == 0f
            && CurrentSpeed != 0f && spiderStridePhase > SpiderStrideBoundaryTolerance;

        private void StopSpiderWalk()
        {
            spiderStridePhase = 0f;
            CurrentSpeed = 0f;
        }

        public void EquipLegs(RobotLegType legs)
        {
            if (EquippedLegs == legs) return;
            SaveSystem.SetEquippedLegs(legs);
            ClearMotionForExternalControl();
        }

        private float GetStridePhaseAdvance(float meanDistance, float deltaTime)
        {
            if (meanDistance == 0f || !HasSpiderLegs) return 0f;
            // Light throttle shortens the stride so the slow transfer is still brief.
            return Mathf.Max(Mathf.Abs(meanDistance) / SpiderStrideLength, deltaTime / SpiderMaxStrideSeconds);
        }

        private float DriveStepDistance(float meanDistance, float phaseAdvance)
        {
            if (phaseAdvance == 0f) return meanDistance;
            double start = spiderStridePhase;
            double travel = SpiderStrideTravel(start + phaseAdvance) - SpiderStrideTravel(start);
            return (float)(meanDistance * travel / phaseAdvance);
        }

        private float GetDriveStepDistance(float speed, float deltaTime, out float phaseAdvance)
        {
            float meanDistance = speed * deltaTime;
            phaseAdvance = GetStridePhaseAdvance(meanDistance, deltaTime);
            if (FinishingSpiderStride && phaseAdvance > 1f - spiderStridePhase)
            {
                float remaining = 1f - spiderStridePhase;
                meanDistance *= remaining / phaseAdvance;
                phaseAdvance = remaining;
            }
            return DriveStepDistance(meanDistance, phaseAdvance);
        }

        // Equal blend of cos^6 and cos^8 speed pulses, each scaled to the same mean and peak.
        // Only differences of this integral are used. Each whole cycle adds exactly one stride.
        private static double SpiderStrideTravel(double phase)
        {
            const double turn = 2.0 * Math.PI;
            const double peakAboveMean = SpiderPeakToMean - 1.0;
            double angle = turn * (phase - SpiderPeakPhase);
            double s1 = Math.Sin(angle), s2 = Math.Sin(2 * angle) / 2;
            double s3 = Math.Sin(3 * angle) / 3, s4 = Math.Sin(4 * angle) / 4;
            // Integrate each cosine harmonic and normalize by the sum of its speed coefficients.
            double sixth = (15 * s1 + 6 * s2 + s3) / 22;
            double eighth = (56 * s1 + 28 * s2 + 8 * s3 + s4) / 93;
            return phase + (0.5 * peakAboveMean / turn) * (sixth + eighth);
        }
    }
}
