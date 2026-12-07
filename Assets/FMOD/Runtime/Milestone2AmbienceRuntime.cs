using System;
using System.IO;
using System.Linq;
using AnimalGame.MapTest;
using AnimalGame.World;
using FMODUnity;
using UnityEngine;
using Hud = AnimalGame.MainUI.MainUI;

namespace Capstone.Audio
{
    [DisallowMultipleComponent]
    public sealed class Milestone2AmbienceRuntime : MonoBehaviour
    {
        public const string SourceRelativePath = "FMOD/SourceAudio/Milestone2/NatureAmbience";
        public const string StreamingRelativePath = "Milestone2/NatureAmbience";
        public const string TowerSourceRelativePath = "FMOD/SourceAudio/Milestone3/Ambience/Tower_Ambience.wav";
        public const string TowerStreamingFile = "Interior/Tower_Ambience.wav";
        public const string PauseSourceRelativePath = "FMOD/SourceAudio/Milestone3/UI/Pause/Pause_Ambience.wav";
        public const string PauseStreamingFile = "Pause/Pause_Ambience.wav";
        private const float CrossfadeSeconds = .46f;
        // Calibrated to 5% above the equally weighted outdoor tracks in integrated level.
        private const float TowerGain = 1.04735f;
        private static readonly int EnclosedRoomFade = Shader.PropertyToID("_EnclosedRoomSurfaceFade");

        [SerializeField, Range(0f, 1f)] private float volume = 1f;

        private static Milestone2AmbienceRuntime instance;
        private StreamVoice outdoor, indoor, pause;
        private string outdoorFile, towerFile, pauseFile;
        private Transform observedFloor;
        private WeatherTower tower;
        private float interiorMix, pauseMix, previousHudOpacity;
        private bool targetInside, targetPaused;
        private FMOD.Studio.Bus masterBus;
        private FMOD.ChannelGroup group;
        private bool busLocked;
        private bool shuttingDown;

        public string SelectedFile { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateRuntime()
        {
            var existing = FindFirstObjectByType<Milestone2AmbienceRuntime>();
            if (existing != null)
            {
                instance = existing;
                existing.shuttingDown = false;
                if (!existing.busLocked)
                    existing.PlayRandomAmbience();
                return;
            }

            new GameObject("Milestone 2 Nature Ambience").AddComponent<Milestone2AmbienceRuntime>();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnEnable()
        {
            if (instance == this)
                PlayRandomAmbience();
        }

        public static bool IsAudioFile(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".wav":
                case ".ogg":
                case ".mp3":
                case ".flac":
                case ".aif":
                case ".aiff":
                    return true;
                default:
                    return false;
            }
        }

        private void PlayRandomAmbience()
        {
            if (shuttingDown || !isActiveAndEnabled || instance != this)
                return;

            StopAmbience();

#if UNITY_EDITOR
            string project = Path.Combine(Application.dataPath, "..");
            string directory = Path.GetFullPath(Path.Combine(project, SourceRelativePath));
            towerFile = Path.GetFullPath(Path.Combine(project, TowerSourceRelativePath));
            pauseFile = Path.GetFullPath(Path.Combine(project, PauseSourceRelativePath));
#else
            string directory = Path.Combine(Application.streamingAssetsPath, StreamingRelativePath);
            towerFile = Path.Combine(directory, TowerStreamingFile);
            pauseFile = Path.Combine(directory, PauseStreamingFile);
#endif

            string[] files;
            try
            {
                files = Directory.Exists(directory)
                    ? Directory.GetFiles(directory).Where(IsAudioFile).OrderBy(path => path, StringComparer.Ordinal).ToArray()
                    : Array.Empty<string>();
                if (files.Length == 0 && !File.Exists(towerFile) && !File.Exists(pauseFile)) return;
                masterBus = RuntimeManager.GetBus("bus:/");
                Check(masterBus.lockChannelGroup(), "Lock master bus");
                busLocked = true;
                Check(RuntimeManager.StudioSystem.flushCommands(), "Flush master bus creation");
                Check(masterBus.getChannelGroup(out group), "Get master bus channel group");
            }
            catch (Exception exception)
            {
                StopAmbience();
                Debug.LogWarning("[Ambience] " + exception.Message);
                return;
            }

            if (files.Length == 0)
                return;

            int first = UnityEngine.Random.Range(0, files.Length);
            for (int offset = 0; offset < files.Length; ++offset)
            {
                string file = files[(first + offset) % files.Length];
                if (!outdoor.TryOpen(file, GameplayPauseMix.GameGroup, volume)) continue;
                outdoorFile = file;
                SelectedFile = Path.GetFileName(file);
                return;
            }
        }

        private void LateUpdate()
        {
            if (!busLocked || shuttingDown) return;
            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            var mover = bootstrap != null ? bootstrap.robot : null;
            var floor = mover != null ? mover.TowerCollisionRoot : null;
            if (floor != observedFloor)
            {
                observedFloor = floor;
                tower = floor != null ? floor.GetComponentInParent<WeatherTower>() : null;
            }

            // Ground is enclosed. On a moving lift the game's room fade also distinguishes
            // the indoor shaft from the east lift, whose lower landing is outdoors.
            bool inside = floor != null && tower != null && (tower.Phase == WeatherTowerPhase.Ground ||
                ((tower.Phase == WeatherTowerPhase.Ascending || tower.Phase == WeatherTowerPhase.Descending)
                 && Shader.GetGlobalFloat(EnclosedRoomFade) >= .5f));
            var hud = Hud.Active;
            float hudOpacity = hud != null && hud.IsPauseMenuActive ? hud.PauseHudOpacity : 1f;
            // The normal HUD fades back in on the first closing frame. Other modal UIs also
            // stop the game clock, so timeScale alone cannot identify the pause menu.
            bool paused = hud != null && hud.IsPauseMenuActive &&
                (hudOpacity < previousHudOpacity || (targetPaused && hudOpacity == previousHudOpacity));
            previousHudOpacity = hudOpacity;
            bool selectionChanged = inside != targetInside || paused != targetPaused;
            if (inside != targetInside)
            {
                targetInside = inside;
                if (inside && !indoor.IsOpen) indoor.TryOpen(towerFile, GameplayPauseMix.GameGroup, 0f);
                if (!inside && !outdoor.IsOpen && outdoorFile != null) outdoor.TryOpen(outdoorFile, GameplayPauseMix.GameGroup, 0f);
            }
            if (paused != targetPaused)
            {
                targetPaused = paused;
                if (paused && !pause.IsOpen) pause.TryOpen(pauseFile, group, 0f);
            }
            if (selectionChanged)
                SelectedFile = paused && pause.IsOpen ? Path.GetFileName(pauseFile)
                    : inside && indoor.IsOpen ? Path.GetFileName(towerFile)
                    : outdoor.IsOpen ? Path.GetFileName(outdoorFile) : null;
            float roomTarget = targetInside && indoor.IsOpen ? 1f : 0f;
            float nextPauseMix = GameplayPauseMix.Tick(paused, Time.unscaledDeltaTime);
            bool moveRoomMix = !PauseMenuAudio.MenuActive && interiorMix != roomTarget;
            if (moveRoomMix || pauseMix != nextPauseMix)
            {
                if (moveRoomMix) interiorMix = Mathf.MoveTowards(interiorMix, roomTarget, Time.unscaledDeltaTime / CrossfadeSeconds);
                pauseMix = nextPauseMix;
                ApplyMix();
            }
            if (interiorMix == 1f && outdoor.IsOpen) outdoor.Close();
            if (interiorMix == 0f && !targetInside && indoor.IsOpen) indoor.Close();
            if (pauseMix == 0f && !targetPaused && pause.IsOpen) pause.Close();
        }

        private void ApplyMix()
        {
            outdoor.SetVolume(volume * (1f - interiorMix));
            indoor.SetVolume(volume * interiorMix * TowerGain);
            pause.SetVolume(volume * pauseMix);
        }

        private struct StreamVoice
        {
            private FMOD.Sound sound;
            private FMOD.Channel channel;
            private uint positionMs;
            public bool IsOpen => channel.hasHandle();

            public bool TryOpen(string file, FMOD.ChannelGroup route, float gain)
            {
                try
                {
                    Check(RuntimeManager.CoreSystem.createStream(file, FMOD.MODE.LOOP_NORMAL | FMOD.MODE._2D, out sound), "Open " + file);
                    Check(RuntimeManager.CoreSystem.playSound(sound, route, true, out channel), "Create ambience channel");
                    if (positionMs > 0) Check(channel.setPosition(positionMs, FMOD.TIMEUNIT.MS), "Resume ambience");
                    Check(channel.setVolume(gain), "Set ambience volume");
                    Check(channel.setPaused(false), "Start ambience");
                    return true;
                }
                catch (Exception exception)
                {
                    Close();
                    Debug.LogWarning("[Ambience] " + exception.Message);
                    return false;
                }
            }

            public void SetVolume(float gain)
            {
                if (IsOpen) channel.setVolume(gain);
            }

            public void Close()
            {
                if (RuntimeManager.IsInitialized)
                {
                    if (IsOpen)
                    {
                        channel.getPosition(out positionMs, FMOD.TIMEUNIT.MS);
                        channel.stop();
                    }
                    if (sound.hasHandle()) sound.release();
                }
                channel.clearHandle();
                sound.clearHandle();
            }
        }

        private static void Check(FMOD.RESULT result, string operation)
        {
            if (result != FMOD.RESULT.OK)
                throw new InvalidOperationException(operation + ": " + FMOD.Error.String(result));
        }

        private void StopAmbience()
        {
            // FMOD may already have been destroyed when Unity shuts down.
            outdoor.Close();
            indoor.Close();
            pause.Close();
            outdoor = indoor = pause = default;
            if (instance == this && busLocked) GameplayPauseMix.Reset();
            if (RuntimeManager.IsInitialized && busLocked && masterBus.isValid()) masterBus.unlockChannelGroup();
            group.clearHandle();
            masterBus.clearHandle();
            busLocked = false;
            observedFloor = null;
            tower = null;
            targetInside = targetPaused = false;
            interiorMix = pauseMix = 0f;
            previousHudOpacity = 1f;
            outdoorFile = null;
            SelectedFile = null;
        }

        private void OnValidate()
        {
            if (RuntimeManager.IsInitialized) ApplyMix();
        }

        private void OnDisable()
        {
            StopAmbience();
        }

        private void OnApplicationQuit()
        {
            shuttingDown = true;
            StopAmbience();
        }

        private void OnDestroy()
        {
            StopAmbience();
            if (instance == this)
                instance = null;
        }
    }
}
