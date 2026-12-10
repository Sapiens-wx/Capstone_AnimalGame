using System;
using System.IO;
using AnimalGame.Animals;
using AnimalGame.MainUI;
using FMOD;
using FMODUnity;
using UnityEngine;

namespace Capstone.Audio
{
    internal sealed class FerretGuideAudio : IDisposable
    {
        private const float CallGapSeconds = .7f;
        private const float CallGain = .35f;
        private static readonly string[] recordings = { "FerretCall_01.wav", "FerretCall_02.wav", "FerretCall_03.wav" };

        private readonly Sound[] samples = new Sound[recordings.Length];
        private readonly AnimalSoundEmitter waveProfile;
        private Channel channel;
        private SoundHandle hudSound;
        private int nextRecording;
        private float gapRemaining;
        private bool channelPaused;

        internal FerretGuideAudio(AnimalSoundEmitter waveProfile)
        {
            this.waveProfile = waveProfile;
            try
            {
                var core = RuntimeManager.CoreSystem;
                for (int i = 0; i < samples.Length; i++)
                {
                    string path = Path.Combine(Application.streamingAssetsPath, "FerretGuide", recordings[i]);
                    Check(core.createSound(path, MODE._3D | MODE.LOOP_OFF, out samples[i]));
                }
            }
            catch (Exception error)
            {
                Dispose();
                UnityEngine.Debug.LogWarning($"[Ferret Guide Audio] Could not load calls. {error.Message}");
            }
        }

        internal void Tick(Vector3 worldPosition, float deltaTime)
        {
            if (!samples[0].hasHandle()) return;

            if (channel.hasHandle())
            {
                if (channel.isPlaying(out bool playing) == RESULT.OK && playing)
                {
                    bool pause = deltaTime <= 0f;
                    if (pause != channelPaused)
                    {
                        channel.setPaused(pause);
                        channelPaused = pause;
                    }
                    if (!pause) PlaceChannel(worldPosition);
                    return;
                }

                StopCall();
                gapRemaining = CallGapSeconds;
            }

            if (deltaTime <= 0f) return;
            gapRemaining -= deltaTime;
            if (gapRemaining <= 0f) PlayCall(worldPosition);
        }

        private void PlayCall(Vector3 worldPosition)
        {
            try
            {
                Check(RuntimeManager.CoreSystem.playSound(samples[nextRecording], GameplayPauseMix.GameGroup,
                    true, out channel));
                Check(channel.set3DMinMaxDistance(16f, 80f));
                Check(PlaceChannel(worldPosition));
                // The first recording is quieter than the other two.
                Check(channel.setVolume(CallGain * (nextRecording == 0 ? 2.1f : 1f)));
                Check(channel.setPaused(false));
                nextRecording = (nextRecording + 1) % recordings.Length;

                hudSound = SoundUIPlayback.BeginSound(.65f * CallGain);
                waveProfile.EmitAt(AnimalSoundKind.Fleeing, worldPosition);
            }
            catch (Exception error)
            {
                Dispose();
                UnityEngine.Debug.LogWarning($"[Ferret Guide Audio] Could not play call. {error.Message}");
            }
        }

        private RESULT PlaceChannel(Vector3 worldPosition)
        {
            VECTOR position = RuntimeUtils.ToFMODVector(worldPosition);
            VECTOR velocity = default;
            return channel.set3DAttributes(ref position, ref velocity);
        }

        private void StopCall()
        {
            SoundUIPlayback.EndSound(hudSound);
            hudSound = default;
            if (channel.hasHandle() && RuntimeManager.IsInitialized) channel.stop();
            channel.clearHandle();
            channelPaused = false;
        }

        public void Dispose()
        {
            StopCall();
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].hasHandle() && RuntimeManager.IsInitialized) samples[i].release();
                samples[i].clearHandle();
            }
        }

        private static void Check(RESULT result)
        {
            if (result != RESULT.OK) throw new InvalidOperationException(Error.String(result));
        }
    }
}
