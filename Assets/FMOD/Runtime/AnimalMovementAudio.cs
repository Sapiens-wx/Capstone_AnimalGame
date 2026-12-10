using System;
using System.Collections.Generic;
using AnimalGame.Animals;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using FMOD;
using FMOD.Studio;
using FMODUnity;
using UnityEngine;

namespace Capstone.Audio
{
    internal sealed class AnimalMovementAudio
    {
        // Matches the maximum distance of the spatializer in BuildMilestone3.
        private const float AudibilityRadius = 14f;
        private const float CloseFootfallRadius = 4f;
        private const int CloseFootfallReserve = 4;
        private const float MinimumWalkStepSeconds = .25f;
        private const float HoofStaggerSeconds = .01f;
        private const float FlightFraction = .55f;
        private const int TailCount = 16;
        private const float PairedHoofGain = .78f;
        private readonly System.Random hoofRandom = new System.Random();
        private readonly Milestone3AudioSettings settings;
        private readonly List<Track> nearby = new List<Track>();
        private readonly EventInstance[] tails = new EventInstance[TailCount];
        private readonly int hoofStaggerSamples;
        private readonly Track[] closestSwimmers = new Track[4];
        private readonly AudioCueSettings swim;
        private readonly bool hasHooves, hasClaws;
        private float discoveryCountdown;
        private int nextTail;

        private sealed class Track
        {
            internal AnimalAgent Agent;
            internal AnimalSpecies Species;
            internal float Radius, DistanceSquared;
            internal bool HasFeet, Hooved, Moving, Swimming, Galloping;
            internal int Foot;
            internal float UntilFoot, BoundRate, WalkCooldown, WaterCountdown;
            internal EventInstance SwimVoice;
            internal float SwimGain;
        }

        internal AnimalMovementAudio(Milestone3AudioSettings settings)
        {
            this.settings = settings;
            swim = settings.HasCue(Milestone3Cue.SwimStroke) ? settings.GetCue(Milestone3Cue.SwimStroke) : null;
            for (int i = 0; i < 6; i++)
            {
                hasHooves |= settings.HasCue(Milestone3Cue.HoofDirt + i);
                hasClaws |= settings.HasCue(Milestone3Cue.ClawDirt + i);
            }
            if (hasHooves)
            {
                Check(RuntimeManager.CoreSystem.getSoftwareFormat(out int sampleRate, out _, out _));
                hoofStaggerSamples = Mathf.RoundToInt(sampleRate * HoofStaggerSeconds);
            }
        }

        internal void Tick(RobotMover listener, float deltaTime)
        {
            if (deltaTime <= 0f) return;
            Vector2 position = listener.transform.position;
            discoveryCountdown -= deltaTime;
            if (discoveryCountdown <= 0f) Discover(listener, position);
            if (nearby.Count == 0) return;
            Array.Clear(closestSwimmers, 0, closestSwimmers.Length);
            int movingCount = 0;
            for (int i = nearby.Count - 1; i >= 0; i--)
            {
                Track track = nearby[i];
                var agent = track.Agent;
                if (agent == null || !agent.isActiveAndEnabled || !agent.IsPresent || agent.Runtime.Removed
                    || agent.gameObject.scene != listener.gameObject.scene || !InRange(agent, position))
                {
                    StopSwim(track);
                    nearby.RemoveAt(i);
                    continue;
                }
                var motor = agent.Motor;
                if (track.WalkCooldown > 0f) track.WalkCooldown -= deltaTime;
                track.DistanceSquared = ((Vector2)agent.transform.position - position).sqrMagnitude;
                bool moving = !motor.IsAerialMovement && !motor.IsPerchedMovement && !motor.IsDisplaced
                    && motor.Result == AnimalMovementResult.Moving && motor.CurrentSpeedMetersPerSecond > .03f;
                if (!moving)
                {
                    track.Moving = track.Swimming = false;
                    continue;
                }
                bool first = !track.Moving;
                track.Moving = true;
                track.WaterCountdown -= deltaTime;
                if (first || track.WaterCountdown <= 0f)
                {
                    // Same depth as the gameplay MovingInWater classification.
                    bool wet = agent.Map.TrySampleStaticWaterWorldPosition(agent.transform.position, out float depth)
                        && depth > .01f;
                    if (first || wet != track.Swimming) BeginStride(track);
                    track.Swimming = wet;
                    track.WaterCountdown = .06f;
                }
                if (track.Swimming && swim != null) SelectSwimmer(track);
                if (track.Swimming ? swim != null : track.HasFeet) movingCount++;
            }

            float crowdGain = 1f / Mathf.Sqrt(1f + .07f * Mathf.Clamp(movingCount - 2, 0, 8));
            int liveSwimmers = 0;
            foreach (var track in nearby)
            {
                if (track.SwimVoice.hasHandle())
                {
                    float target = Array.IndexOf(closestSwimmers, track) >= 0 ? SwimVolume(track, crowdGain) : 0f;
                    UpdateSwim(track, target, deltaTime);
                    if (track.SwimVoice.hasHandle()) liveSwimmers++;
                }
                if (track.Moving && !track.Swimming && track.HasFeet) TickFeet(track, crowdGain, deltaTime);
            }
            foreach (var track in closestSwimmers)
            {
                if (track == null || liveSwimmers >= closestSwimmers.Length) break;
                if (track.SwimVoice.hasHandle()) continue;
                StartSwim(track, liveSwimmers > 0);
                UpdateSwim(track, SwimVolume(track, crowdGain), deltaTime);
                liveSwimmers++;
            }
        }

        private void Discover(RobotMover listener, Vector2 position)
        {
            discoveryCountdown = .25f;
            foreach (var agent in AnimalAgent.ActiveAgents)
            {
                if (agent.gameObject.scene != listener.gameObject.scene || !agent.IsPresent
                    || !InRange(agent, position)) continue;
                int i = 0;
                while (i < nearby.Count && nearby[i].Agent != agent) i++;
                if (i < nearby.Count) continue;
                var species = agent.Config.Species;
                bool hooved = Footfall(species, TerrainKind.Dirt) == Milestone3Cue.HoofDirt;
                bool feet = hooved ? hasHooves : hasClaws;
                if (!feet && swim == null) continue;
                // Juvenile prefabs use an adult's collider and render at 65% size.
                nearby.Add(new Track { Agent = agent, Species = species, HasFeet = feet, Hooved = hooved,
                    Radius = agent.Config.BodyRadiusMeters * (agent.Behaviour.IsJuvenile ? .65f : 1f) });
            }
        }

        private static bool InRange(AnimalAgent agent, Vector2 listener) =>
            ((Vector2)agent.transform.position - listener).sqrMagnitude < AudibilityRadius * AudibilityRadius;

        private static void BeginStride(Track track)
        {
            int seed = track.Agent.GetInstanceID() & 255;
            track.Foot = track.Hooved ? 0 : seed % 4;
            track.UntilFoot = .015f + .12f * seed / 255f;
            track.Galloping = false;
        }

        private void TickFeet(Track track, float crowdGain, float deltaTime)
        {
            var agent = track.Agent;
            float speed = agent.Motor.CurrentSpeedMetersPerSecond;
            float walk = agent.Config.DailyMoveSpeedMetersPerSecond;
            float flee = agent.Config.FleeSpeedMetersPerSecond;
            bool bird = track.Species == AnimalSpecies.GreaterPrairieChicken || track.Species == AnimalSpecies.PileatedWoodpecker;
            float runThreshold = agent.CurrentState == AnimalState.Fleeing ? walk * 1.2f : Mathf.Max(walk * 1.65f, flee * .22f);
            float cycleDistance = Mathf.Max(.65f, track.Radius * (bird ? 4f : 8f));
            float walkSpeedLimit = Mathf.Max(walk, cycleDistance * .25f / MinimumWalkStepSeconds);
            float switchSpeed = Mathf.Min(walkSpeedLimit, runThreshold);
            // Ordinary daily movement stays a walk, including when slowing down from a run.
            if (track.Galloping) switchSpeed = Mathf.Max(walk, switchSpeed * .88f);
            bool galloping = !bird && speed > switchSpeed + .001f;
            bool paired = track.Hooved && galloping;
            if (track.Hooved && track.Galloping && !galloping)
            {
                // Map the last running contact back to the four-beat walking sequence.
                float previousGap = BoundPairGap(track.Foot == 0, track.BoundRate);
                track.UntilFoot *= .25f / previousGap;
                if (track.Foot >= 2) track.Foot = 5 - track.Foot;
            }
            else if (!track.Hooved && galloping != track.Galloping)
            {
                // LF and RH exchange positions in the sequence. Continue after
                // the foot that actually landed, including a mid-stride speed change.
                int previous = (track.Foot + 3) % 4;
                if (previous == 1) track.Foot = 3;
                else if (previous == 2) track.Foot = 2;
            }
            // Advance the walking phase by actual ground distance.
            float cyclesPerSecond = speed / cycleDistance;
            if (galloping)
            {
                float baseRate = Mathf.Min(Mathf.Min(speed, runThreshold) / cycleDistance, 1.7f);
                cyclesPerSecond = Mathf.Lerp(baseRate, 2.15f, Mathf.InverseLerp(runThreshold, flee, speed));
            }
            bool firstBound = paired && !track.Galloping;
            if (!firstBound) track.Galloping = galloping;
            track.UntilFoot -= (paired && !firstBound ? track.BoundRate : cyclesPerSecond) * deltaTime;
            if (track.UntilFoot > 0f) return;
            if (!galloping && track.WalkCooldown > .000001f)
            {
                // The foot is due by distance. Wait for its time limit without banking extra steps.
                track.UntilFoot = 0f;
                return;
            }
            track.WalkCooldown = MinimumWalkStepSeconds + (paired ? HoofStaggerSeconds : 0f);
            // Only switch the walking sequence when the first running contact is due.
            int foot = firstBound ? 0 : track.Foot;
            track.Galloping = galloping;
            bool front = !bird && (galloping ? foot >= 2 : (foot & 1) != 0);
            float gap = .25f;
            if (paired)
            {
                if (foot == 0) track.BoundRate = cyclesPerSecond;
                gap = BoundPairGap(front, track.BoundRate);
            }
            else if (galloping) gap = (foot & 1) == 0 ? .14f : .36f;
            else if (bird) gap = .5f;
            track.Foot = (foot + (paired ? 2 : 1)) % 4;
            // Carry frame rounding between groups without compressing the next gap after a hitch.
            float lateness = track.UntilFoot;
            if (paired) lateness = Mathf.Max(lateness, -.02f * track.BoundRate);
            track.UntilFoot = lateness <= -gap ? gap : lateness + gap;

            bool close = track.DistanceSquared <= CloseFootfallRadius * CloseFootfallRadius;
            if (!FindFreeTails(close, paired, out int slot, out int second)) return;
            float gain = SizeGain(track) * crowdGain * (bird || front ? 1f : .93f);
            if (paired)
            {
                // Submit both spatial contacts together; the mixer offsets the right hoof below frame resolution.
                PlayFoot(track, false, front, false, gain * PairedHoofGain, slot, 0);
                PlayFoot(track, true, front, false, gain * PairedHoofGain, second, hoofStaggerSamples);
                return;
            }
            bool right = bird || galloping ? (foot & 1) != 0 : foot >= 2;
            PlayFoot(track, right, front, bird, gain, slot, 0);
        }

        // Measured from left hoof to left hoof; the quiet interval begins at the right hoof.
        private static float BoundPairGap(bool front, float rate) =>
            HoofStaggerSeconds * rate + (front ? FlightFraction : Mathf.Max(.23f, .15f * rate));

        private void PlayFoot(Track track, bool right, bool front, bool bird, float gain, int slot, int delaySamples)
        {
            var agent = track.Agent;
            var map = agent.Map;
            Vector2 forward = agent.Motor.FacingMapDirection;
            Vector2 lateral = new Vector2(forward.y, -forward.x);
            Vector2 offset = lateral * (right ? .42f : -.42f);
            if (!bird) offset += forward * (front ? .68f : -.68f);
            Vector2 contact = agent.Motor.CurrentMapPosition + track.Radius * offset;
            if (!map.RuntimeMap.TryLocate(contact, out var tile, out var local)) return;
            if (map.TrySampleStaticWaterMapPosition(contact, out float depth) && depth > .01f) return;
            Milestone3Cue cue = Footfall(track.Species, tile.Level.SampleSurfaceType(local));
            if (cue == Milestone3Cue.Count) return;
            float pitch = track.Radius < .17f ? 1.18f : track.Radius < .24f ? 1f : .84f;
            if (track.Hooved)
            {
                float semitones = (front ? .90f : -.90f) + (right ? .45f : -.45f);
                // Walking repeats the exact four notes. Running retains slight per-strike variation.
                if (track.Galloping) semitones += (float)(hoofRandom.NextDouble() * .4 - .2);
                pitch *= Mathf.Pow(2f, semitones / 12f);
            }
            Play(cue, map.MapPositionToWorld(contact), pitch, gain, slot, delaySamples);
        }

        private static float SizeGain(Track track) => track.Radius < .17f ? .70f : track.Radius < .24f ? .85f : 1f;

        private static float SwimPriority(Track track) => track.DistanceSquared * (track.SwimVoice.hasHandle() ? .9f : 1f);
        private void SelectSwimmer(Track candidate)
        {
            float priority = SwimPriority(candidate);
            for (int i = 0; i < closestSwimmers.Length; i++)
            {
                if (closestSwimmers[i] != null && SwimPriority(closestSwimmers[i]) <= priority) continue;
                for (int j = closestSwimmers.Length - 1; j > i; j--) closestSwimmers[j] = closestSwimmers[j - 1];
                closestSwimmers[i] = candidate;
                break;
            }
        }

        private float SwimVolume(Track track, float crowdGain) => swim.LinearGain * SizeGain(track) * crowdGain;

        private void StartSwim(Track track, bool overlapping)
        {
            track.SwimVoice = RuntimeManager.CreateInstance(swim.EventReference);
            try
            {
                Check(track.SwimVoice.set3DAttributes(track.Agent.transform.position.To3DAttributes()));
                Check(track.SwimVoice.setPitch(track.Radius < .17f ? 1.06f : track.Radius < .24f ? 1f : .94f));
                Check(track.SwimVoice.setVolume(0f));
                if (overlapping)
                    Check(track.SwimVoice.setTimelinePosition(60 + (track.Agent.GetInstanceID() & 1023)));
                Check(track.SwimVoice.start());
            }
            catch { StopSwim(track); throw; }
        }

        private static void UpdateSwim(Track track, float target, float deltaTime)
        {
            float gain = Mathf.MoveTowards(track.SwimGain, target, deltaTime / .12f);
            if (target == 0f && gain == 0f) { StopSwim(track); return; }
            if (gain != track.SwimGain) { Check(track.SwimVoice.setVolume(gain)); track.SwimGain = gain; }
            if (track.Moving) Check(track.SwimVoice.set3DAttributes(track.Agent.transform.position.To3DAttributes()));
        }

        private static void StopSwim(Track track)
        {
            if (!track.SwimVoice.hasHandle()) return;
            if (RuntimeManager.IsInitialized)
            {
                track.SwimVoice.stop(FMOD.Studio.STOP_MODE.IMMEDIATE);
                track.SwimVoice.release();
            }
            track.SwimVoice.clearHandle();
            track.SwimGain = 0f;
        }

        internal static Milestone3Cue Footfall(AnimalSpecies species, TerrainKind surface)
        {
            Milestone3Cue first;
            switch (species)
            {
                case AnimalSpecies.MountainGoat:
                case AnimalSpecies.Pronghorn:
                case AnimalSpecies.AmericanBison: first = Milestone3Cue.HoofDirt; break;
                case AnimalSpecies.Muskrat:
                case AnimalSpecies.Groundhog:
                case AnimalSpecies.Wolf:
                case AnimalSpecies.NorthAmericanPorcupine:
                case AnimalSpecies.GreaterPrairieChicken:
                case AnimalSpecies.PileatedWoodpecker: first = Milestone3Cue.ClawDirt; break;
                default: return Milestone3Cue.Count;
            }
            switch (surface)
            {
                // Unpainted playable ground is the game's base dirt surface.
                case TerrainKind.Unknown:
                case TerrainKind.GridTest:
                case TerrainKind.Dirt: return first;
                case TerrainKind.GrassTest:
                case TerrainKind.Grass:
                case TerrainKind.Grassland: return first + 1;
                case TerrainKind.Sand: return first + 2;
                case TerrainKind.Gravel: return first + 3;
                case TerrainKind.Rock: return first + 4;
                case TerrainKind.Snow: return first + 5;
                default: return Milestone3Cue.Count;
            }
        }

        private bool FindFreeTails(bool close, bool pair, out int first, out int second)
        {
            // Farther herds may fill twelve tails. A newly arriving close animal
            // can still place four feet without cutting off an earlier recording.
            first = second = -1;
            int limit = close ? tails.Length : tails.Length - CloseFootfallReserve;
            for (int i = 0; i < limit; i++)
            {
                int index = (nextTail + i) % limit;
                if (tails[index].isValid()) continue;
                if (first < 0) first = index;
                else second = index;
                if (!pair || second >= 0) return true;
            }
            return false;
        }

        private void Play(Milestone3Cue cue, Vector3 position, float pitch, float gain, int slot, int delaySamples)
        {
            var config = settings.GetCue(cue);
            if (config == null || config.EventReference.Guid.IsNull) return;
            var voice = RuntimeManager.CreateInstance(config.EventReference);
            try
            {
                Check(voice.set3DAttributes(position.To3DAttributes()));
                Check(voice.setPitch(pitch));
                Check(voice.setVolume(config.LinearGain * gain));
                // Studio's scheduling clock follows event pitch. Keep the audible offset at 10 ms.
                if (delaySamples > 0)
                    Check(voice.setProperty(EVENT_PROPERTY.SCHEDULE_DELAY, Mathf.RoundToInt(delaySamples * pitch)));
                Check(voice.start());
                tails[slot] = voice;
                nextTail = (slot + 1) % tails.Length;
            }
            finally { voice.release(); }
        }

        internal void Reset()
        {
            foreach (var track in nearby) StopSwim(track);
            nearby.Clear();
            Array.Clear(closestSwimmers, 0, closestSwimmers.Length);
            discoveryCountdown = 0f;
            for (int i = 0; i < tails.Length; i++)
            {
                if (RuntimeManager.IsInitialized && tails[i].isValid())
                    tails[i].stop(FMOD.Studio.STOP_MODE.IMMEDIATE);
                tails[i].clearHandle();
            }
        }

        internal void SetPaused(bool paused)
        {
            foreach (var track in nearby)
                if (track.SwimVoice.hasHandle()) Check(track.SwimVoice.setPaused(paused));
            foreach (var tail in tails)
                if (tail.isValid()) tail.setPaused(paused);
        }

        private static void Check(RESULT result)
        {
            if (result != RESULT.OK) throw new InvalidOperationException(Error.String(result));
        }
    }
}
