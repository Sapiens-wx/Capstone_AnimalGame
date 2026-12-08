using System.Collections.Generic;
using UnityEngine;

namespace AnimalGame.Animals
{
    [CreateAssetMenu(
        fileName = "AnimalSpeciesConfig",
        menuName = "Animal Game/Animals/Animal Species Config")]
    public sealed class AnimalSpeciesConfig : ScriptableObject
    {
        [Header("World Audio")]
        [SerializeField] private AudioClip peckEntryClip;
        [SerializeField] private AudioClip fleeEntryClip;
        [Tooltip("One clip is selected when the animal notices the player before fleeing.")]
        [SerializeField] private List<AudioClip> playerAlertClips = new();
        [Tooltip("One clip is selected when the animal begins howling.")]
        [SerializeField] private List<AudioClip> howlEntryClips = new();
        [Tooltip("One clip is selected at random whenever the call timer elapses.")]
        [SerializeField] private List<AudioClip> randomCallClips = new();
        [Tooltip("Random delay between calls in gameplay seconds when clips are assigned.")]
        [SerializeField] private Vector2 randomCallIntervalSeconds = new Vector2(8f, 16f);
        [Tooltip("Playback volume for this species' world audio clips before distance attenuation.")]
        [SerializeField, Range(0f, 1f)] private float worldAudioVolume = 1f;
        [Tooltip("Player distance in map meters where audio becomes silent. Zero disables attenuation when the view radius multiplier is also zero.")]
        [SerializeField, Min(0f)] private float audioAttenuationDistanceMeters;
        [Tooltip("When positive, use this multiple of the current player view radius instead of a fixed distance.")]
        [SerializeField, Min(0f)] private float audioAttenuationViewRadiusMultiplier;

        public AudioClip PeckEntryClip => peckEntryClip;
        public AudioClip FleeEntryClip => fleeEntryClip;
        public bool HasRandomCalls => randomCallClips.Count > 0;
        public float WorldAudioVolume => Mathf.Clamp01(worldAudioVolume);
        public float AudioAttenuationDistanceMeters => Mathf.Max(0f, audioAttenuationDistanceMeters);
        public float AudioAttenuationViewRadiusMultiplier => Mathf.Max(0f, audioAttenuationViewRadiusMultiplier);

        internal AudioClip ChoosePlayerAlertClip() => playerAlertClips.Count == 0
            ? null : playerAlertClips[Random.Range(0, playerAlertClips.Count)];

        internal AudioClip ChooseHowlEntryClip() => howlEntryClips.Count == 0
            ? null : howlEntryClips[Random.Range(0, howlEntryClips.Count)];

        internal AudioClip ChooseRandomCallClip() => randomCallClips[Random.Range(0, randomCallClips.Count)];

        public float ChooseRandomCallInterval()
        {
            float minimum = Mathf.Max(.05f, randomCallIntervalSeconds.x);
            return Random.Range(minimum, Mathf.Max(minimum, randomCallIntervalSeconds.y));
        }

        [Header("Life And Corpse")]
        [SerializeField, Min(1f)] private float maximumHealth = 100f;
        [SerializeField] private Vector2 initialHealthRange = new Vector2(60f, 100f);
        [SerializeField, Min(.01f)] private float corpseNutrition = 100f;
        [SerializeField] private Sprite corpseSprite;

        [Header("Hunting And Combat")]
        [SerializeField] private bool canClimbTrees;
        public bool CanClimbTrees => canClimbTrees;
        [SerializeField] private AnimalActionDefinition escapeAction;
        [SerializeField] private List<AnimalSpeciesConfig> preySpecies = new();
        [SerializeField, Min(.1f)] private float huntingRadiusMeters = 20f;
        [SerializeField, Min(.1f)] private float chaseRadiusMeters = 30f;
        [SerializeField, Min(.1f)] private float huntTimeoutSeconds = 180f;
        [SerializeField, Min(0f)] private float attackDamage = 15f;
        [SerializeField, Min(0f)] private float aggressiveSpeedMetersPerSecond = 3f;
        [SerializeField, Min(.1f)] private float aggressiveRadiusMeters = 15f;
        [SerializeField, Min(0f)] private float attackPaddingMeters = .1f;
        [SerializeField, Min(0f)] private float impactRadiusMeters = .5f;
        [SerializeField] private Vector2 knockbackDamageRange = new Vector2(0f, 100f);
        [SerializeField] private Vector2 knockbackDistanceRange = new Vector2(.1f, 2f);
        [SerializeField, Min(.1f)] private float groupFollowRadiusMeters = 8f;

        public float MaximumHealth => Mathf.Max(1f, maximumHealth);
        public AnimalActionDefinition EscapeAction => escapeAction;
        public float MinimumInitialHealth => Mathf.Clamp(Mathf.Min(initialHealthRange.x, initialHealthRange.y), .01f, MaximumHealth);
        public float MaximumInitialHealth => Mathf.Clamp(Mathf.Max(initialHealthRange.x, initialHealthRange.y), MinimumInitialHealth, MaximumHealth);
        public float CorpseNutrition => Mathf.Max(.01f, corpseNutrition);
        public Sprite CorpseSprite => corpseSprite;
        public float HuntingRadiusMeters => Mathf.Max(.1f, huntingRadiusMeters);
        public float ChaseRadiusMeters => Mathf.Max(.1f, chaseRadiusMeters);
        public float HuntTimeoutSeconds => Mathf.Max(.1f, huntTimeoutSeconds);
        public float AttackDamage => Mathf.Max(0f, attackDamage);
        public float AggressiveSpeed => Mathf.Max(0f, aggressiveSpeedMetersPerSecond);
        public float AggressiveRadius => Mathf.Max(.1f, aggressiveRadiusMeters);
        public float AttackPadding => Mathf.Max(0f, attackPaddingMeters);
        public float ImpactRadius => Mathf.Max(0f, impactRadiusMeters);
        public float GroupFollowRadius => Mathf.Max(.1f, groupFollowRadiusMeters);
        public bool CanHunt => preySpecies != null && preySpecies.Count > 0;
        public bool Eats(AnimalSpeciesConfig prey) => prey != null && preySpecies != null && preySpecies.Contains(prey);
        public float KnockbackDistance(float damage) => Mathf.Lerp(
            Mathf.Max(0f, knockbackDistanceRange.x), Mathf.Max(0f, knockbackDistanceRange.y),
            Mathf.InverseLerp(knockbackDamageRange.x, Mathf.Max(knockbackDamageRange.x + .001f, knockbackDamageRange.y), damage));

        [Header("Activity And Movement")]
        [SerializeField, Min(0f)] private float maximumWalkWaterDepthMeters = 1000f;
        public float MaximumWalkWaterDepthMeters => maximumWalkWaterDepthMeters;
        [SerializeField, Range(0f, 90f)] private float maximumWalkSlopeDegrees = 90f;
        [SerializeField, Range(0f, 90f)] private float slideSlopeDegrees = 55f;
        public float MaximumWalkSlopeDegrees => Mathf.Clamp(maximumWalkSlopeDegrees, 0f, 90f);
        public float SlideSlopeDegrees => Mathf.Clamp(slideSlopeDegrees, 0f, 90f);
        [Tooltip("Local target-search distance, not a boundary around the spawn point. Legacy water searches retain their authored range.")]
        [SerializeField, Min(0.1f)] private float activityRadiusMeters = 10f;
        [SerializeField, Min(0f)] private float dailyMoveSpeedMetersPerSecond = 1.15f;
        [SerializeField, Min(0f)] private float fleeSpeedMetersPerSecond = 2.8f;
        [SerializeField, Min(0f)] private float turnSpeedDegreesPerSecond = 420f;
        [Tooltip("Facing speed multiplier for small turns of up to 45 degrees.")]
        [SerializeField, Range(.01f, 1f)] private float shallowTurnSpeedMultiplier = 1f;
        [SerializeField, Min(0.01f)] private float arrivalDistanceMeters = 0.18f;
        [SerializeField, Min(0f)] private float bodyRadiusMeters = 0.16f;
        [SerializeField, Min(0.1f)] private float maximumTravelTimeSeconds = 18f;

        [Header("Daily Behaviour Weights And Durations")]
        [SerializeField] private List<AnimalDailyBehaviourSettings>
            dailyBehaviours = new List<AnimalDailyBehaviourSettings>
            {
                new AnimalDailyBehaviourSettings(
                    AnimalDailyBehaviourKind.EatAtNearbyPlant,
                    1f,
                    3f,
                    6f),
                new AnimalDailyBehaviourSettings(
                    AnimalDailyBehaviourKind.RoamAndLook,
                    1.35f,
                    3f,
                    7f),
                new AnimalDailyBehaviourSettings(
                    AnimalDailyBehaviourKind.TravelToPlantAndEat,
                    1.5f,
                    4f,
                    8f),
                new AnimalDailyBehaviourSettings(
                    AnimalDailyBehaviourKind.DiveAndResurface,
                    1f,
                    4f,
                    8f)
            };

        [Header("Food Preferences")]
        [SerializeField] private List<AnimalFoodPreference> foodPreferences =
            new List<AnimalFoodPreference>
            {
                new AnimalFoodPreference(AnimalFoodType.Bush, 1f),
                new AnimalFoodPreference(AnimalFoodType.Lotus, 1f),
                new AnimalFoodPreference(AnimalFoodType.Australis, 1f)
            };
        [SerializeField, Min(0f)] private float nearbyFoodDistanceMeters = 1.6f;
        [SerializeField, Min(0f)] private float foodApproachPaddingMeters = 0.08f;

        [Header("Idle Looking")]
        [SerializeField] private Vector2 lookIntervalSeconds = new Vector2(0.65f, 1.4f);
        [SerializeField, Range(0f, 180f)] private float lookAngleDegrees = 75f;

        [Header("Diving")]
        [SerializeField, Min(0f)] private float minimumDiveWaterDepthMeters = 0.05f;
        [SerializeField, Min(0.1f)] private float resurfaceRadiusMeters = 2.5f;
        [SerializeField, Min(0.01f)] private float submergeTransitionSeconds = 0.35f;
        [SerializeField, Min(0.1f)] private float waterSearchSpacingMeters = 1.5f;

        [Header("Alert Detection")]
        [SerializeField, Min(0.1f)] private float alertRadiusMeters = 8f;
        [SerializeField, Min(0.05f)] private float detectionIntervalSeconds = 0.3f;
        [SerializeField, Range(0f, 1f)] private float baseDetectionChancePerCheck = 0.08f;
        [SerializeField, Min(1f)] private float nearestDetectionMultiplier = 3f;
        [SerializeField, Min(0.01f)] private float playerSpeedForMaximumBonus = 3f;
        [SerializeField, Min(1f)] private float maximumPlayerSpeedDetectionMultiplier = 2f;
        [Tooltip("Full forward angle that receives the unobstructed direct-sight detection bonus. Players outside this cone can still be detected through hearing.")]
        [SerializeField, Range(0f, 360f)] private float directVisionAngleDegrees = 120f;
        [Tooltip("Additional chance multiplier when no solid map prop blocks the direct line to the player. This is a bonus only; hearing still works through cover and has no facing-angle requirement.")]
        [SerializeField, Min(1f)] private float directLineOfSightDetectionMultiplier = 1.5f;

        [Header("Curious Reactions")]
        [SerializeField, Min(0.02f)] private float reactionIntervalSeconds = 0.15f;
        [SerializeField, Range(0f, 1f)] private float baseFleeChancePerCheck = 0.05f;
        [SerializeField, Min(1f)] private float nearestFleeMultiplier = 2.5f;
        [SerializeField, Range(0f, 1f)] private float baseAggressionChancePerCheck;
        [SerializeField, Min(1f)] private float nearestAggressionMultiplier = 1f;
        [SerializeField, Min(0f)] private float curiousLostPlayerDelaySeconds = 2.5f;

        [Header("Frightened Hiding And Return")]
        [Tooltip("Random duration spent fully hidden after a frightened escape, before checking whether it is safe to return.")]
        [SerializeField] private Vector2 frightenedHideDurationSeconds =
            new Vector2(6f, 10f);
        [Tooltip("How often a hidden animal retries its safe return check after the minimum hiding time has elapsed.")]
        [SerializeField, Min(0.05f)]
        private float hideSafetyCheckIntervalSeconds = 0.75f;
        [Tooltip("Required player distance from the emergence point, expressed as a multiple of this species' alert radius.")]
        [SerializeField, Min(0f)]
        private float reappearSafeDistanceMultiplier = 1.1f;
        [Tooltip("Detection-free grace period after the animal has fully reappeared.")]
        [SerializeField, Min(0f)]
        private float postReappearGraceDurationSeconds = 1.5f;

        public AnimalSpecies Species => AnimalInfoLibrary.Active.GetSpecies(this);
        public float ActivityRadiusMeters => activityRadiusMeters;
        public float DailyMoveSpeedMetersPerSecond => dailyMoveSpeedMetersPerSecond;
        public float FleeSpeedMetersPerSecond => fleeSpeedMetersPerSecond;
        public float TurnSpeedDegreesPerSecond => turnSpeedDegreesPerSecond;
        public float ShallowTurnSpeedMultiplier => shallowTurnSpeedMultiplier;
        public float ArrivalDistanceMeters => arrivalDistanceMeters;
        public float BodyRadiusMeters => bodyRadiusMeters;
        public float MaximumTravelTimeSeconds => maximumTravelTimeSeconds;
        public IReadOnlyList<AnimalDailyBehaviourSettings> DailyBehaviours =>
            dailyBehaviours;
        public float NearbyFoodDistanceMeters => nearbyFoodDistanceMeters;
        public float FoodApproachPaddingMeters => foodApproachPaddingMeters;
        public Vector2 LookIntervalSeconds => lookIntervalSeconds;
        public float LookAngleDegrees => lookAngleDegrees;
        public float MinimumDiveWaterDepthMeters => minimumDiveWaterDepthMeters;
        public float ResurfaceRadiusMeters => resurfaceRadiusMeters;
        public float SubmergeTransitionSeconds => submergeTransitionSeconds;
        public float WaterSearchSpacingMeters => waterSearchSpacingMeters;
        public float AlertRadiusMeters => alertRadiusMeters;
        public float DetectionIntervalSeconds => detectionIntervalSeconds;
        public float BaseDetectionChancePerCheck => baseDetectionChancePerCheck;
        public float NearestDetectionMultiplier => nearestDetectionMultiplier;
        public float PlayerSpeedForMaximumBonus => playerSpeedForMaximumBonus;
        public float MaximumPlayerSpeedDetectionMultiplier =>
            maximumPlayerSpeedDetectionMultiplier;
        public float DirectVisionAngleDegrees => directVisionAngleDegrees;
        public float DirectLineOfSightDetectionMultiplier =>
            directLineOfSightDetectionMultiplier;
        public float ReactionIntervalSeconds => reactionIntervalSeconds;
        public float BaseFleeChancePerCheck => baseFleeChancePerCheck;
        public float NearestFleeMultiplier => nearestFleeMultiplier;
        public float BaseAggressionChancePerCheck =>
            baseAggressionChancePerCheck;
        public float NearestAggressionMultiplier =>
            nearestAggressionMultiplier;
        public float CuriousLostPlayerDelaySeconds =>
            curiousLostPlayerDelaySeconds;
        public Vector2 FrightenedHideDurationSeconds =>
            frightenedHideDurationSeconds;
        public float HideSafetyCheckIntervalSeconds =>
            hideSafetyCheckIntervalSeconds;
        public float ReappearSafeDistanceMeters => AlertRadiusMeters
                                                   * reappearSafeDistanceMultiplier;
        public float PostReappearGraceDurationSeconds =>
            postReappearGraceDurationSeconds;

        public float ChooseFrightenedHideDuration()
        {
            float minimum = Mathf.Max(
                0f,
                Mathf.Min(
                    frightenedHideDurationSeconds.x,
                    frightenedHideDurationSeconds.y));
            float maximum = Mathf.Max(
                minimum,
                Mathf.Max(
                    frightenedHideDurationSeconds.x,
                    frightenedHideDurationSeconds.y));
            return Random.Range(minimum, maximum);
        }

        public float GetFoodSelectionWeight(AnimalFoodType foodType)
        {
            if (foodPreferences == null)
                return 0f;

            for (int index = 0; index < foodPreferences.Count; index++)
            {
                AnimalFoodPreference preference = foodPreferences[index];
                if (preference != null && preference.FoodType == foodType)
                    return preference.SelectionWeight;
            }

            return 0f;
        }

        public float ChooseLookInterval()
        {
            float minimum = Mathf.Max(0.05f, lookIntervalSeconds.x);
            float maximum = Mathf.Max(minimum, lookIntervalSeconds.y);
            return Random.Range(minimum, maximum);
        }

        private void OnValidate()
        {
            activityRadiusMeters = Mathf.Max(0.1f, activityRadiusMeters);
            dailyMoveSpeedMetersPerSecond = Mathf.Max(
                0f,
                dailyMoveSpeedMetersPerSecond);
            fleeSpeedMetersPerSecond = Mathf.Max(0f, fleeSpeedMetersPerSecond);
            turnSpeedDegreesPerSecond = Mathf.Max(0f, turnSpeedDegreesPerSecond);
            arrivalDistanceMeters = Mathf.Max(0.01f, arrivalDistanceMeters);
            bodyRadiusMeters = Mathf.Max(0f, bodyRadiusMeters);
            maximumTravelTimeSeconds = Mathf.Max(0.1f, maximumTravelTimeSeconds);
            nearbyFoodDistanceMeters = Mathf.Max(0f, nearbyFoodDistanceMeters);
            foodApproachPaddingMeters = Mathf.Max(0f, foodApproachPaddingMeters);
            lookIntervalSeconds.x = Mathf.Max(0.05f, lookIntervalSeconds.x);
            lookIntervalSeconds.y = Mathf.Max(
                lookIntervalSeconds.x,
                lookIntervalSeconds.y);
            minimumDiveWaterDepthMeters = Mathf.Max(
                0f,
                minimumDiveWaterDepthMeters);
            resurfaceRadiusMeters = Mathf.Max(0.1f, resurfaceRadiusMeters);
            submergeTransitionSeconds = Mathf.Max(
                0.01f,
                submergeTransitionSeconds);
            waterSearchSpacingMeters = Mathf.Max(0.1f, waterSearchSpacingMeters);
            alertRadiusMeters = Mathf.Max(0.1f, alertRadiusMeters);
            detectionIntervalSeconds = Mathf.Max(0.05f, detectionIntervalSeconds);
            baseDetectionChancePerCheck = Mathf.Clamp01(
                baseDetectionChancePerCheck);
            nearestDetectionMultiplier = Mathf.Max(
                1f,
                nearestDetectionMultiplier);
            playerSpeedForMaximumBonus = Mathf.Max(
                0.01f,
                playerSpeedForMaximumBonus);
            maximumPlayerSpeedDetectionMultiplier = Mathf.Max(
                1f,
                maximumPlayerSpeedDetectionMultiplier);
            directVisionAngleDegrees = Mathf.Clamp(
                directVisionAngleDegrees,
                0f,
                360f);
            directLineOfSightDetectionMultiplier = Mathf.Max(
                1f,
                directLineOfSightDetectionMultiplier);
            reactionIntervalSeconds = Mathf.Max(0.02f, reactionIntervalSeconds);
            baseFleeChancePerCheck = Mathf.Clamp01(baseFleeChancePerCheck);
            nearestFleeMultiplier = Mathf.Max(1f, nearestFleeMultiplier);
            baseAggressionChancePerCheck = Mathf.Clamp01(
                baseAggressionChancePerCheck);
            nearestAggressionMultiplier = Mathf.Max(
                1f,
                nearestAggressionMultiplier);
            curiousLostPlayerDelaySeconds = Mathf.Max(
                0f,
                curiousLostPlayerDelaySeconds);
            float hideMinimum = Mathf.Max(
                0f,
                Mathf.Min(
                    frightenedHideDurationSeconds.x,
                    frightenedHideDurationSeconds.y));
            float hideMaximum = Mathf.Max(
                hideMinimum,
                Mathf.Max(
                    frightenedHideDurationSeconds.x,
                    frightenedHideDurationSeconds.y));
            frightenedHideDurationSeconds = new Vector2(
                hideMinimum,
                hideMaximum);
            hideSafetyCheckIntervalSeconds = Mathf.Max(
                0.05f,
                hideSafetyCheckIntervalSeconds);
            reappearSafeDistanceMultiplier = Mathf.Max(
                0f,
                reappearSafeDistanceMultiplier);
            postReappearGraceDurationSeconds = Mathf.Max(
                0f,
                postReappearGraceDurationSeconds);

            if (dailyBehaviours != null)
            {
                for (int index = 0; index < dailyBehaviours.Count; index++)
                    dailyBehaviours[index]?.ClampValues();
            }

            if (foodPreferences != null)
            {
                for (int index = 0; index < foodPreferences.Count; index++)
                    foodPreferences[index]?.ClampValues();
            }
        }
    }
}
