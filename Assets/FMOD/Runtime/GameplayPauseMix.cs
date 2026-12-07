using System;
using FMOD;
using FMOD.Studio;
using FMODUnity;
using UnityEngine;

namespace Capstone.Audio
{
    internal static class GameplayPauseMix
    {
        private const float FadeSeconds = .8f;
        private static Bus bus;
        private static ChannelGroup group;
        private static float mix, listenerGain;
        private static bool listenerPaused, frozen;
        private static double frozenAt, frozenDuration;

        // Audio deadlines share the playback clock, including the audible outgoing fade.
        internal static double PlaybackTime =>
            (frozen ? frozenAt : Time.unscaledTimeAsDouble) - frozenDuration;

        internal static ChannelGroup GameGroup
        {
            get
            {
                if (group.hasHandle()) return group;
                bus = RuntimeManager.GetBus("bus:/Gameplay");
                Check(bus.lockChannelGroup());
                Check(RuntimeManager.StudioSystem.flushCommands());
                Check(bus.getChannelGroup(out group));
                return group;
            }
        }

        internal static float Tick(bool menuOpen, float deltaTime)
        {
            float next = Mathf.MoveTowards(mix, menuOpen ? 1f : 0f, deltaTime / FadeSeconds);
            if (next == mix) return SmoothMix(mix);
            _ = GameGroup;
            if (mix == 0f)
            {
                listenerGain = AudioListener.volume;
                listenerPaused = AudioListener.pause;
            }
            if (frozen)
            {
                Check(bus.setPaused(false));
                AudioListener.pause = listenerPaused;
                frozenDuration += Time.unscaledTimeAsDouble - frozenAt;
                frozen = false;
            }
            mix = next;
            float pauseGain = SmoothMix(mix);
            Check(bus.setVolume(1f - pauseGain));
            AudioListener.volume = listenerGain * (1f - pauseGain);
            if (mix == 1f)
            {
                Check(bus.setPaused(true));
                AudioListener.pause = true;
                frozenAt = Time.unscaledTimeAsDouble;
                frozen = true;
            }
            return pauseGain;
        }

        private static float SmoothMix(float progress) => progress * progress * (3f - 2f * progress);

        internal static void Reset()
        {
            if (RuntimeManager.IsInitialized && bus.isValid())
            {
                if (frozen) bus.setPaused(false);
                if (mix != 0f) bus.setVolume(1f);
                if (group.hasHandle()) bus.unlockChannelGroup();
            }
            if (mix != 0f)
            {
                AudioListener.volume = listenerGain;
                AudioListener.pause = listenerPaused;
            }
            if (frozen) frozenDuration += Time.unscaledTimeAsDouble - frozenAt;
            group.clearHandle();
            bus.clearHandle();
            mix = 0f;
            frozen = false;
        }

        private static void Check(RESULT result)
        {
            if (result != RESULT.OK) throw new InvalidOperationException(Error.String(result));
        }
    }
}
