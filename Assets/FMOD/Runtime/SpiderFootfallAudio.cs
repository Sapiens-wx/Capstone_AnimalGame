using System;
using System.IO;
using AnimalGame.MapTest;
using FMOD;
using FMOD.Studio;
using FMODUnity;
using UnityEngine;

namespace Capstone.Audio
{
    internal enum SpiderFootfallSurface { Hard, Soft, Grit, Water }

    internal sealed class SpiderFootfallAudio : IDisposable
    {
        private const int Variants = 3;
        private readonly Sound[] samples = new Sound[4 * Variants];
        private readonly int[] lastVariant = { -1, -1, -1, -1 };
        private readonly System.Random random = new System.Random();
        // Let the preceding contacts ring out across a change of material.
        private readonly Channel[] channels = new Channel[3];
        private int nextChannel;
        private Bus masterBus;

        internal static SpiderFootfallSurface SurfaceFor(TerrainKind terrain)
        {
            switch (terrain)
            {
                case TerrainKind.Grass:
                case TerrainKind.GrassTest:
                case TerrainKind.Grassland:
                case TerrainKind.Snow:
                case TerrainKind.Web: return SpiderFootfallSurface.Soft;
                case TerrainKind.Dirt:
                case TerrainKind.Sand:
                case TerrainKind.Gravel: return SpiderFootfallSurface.Grit;
                case TerrainKind.Water: return SpiderFootfallSurface.Water;
                default: return SpiderFootfallSurface.Hard;
            }
        }

        internal void Preload()
        {
            if (masterBus.hasHandle()) return;
            try
            {
                masterBus = RuntimeManager.GetBus("bus:/");
                string folder = Path.Combine(Application.streamingAssetsPath, "SpiderLegFoley");
                var core = RuntimeManager.CoreSystem;
                for (int i = 0; i < samples.Length; i++)
                {
                    string file = $"{(SpiderFootfallSurface)(i / Variants)}_0{i % Variants + 1}.wav";
                    RESULT result = core.createSound(Path.Combine(folder, file),
                        MODE.CREATESAMPLE | MODE._2D | MODE.LOOP_OFF, out samples[i]);
                    if (result != RESULT.OK) throw new IOException($"{file}: {Error.String(result)}");
                }
            }
            catch (Exception error)
            {
                Dispose();
                UnityEngine.Debug.LogWarning($"[Spider Footfalls] {error.Message}");
            }
        }

        internal void Play(SpiderFootfallSurface surface, float strength)
        {
            if (!masterBus.hasHandle()) return;
            int group = (int)surface;
            int previous = lastVariant[group];
            int variant = previous < 0 ? random.Next(Variants) : (previous + 1 + random.Next(Variants - 1)) % Variants;
            bool lockedHere = false;
            try
            {
                // The active ambience normally keeps this Studio group instantiated.
                // On a silent map, request it only while connecting the Core channel.
                if (masterBus.getChannelGroup(out ChannelGroup route) != RESULT.OK)
                {
                    var result = masterBus.lockChannelGroup();
                    if (result != RESULT.ERR_ALREADY_LOCKED) Check(result);
                    lockedHere = result == RESULT.OK;
                    Check(RuntimeManager.StudioSystem.flushCommands());
                    Check(masterBus.getChannelGroup(out route));
                }
                ref Channel channel = ref channels[nextChannel];
                if (channel.hasHandle()) channel.stop();
                Check(RuntimeManager.CoreSystem.playSound(samples[group * Variants + variant], route, true, out channel));
                Check(channel.setVolume(strength));
                Check(channel.setPaused(false));
                lastVariant[group] = variant;
                nextChannel = (nextChannel + 1) % channels.Length;
            }
            catch (Exception error)
            {
                Stop();
                UnityEngine.Debug.LogWarning($"[Spider Footfalls] {error.Message}");
            }
            finally
            {
                if (lockedHere) masterBus.unlockChannelGroup();
            }
        }

        internal void Stop()
        {
            for (int i = 0; i < channels.Length; i++)
            {
                if (!channels[i].hasHandle()) continue;
                if (RuntimeManager.IsInitialized) channels[i].stop();
                channels[i].clearHandle();
            }
        }

        public void Dispose()
        {
            Stop();
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].hasHandle() && RuntimeManager.IsInitialized) samples[i].release();
                samples[i].clearHandle();
            }
            masterBus.clearHandle();
        }

        private static void Check(RESULT result)
        {
            if (result != RESULT.OK) throw new InvalidOperationException(Error.String(result));
        }
    }
}
