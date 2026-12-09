using System.Collections.Generic;
using AnimalGame.Garbage;
using AnimalGame.RobotArm;
using AnimalGame.World;
using UnityEngine;

namespace Capstone.Audio
{
    internal sealed class Milestone3ClawContactAudio
    {
        private const float ContactStrength = .65f;
        private const double BrushSeconds = .35;
        private readonly Milestone3AudioVoices voices;
        private readonly List<WorldInteraction> hits = new();
        private HashSet<WorldInteraction> previousContacts = new();
        private HashSet<WorldInteraction> currentContacts = new();
        private RobotArmController arm;
        private WorldInteraction pendingGrab;
        private bool sampled, wasClosed;
        private double bushBrushUntil, smallGarbageBrushUntil;

        internal Milestone3ClawContactAudio(Milestone3AudioVoices voices) => this.voices = voices;

        internal float BushStrength => Time.timeAsDouble < bushBrushUntil ? ContactStrength : 0f;
        internal float SmallGarbageStrength => Time.timeAsDouble < smallGarbageBrushUntil ? ContactStrength : 0f;

        internal void Bind(RobotArmController source)
        {
            if (ReferenceEquals(arm, source)) return;
            if (!ReferenceEquals(arm, null)) arm.ObjectGrabbed -= OnGrabbed;
            Clear();
            arm = source;
            if (arm != null) arm.ObjectGrabbed += OnGrabbed;
        }

        private void OnGrabbed(WorldInteraction contact) => pendingGrab = contact;

        internal void Tick(bool airborne)
        {
            WorldInteraction grabbed = pendingGrab;
            pendingGrab = null;
            bool playEntries = sampled;
            sampled = true;
            if (airborne || arm == null || !arm.isActiveAndEnabled || !arm.ClawsCanContactWorld)
            {
                previousContacts.Clear();
                wasClosed = false;
                return;
            }

            bool closed = arm.IsGripClosed;
            bool closeOnContact = closed && !wasClosed && grabbed == null;
            wasClosed = closed;
            if (grabbed != null && grabbed.Available && grabbed.Owner == arm) PlayContact(grabbed);

            Transform heldRoot = arm.HeldMotionRoot;
            currentContacts.Clear();
            for (int hand = 0; hand < 2; hand++)
            {
                arm.QueryClawContacts(hand == 0, hits);
                foreach (WorldInteraction item in hits)
                {
                    if (!currentContacts.Add(item) || item == grabbed
                        || (heldRoot != null && item.MotionRoot == heldRoot)) continue;
                    // A fixed tree can be struck when the jaws close around its trunk.
                    if (playEntries && (closeOnContact || !previousContacts.Contains(item))) PlayContact(item);
                }
            }
            (previousContacts, currentContacts) = (currentContacts, previousContacts);
        }

        private void PlayContact(WorldInteraction item)
        {
            Milestone3Cue? impact = Milestone3TerrainCollisionAudio.SolidImpactCue(item);
            if (impact.HasValue) voices.Play(impact.Value, ContactStrength);
            else if (Milestone3WorldAudio.IsBushContact(item)) bushBrushUntil = Time.timeAsDouble + BrushSeconds;
            else if (item.TryGetComponent(out GarbageItem garbage) && garbage.isActiveAndEnabled)
            {
                if (garbage.Size == RecyclableSize.Small) smallGarbageBrushUntil = Time.timeAsDouble + BrushSeconds;
                else if (garbage.Size == RecyclableSize.Medium) voices.Play(Milestone3Cue.BigGarbageImpact, ContactStrength);
            }
        }

        internal void Clear()
        {
            pendingGrab = null;
            previousContacts.Clear();
            currentContacts.Clear();
            hits.Clear();
            sampled = wasClosed = false;
            bushBrushUntil = smallGarbageBrushUntil = 0;
        }
    }
}
