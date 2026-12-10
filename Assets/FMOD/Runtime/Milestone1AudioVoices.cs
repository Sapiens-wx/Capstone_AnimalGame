using System;
using System.Collections.Generic;
using AnimalGame.MainUI;
using FMOD;
using FMOD.Studio;
using FMODUnity;
using UnityEngine;

namespace Capstone.Audio
{
    internal sealed class Milestone1AudioVoices
    {
        private readonly Milestone1AudioSettings settings;
        private readonly List<Milestone1AudioVoice> voices = new List<Milestone1AudioVoice>();
        private readonly HashSet<Milestone1Cue> reportedFailures = new HashSet<Milestone1Cue>();

        internal Milestone1AudioVoices(Milestone1AudioSettings settings)
        {
            this.settings = settings;
        }

        internal Milestone1AudioVoice Play(Milestone1Cue cue, float gainScale = 1f)
        {
            return Play(cue, null, 0f, gainScale: gainScale);
        }

        internal Milestone1AudioVoice Play(Milestone1Cue cue, string parameterName, float parameterValue,
            float playbackRate = 1f, float gainScale = 1f)
        {
            AudioCueSettings cueSettings = settings.GetCue(cue);
            if (cueSettings == null || cueSettings.EventReference.IsNull)
            {
                ReportFailure(cue, "No FMOD event is assigned in Milestone1AudioSettings.");
                return null;
            }

            EventInstance instance = default;
            try
            {
                instance = RuntimeManager.CreateInstance(cueSettings.EventReference);
                float volume = cueSettings.LinearGain * gainScale;
                var voice = new Milestone1AudioVoice(instance, volume);
                // Set the initial value before start so an authored default does not
                // leak into the first mixer update. Unauthored parameters are optional.
                if (!string.IsNullOrEmpty(parameterName))
                    voice.SetNormalizedParameter(parameterName, parameterValue, settings.CameraParameterEpsilon);
                if (!Mathf.Approximately(playbackRate, 1f))
                    voice.SetPlaybackRate(playbackRate);
                RESULT result = instance.setVolume(volume);
                if (result == RESULT.OK)
                    result = instance.start();
                if (result != RESULT.OK)
                {
                    if (instance.isValid())
                        instance.release();
                    ReportFailure(cue, result.ToString());
                    return null;
                }

                voices.Add(voice);
                if (cueSettings.ReadBySoundUI)
                    voice.SoundUIHandle = SoundUIPlayback.BeginSound(cueSettings.SoundUIStrength * gainScale);
                Milestone1AudioDiagnostics.RecordStarted(EventPath(cue));
                return voice;
            }
            catch (Exception exception)
            {
                if (instance.isValid())
                {
                    instance.stop(FMOD.Studio.STOP_MODE.IMMEDIATE);
                    instance.release();
                }
                ReportFailure(cue, exception.Message);
                return null;
            }
        }

        internal void Tick(float deltaTime)
        {
            for (int index = voices.Count - 1; index >= 0; index--)
            {
                voices[index].Tick(deltaTime);
                if (voices[index].IsReleased)
                    voices.RemoveAt(index);
            }
        }

        internal void StopAll(bool immediately)
        {
            foreach (Milestone1AudioVoice voice in voices)
                voice.Stop(immediately ? 0f : settings.FadeOutSeconds);
            if (immediately)
                voices.Clear();
        }

        internal void Stop(Milestone1AudioVoice voice, bool immediately = false)
        {
            voice?.Stop(immediately ? 0f : settings.FadeOutSeconds);
        }

        private void ReportFailure(Milestone1Cue cue, string reason)
        {
            if (reportedFailures.Add(cue))
                UnityEngine.Debug.LogWarning($"[Milestone 1 Audio] {EventPath(cue)}: {reason}");
        }

        private static string EventPath(Milestone1Cue cue)
        {
            switch (cue)
            {
                case Milestone1Cue.ScanCharge: return "event:/Robot/Scan/Charge";
                case Milestone1Cue.ScanPulse: return "event:/Robot/Scan/Pulse";
                case Milestone1Cue.CameraOpen: return "event:/Robot/Camera/Open";
                case Milestone1Cue.CameraClose: return "event:/Robot/Camera/Close";
                case Milestone1Cue.CameraMove: return "event:/Robot/Camera/Move";
                case Milestone1Cue.CameraFocus: return "event:/Robot/Camera/Focus";
                case Milestone1Cue.CameraShutter: return "event:/Robot/Camera/Shutter";
                case Milestone1Cue.MapPinPlace: return "event:/Robot/Map/PinPlace";
                case Milestone1Cue.MapPinRemove: return "event:/Robot/Map/PinRemove";
                case Milestone1Cue.MapSelect: return "event:/Robot/Map/Select";
                case Milestone1Cue.MapOpen: return "event:/Robot/Map/Open";
                case Milestone1Cue.MapFogReveal: return "event:/Robot/Map/FogReveal";
                case Milestone1Cue.MapClose: return "event:/Robot/Map/Close";
                default: return cue.ToString();
            }
        }
    }

    internal sealed class Milestone1AudioVoice
    {
        internal SoundHandle SoundUIHandle;
        private EventInstance instance;
        private readonly float initialVolume;
        private float age;
        private float fadeElapsed;
        private float fadeDuration;
        private bool fading;
        private bool parameterLookupAttempted;
        private bool parameterAvailable;
        private PARAMETER_ID parameterId;
        private bool parameterValueSet;
        private float lastParameterValue;
        private bool playbackRateSet;
        private bool playbackRateFailed;
        private float lastPlaybackRate;

        internal bool IsReleased { get; private set; }
        internal bool IsPlaying => !IsReleased && !fading;

        internal Milestone1AudioVoice(EventInstance instance, float initialVolume)
        {
            this.instance = instance;
            this.initialVolume = initialVolume;
        }

        internal void SetPlaybackRate(float rate)
        {
            if (!IsPlaying || playbackRateFailed || !instance.isValid()) return;
            rate = Mathf.Max(0.01f, rate);
            if (playbackRateSet && Mathf.Abs(rate - lastPlaybackRate) <= 0.001f) return;
            RESULT result = instance.setPitch(rate);
            if (result != RESULT.OK)
            {
                playbackRateFailed = true;
                UnityEngine.Debug.LogWarning("[Milestone 1 Audio] Cannot set camera movement playback rate: " + result);
                return;
            }
            lastPlaybackRate = rate;
            playbackRateSet = true;
        }

        internal void SetNormalizedParameter(string parameterName, float value, float epsilon)
        {
            if (!IsPlaying || !instance.isValid())
                return;

            // Each voice drives at most one local parameter. Resolve once for this
            // instance, including failed lookups, rather than retrying every frame.
            if (!parameterLookupAttempted)
            {
                parameterLookupAttempted = true;
                if (string.IsNullOrEmpty(parameterName)
                    || instance.getDescription(out EventDescription description) != RESULT.OK
                    || description.getParameterDescriptionByName(parameterName, out PARAMETER_DESCRIPTION parameter) != RESULT.OK
                    || parameter.type != PARAMETER_TYPE.GAME_CONTROLLED
                    || (parameter.flags & (PARAMETER_FLAGS.READONLY | PARAMETER_FLAGS.GLOBAL
                                           | PARAMETER_FLAGS.DISCRETE | PARAMETER_FLAGS.LABELED)) != 0)
                {
                    return;
                }
                parameterId = parameter.id;
                parameterAvailable = true;
            }

            if (!parameterAvailable)
                return;
            float normalizedValue = Mathf.Clamp01(value);
            if (parameterValueSet && Mathf.Abs(normalizedValue - lastParameterValue) <= Mathf.Max(0f, epsilon))
                return;

            if (instance.setParameterByID(parameterId, normalizedValue) != RESULT.OK)
            {
                // A rejected parameter remains disabled for this voice; playback
                // and its ordinary gain/fade handling continue without log spam.
                parameterAvailable = false;
                return;
            }
            lastParameterValue = normalizedValue;
            parameterValueSet = true;
        }

        internal void Stop(float seconds)
        {
            if (IsReleased)
                return;
            if (seconds <= 0f)
            {
                Release();
                return;
            }
            if (fading)
                return;
            fading = true;
            fadeElapsed = 0f;
            fadeDuration = seconds;
        }

        internal void Tick(float deltaTime)
        {
            if (IsReleased)
                return;
            age += deltaTime;
            if (!instance.isValid())
            {
                Release();
                return;
            }

            if (fading)
            {
                fadeElapsed += deltaTime;
                if (fadeElapsed >= fadeDuration)
                {
                    Release();
                    return;
                }
                instance.setVolume(initialVolume * (1f - fadeElapsed / fadeDuration));
            }

            // FMOD starts asynchronously; allow the first command update to complete.
            if (age >= 0.1f
                && instance.getPlaybackState(out PLAYBACK_STATE state) == RESULT.OK
                && state == PLAYBACK_STATE.STOPPED)
            {
                Release();
            }
        }

        private void Release()
        {
            if (IsReleased)
                return;
            SoundUIPlayback.EndSound(SoundUIHandle);
            SoundUIHandle = default;
            if (instance.isValid())
            {
                instance.stop(FMOD.Studio.STOP_MODE.IMMEDIATE);
                instance.release();
            }
            instance.clearHandle();
            IsReleased = true;
            Milestone1AudioDiagnostics.RecordReleased();
        }
    }
}
