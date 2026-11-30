using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Capstone.Audio
{
    // CommunicationsSignalWave presents each broadcast on its own world-space scene root.
    // Its persistent curve texture is regenerated exactly once per transmitted pulse.
    internal sealed class Milestone3TowerSignalAudio
    {
        private static readonly int CurveProfile = Shader.PropertyToID("_CurveProfile");
        private static readonly int Front = Shader.PropertyToID("_Front");
        private readonly Shader waveShader = Shader.Find("AnimalGame/Communications Signal Wave");
        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        private readonly List<GameObject> roots = new List<GameObject>();
        private readonly List<Wave> waves = new List<Wave>();
        private readonly Milestone3AudioVoices voices;
        private Scene scene;
        private int rootCount = -1;
        private float nextDiscovery;

        private sealed class Wave
        {
            internal MeshRenderer Renderer;
            internal Texture Profile;
            internal uint Version;
            internal bool SawIdle;
            internal Milestone3AudioVoices.TowerSignalVoice Voice;
        }

        internal Milestone3TowerSignalAudio(Milestone3AudioVoices voices) => this.voices = voices;

        internal void Tick(Scene playerScene, float deltaTime)
        {
            if (scene != playerScene)
            {
                StopVoices();
                waves.Clear();
                scene = playerScene;
                rootCount = -1;
                nextDiscovery = 0f;
            }
            if (Time.unscaledTime >= nextDiscovery)
            {
                nextDiscovery = Time.unscaledTime + .5f;
                if (rootCount != scene.rootCount) Discover();
            }
            for (int i = waves.Count - 1; i >= 0; i--)
            {
                Wave wave = waves[i];
                if (wave.Renderer == null)
                {
                    wave.Voice.Stop();
                    waves.RemoveAt(i);
                    rootCount = -1;
                    continue;
                }
                Observe(wave);
                wave.Voice.Tick(deltaTime);
            }
        }

        private void Discover()
        {
            rootCount = scene.rootCount;
            if (roots.Capacity <= rootCount) roots.Capacity = rootCount + 8;
            scene.GetRootGameObjects(roots);
            foreach (GameObject root in roots)
            {
                if (!root.TryGetComponent(out MeshRenderer renderer) || renderer.sharedMaterial == null
                    || renderer.sharedMaterial.shader != waveShader) continue;
                bool known = false;
                foreach (Wave wave in waves)
                    if (wave.Renderer == renderer) { known = true; break; }
                if (!known) waves.Add(new Wave { Renderer = renderer, Voice = new Milestone3AudioVoices.TowerSignalVoice(voices) });
            }
            roots.Clear();
        }

        private void Observe(Wave wave)
        {
            // An off-screen wave still transmits. Camera culling and hidden roof geometry are irrelevant.
            if (!wave.Renderer.enabled || !wave.Renderer.gameObject.activeInHierarchy)
            {
                if (!wave.SawIdle && wave.Profile == null && wave.Renderer.HasPropertyBlock())
                {
                    wave.Renderer.GetPropertyBlock(properties);
                    wave.Profile = properties.GetTexture(CurveProfile);
                    if (wave.Profile != null) wave.Version = wave.Profile.updateCount;
                }
                wave.SawIdle = true;
                return;
            }
            bool emitted;
            if (wave.Profile == null)
            {
                wave.Renderer.GetPropertyBlock(properties);
                wave.Profile = properties.GetTexture(CurveProfile);
                if (wave.Profile == null) return;
                // On first binding, an already travelling wave is a baseline. Allow its opening frame.
                emitted = wave.SawIdle || properties.GetFloat(Front) <= wave.Renderer.sharedMaterial.GetFloat(Front) + .0015f;
            }
            else emitted = wave.Profile.updateCount != wave.Version;
            wave.Version = wave.Profile.updateCount;
            if (emitted) wave.Voice.Play(wave.Renderer.transform.position);
        }

        internal void StopVoices()
        {
            foreach (Wave wave in waves)
            {
                wave.Voice.Stop();
                // A replacement or returning receiver joins at the current wave.
                // Pulses already sent while it was unbound have no new emission edge.
                if (wave.Profile != null) wave.Version = wave.Profile.updateCount;
                wave.SawIdle = false;
            }
        }
    }
}
