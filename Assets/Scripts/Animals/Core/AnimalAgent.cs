using System.Collections.Generic;
using AnimalGame.MapTest;
using AnimalGame.Rendering;
using UnityEngine;

namespace AnimalGame.Animals
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(HeightMapPlacedObject), typeof(AnimalMotor), typeof(AnimalPerception))]
    [RequireComponent(typeof(AnimalSoundEmitter), typeof(AnimalBody), typeof(AnimalView))]
    [AddComponentMenu("Animal Game/Animals/Animal Agent")]
    public sealed class AnimalAgent : MonoBehaviour
    {
        private static readonly HashSet<AnimalAgent> activeAgents = new();
        [SerializeField] private AnimalSpeciesConfig config;
        [SerializeField] private AnimalBehaviourSet behaviourSet;
        [SerializeField] private AnimalPlaceholderView placeholderView;
        [SerializeField] private AnimalSoundEmitter soundEmitter;
        [Tooltip("Animals with the same non-empty ID in this scene form a group, including mixed species.")]
        [SerializeField] private string groupId;
        [Tooltip("Keep this scene placement dormant until the player comes within the normal animal view range.")]
        [SerializeField] private bool waitForPlayerInRange;
        public AnimalSpeciesConfig Config => config;
        public AnimalBehaviourSet Behaviour => behaviourSet;
        public bool SupportsAggression => behaviourSet != null && behaviourSet.SupportsAggression;
        public AnimalState ThreatResponse => behaviourSet != null ? behaviourSet.ThreatResponse : AnimalState.Curious;
        public bool CanAcceptSocialAction => CurrentState == AnimalState.Daily && behaviourSet != null
            && behaviourSet.CanAcceptSocialAction && !Brain.HasOverrideAction;
        public static IEnumerable<AnimalAgent> ActiveAgents => activeAgents;
        internal static int ActiveAgentCount => activeAgents.Count;
        public AnimalMotor Motor { get; private set; }
        public AnimalPerception Perception { get; private set; }
        public AnimalPlaceholderView PlaceholderView => placeholderView;
        public AnimalSoundEmitter SoundEmitter => soundEmitter;
        public MapTestSceneController Map { get; private set; }
        // Compatibility anchor for returning to a specific tree/water site, not an activity boundary.
        public Vector2 HomeMapPosition { get; private set; }
        public Vector2 ActivityCenter => behaviourSet.ActivityCenter;
        public AnimalState CurrentState => Brain?.State ?? AnimalState.Daily;
        public AnimalState DailyPhotoState => Brain != null ? Brain.PhotoState : AnimalState.Daily;
        public bool PerceptionSuppressed { get; private set; }
        private bool concealed;
        public bool IsHidden => concealed || CurrentState == AnimalState.Hiding || CurrentState == AnimalState.Despawned;
        public void SetConcealed(bool hidden)
        {
            concealed = hidden;
            placeholderView?.SetSubmergeProgress(hidden ? 1f : 0f);
            body?.MarkSpatialDirty();
        }
        public bool IsPresent => initialized && !IsHidden && !Health.IsDead;
        public bool IsInitialized => initialized;
        public AnimalRuntime Runtime { get; private set; }
        public AnimalContext Context { get; private set; }
        public AnimalBrain Brain { get; private set; }
        public AnimalHealth Health { get; private set; }
        public AnimalDailyScheduler DailyScheduler { get; private set; }
        public AnimalSimulation Simulation { get; private set; }
        public AnimalSnapshot Snapshot => new AnimalSnapshot(this);
        public int ReactionVersion { get; private set; }
        public bool IsCalmReady => CurrentState != AnimalState.Curious
            || (!Perception.HasThreatInRange && outsideAlertTimer >= config.CuriousLostPlayerDelaySeconds);
        private AnimalBody body;
        private bool initialized, rejected;
        private float reactionCountdown, outsideAlertTimer, detectionGraceRemaining;
        private SpriteRenderer[] playerUiVisibilityRenderers;
        private AnimalAction aggressiveAction;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistry() { activeAgents.Clear(); }

        private void OnEnable()
        {
            playerUiVisibilityRenderers = GetComponentsInChildren<SpriteRenderer>(true);
            PlayerUiOrganicVisibility.RegisterRenderers(playerUiVisibilityRenderers);
            if (gameObject.scene.IsValid()) activeAgents.Add(this);
            if (Application.isPlaying)
            {
                Simulation = AnimalSimulation.ForScene(gameObject.scene);
                Simulation.Register(this);
            }
        }
        private void OnDisable()
        {
            activeAgents.Remove(this);
            Simulation?.Unregister(this);
            // A temporary disable preserves identity; only Despawn removes it permanently.
        }
        private void OnDestroy()
        {
            Brain?.Stop();
            Runtime?.Group?.Remove(this);
            activeAgents.Remove(this);
            Simulation?.Unregister(this);
            PlayerUiOrganicVisibility.UnregisterRenderers(playerUiVisibilityRenderers);
        }
        public void SimulationTick(float deltaTime)
        {
            if (rejected) return;
            if (!initialized)
            {
                if (waitForPlayerInRange)
                {
                    AnimalWorldQuery world = Simulation.World;
                    if (world.Player == null || world.InitialViewRadiusMeters <= 0f || world.IsBeyondView(this))
                        return;
                }
                if (!TryInitialize()) return;
            }
            if (deltaTime <= 0f) return;
            Runtime.Time = Simulation.Time;
            if (Simulation.World.IsBeyondView(this)) { Despawn(); return; }
            if (Health.IsDead)
            {
                Health.Tick(deltaTime);
                if (Health.CorpseRemaining <= .00001f) Despawn();
                return;
            }
            detectionGraceRemaining = Mathf.Max(0f, detectionGraceRemaining - deltaTime);
            if (!IsHidden && !behaviourSet.IgnoresThreats && !PerceptionSuppressed && detectionGraceRemaining <= 0f && Perception.TickDetection(deltaTime))
                NotifyThreat(Perception.PrimaryThreat, true);
            Brain.Tick(deltaTime);
            if (Runtime.Removed) return;
            Motor.Tick(deltaTime);
            soundEmitter?.Tick(deltaTime);
        }
        public void ConfigureEditorDefaults(AnimalSpeciesConfig speciesConfig, AnimalBehaviourSet speciesBehaviour, AnimalPlaceholderView view)
        { config = speciesConfig; behaviourSet = speciesBehaviour; placeholderView = view; }
        public void SetPerceptionSuppressed(bool suppressed) { PerceptionSuppressed = suppressed; }
        public void ReturnToDaily()
        {
            if (!CanAct) return;
            detectionGraceRemaining = 0f;
            Perception.ResetDetection();
            Brain.Request(AnimalState.Daily);
        }
        public void BeginHiding() { if (CanAct && !IsHidden) Brain.Request(AnimalState.Hiding); }
        public void CompleteHiding()
        {
            if (!CanAct || CurrentState != AnimalState.Hiding) return;
            detectionGraceRemaining = config.PostReappearGraceDurationSeconds;
            Perception.ResetDetection();
            Brain.Request(AnimalState.Daily);
        }
        public void Despawn()
        {
            if (Runtime != null && Runtime.Removed) return;
            if (Runtime != null) Runtime.Removed = true;
            Brain?.Request(AnimalState.Despawned);
            Runtime?.Group?.Remove(this);
            Motor?.Stop();
            if (body != null) body.MarkSpatialDirty();
            if (Application.isPlaying) Destroy(gameObject);
        }
        private bool CanAct => initialized && !Health.IsDead && !Runtime.Removed;
        public bool TryInitialize(bool spawnedAtRuntime = false)
        {
            if (initialized) return true;
            if (rejected) return false;
            if (config == null) return Reject("Animal Agent has no species configuration.");
            HeightMapPlacedObject placed = GetComponent<HeightMapPlacedObject>();
            Map = placed != null ? placed.Map : null;
            if (Map == null)
                foreach (GameObject root in gameObject.scene.GetRootGameObjects())
                { Map = root.GetComponentInChildren<MapTestSceneController>(); if (Map != null) break; }
            if (Map == null || !Map.HasGeneratedMap || Map.IsHeightTileUnloadedAtWorldPosition(transform.position)) return false;
            if (!Map.TrySampleWorldPosition(transform.position, out Vector2 home, out _))
                return Reject("Animal spawn is outside the generated map.");
            Motor = GetComponent<AnimalMotor>();
            Perception = GetComponent<AnimalPerception>();
            body = GetComponent<AnimalBody>();
            if (body == null) body = gameObject.AddComponent<AnimalBody>();
            if (behaviourSet == null) behaviourSet = GetComponent<AnimalBehaviourSet>();
            if (behaviourSet == null) behaviourSet = gameObject.AddComponent<GenericAnimalBehaviour>();
            if (placeholderView == null) placeholderView = GetComponent<AnimalPlaceholderView>();
            if (soundEmitter == null) soundEmitter = GetComponent<AnimalSoundEmitter>();
            if (Simulation == null) Simulation = AnimalSimulation.ForScene(gameObject.scene);
            Simulation.Register(this);
            Runtime = new AnimalRuntime { Time = Simulation.Time };
            Context = new AnimalContext(this);
            DailyScheduler = new AnimalDailyScheduler(Context);
            Health = new AnimalHealth(config);
            Health.Died += Die;
            HomeMapPosition = home;
            Motor.Initialize(Map, config);
            body.Initialize(this);
            if (!Motor.CanOccupyMapPosition(home, behaviourSet is TreeBirdBehaviour))
                return spawnedAtRuntime ? false : Reject("Animal spawn overlaps an obstacle or another actor.");
            Perception.Initialize(Map, config);
            if (spawnedAtRuntime && behaviourSet is TreeBirdBehaviour bird) bird.KeepSpawnPosition();
            behaviourSet.Initialize(this);
            soundEmitter?.Initialize(this);
            placeholderView?.RestoreVisibleAppearance();
            Brain = new AnimalBrain(Context, behaviourSet);
            initialized = true;
            Simulation.GetGroup(groupId)?.Add(this);
            Brain.Request(AnimalState.Daily);
            body.MarkSpatialDirty();
            return true;
        }
        private bool Reject(string message)
        {
            rejected = true;
            Debug.LogError(message, this);
            enabled = false;
            if (Application.isPlaying) gameObject.SetActive(false);
            return false;
        }
        internal void OnStateEntered(AnimalState state, AnimalState previousState)
        {
            PerceptionSuppressed = state == AnimalState.Hiding || state == AnimalState.Dead || state == AnimalState.Despawned;
            outsideAlertTimer = 0f;
            reactionCountdown = config.ReactionIntervalSeconds;
            body?.MarkSpatialDirty();
            if (state == AnimalState.Dead)
            {
                AnimalView view = GetComponent<AnimalView>();
                if (view == null) view = gameObject.AddComponent<AnimalView>();
                view.ShowCorpse(this);
                body.BecomeCorpse();
            }
            if (state == AnimalState.Fleeing || state == AnimalState.Aggressive)
            {
                if (state == AnimalState.Fleeing && previousState != AnimalState.Fleeing)
                    soundEmitter?.PlayActivityClip(config.FleeEntryClip);
                ReactionVersion++;
                Runtime.Group?.Reaction(this, Perception.PrimaryThreat);
            }
        }
        public void NotifyPhotographed(Transform photographer)
        {
            if (!CanAct) return;
            Perception.Remember(photographer);
            Brain.Request(AnimalState.Fleeing);
        }

        public void NotifyThreat(Transform threat, bool broadcast = true)
        {
            if (!CanAct || IsHidden || behaviourSet.IgnoresThreats || Perception.IsIgnoredThreat(threat)) return;
            Perception.Remember(threat);
            if (CurrentState != AnimalState.Fleeing && CurrentState != AnimalState.Aggressive && CurrentState != AnimalState.Curious)
                Brain.Request(ThreatResponse);
            if (broadcast) Runtime.Group?.Alert(this, threat);
        }
        public void ForceGroupReaction(Transform threat)
        {
            if (!CanAct || IsHidden || behaviourSet.IgnoresThreats || Perception.IsIgnoredThreat(threat)) return;
            Perception.Remember(threat);
            float flee = config.BaseFleeChancePerCheck, aggression = SupportsAggression ? config.BaseAggressionChancePerCheck : 0f;
            float total = flee + aggression;
            bool angry = SupportsAggression && (total <= 0f ? Random.value < .5f : Random.value * total < aggression);
            Brain.Request(angry ? AnimalState.Aggressive : AnimalState.Fleeing);
        }
        internal void TickCurious(float deltaTime)
        {
            bool hasThreat = Perception.TryGetThreatProximity(out float proximity);
            behaviourSet.MoveWhileCurious(deltaTime);
            behaviourSet.TickCurious(deltaTime);
            if (!hasThreat)
            {
                outsideAlertTimer += deltaTime;
                if (outsideAlertTimer >= config.CuriousLostPlayerDelaySeconds && (Runtime.Group == null || Runtime.Group.CanCalm())) ReturnToDaily();
                return;
            }
            outsideAlertTimer = 0f;
            reactionCountdown -= deltaTime;
            if (reactionCountdown > 0f) return;
            reactionCountdown = config.ReactionIntervalSeconds;
            float flee = config.BaseFleeChancePerCheck * Mathf.Lerp(1f, config.NearestFleeMultiplier, proximity);
            float angry = SupportsAggression ? config.BaseAggressionChancePerCheck * Mathf.Lerp(1f, config.NearestAggressionMultiplier, proximity) : 0f;
            float normalization = Mathf.Max(1f, flee + angry);
            float roll = Random.value;
            if (roll < angry / normalization) Brain.Request(AnimalState.Aggressive);
            else if (roll < (angry + flee) / normalization) Brain.Request(AnimalState.Fleeing);
        }
        public bool ReceiveDamage(float damage, Transform attacker, bool notifyThreat = true)
        {
            if (!CanAct || IsHidden) return false;
            AnimalState stateWhenHit = CurrentState;
            bool applied = Health.Damage(damage);
            if (applied) behaviourSet.OnDamaged(attacker, stateWhenHit);
            if (applied && !Health.IsDead && notifyThreat) NotifyThreat(attacker);
            return applied;
        }
        private void Die()
        {
            Runtime.IsDead = true;
            Brain.Request(AnimalState.Dead);
            Runtime.Group?.Remove(this);
            Motor.Stop();
        }
        internal void EnterAggressiveAction()
        { aggressiveAction = behaviourSet.CreateAggressiveAction(); aggressiveAction.Enter(Context); }
        internal void TickAggressive(float dt)
        { if (aggressiveAction.Tick(Context, dt) != AnimalActionStatus.Running) ReturnToDaily(); }
        internal void ExitAggressiveAction() { aggressiveAction?.Exit(Context); aggressiveAction = null; }
        public bool StartHunt(AnimalAgent target = null)
        {
            if (!CanAct || !config.CanHunt || CurrentState != AnimalState.Daily) return false;
            return Brain.StartAction(new HuntAction(target));
        }
    }
}
