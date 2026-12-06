using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AnimalGame.Animals
{
    public sealed class AnimalWorldQuery
    {
        public RobotMover Player { get; private set; }
        public Camera Camera { get; private set; }
        public Scene Scene { get; }
        private float nextResolve;
        public System.DateTime CalendarDate => SaveSystem.CurrentGameTime;
        public AnimalWorldQuery(Scene scene) { Scene = scene; }
        public void Resolve(float time)
        {
            if (time < nextResolve) return;
            nextResolve = time + 1f;
            if (Player == null)
                foreach (GameObject root in Scene.GetRootGameObjects())
                {
                    Player = root.GetComponentInChildren<RobotMover>();
                    if (Player != null) break;
                }
            if (Camera == null || !Camera.isActiveAndEnabled) Camera = Camera.main;
        }

        private MapTestSceneController viewMap;
        public float InitialViewRadiusMeters { get; private set; }

        public void ConfigureView(MapTestSceneController map, float radius)
        {
            viewMap = map;
            InitialViewRadiusMeters = radius;
        }

        public bool IsBeyondView(AnimalAgent animal)
        {
            if (Player == null || InitialViewRadiusMeters <= 0f) return false;
            var map = viewMap;
            Vector2 position = InteractionShape.ToQuery(animal.transform.position, map);
            float outer = AnimalSpawner.OuterRadiusMultiplier * InitialViewRadiusMeters;
            if ((InteractionShape.ToQuery(Player.MapPosition, map) - position).sqrMagnitude <= outer * outer)
                return false;
            var level = HeightMapPlayerSceneBootstrap.inst;
            return level == null || level.gameObject.scene != Scene || level.Drone?.HasDroneView != true
                || (InteractionShape.ToQuery(level.Drone.Position, map) - position).sqrMagnitude > outer * outer;
        }

        public bool Sweep(AnimalAgent animal, Vector2 start, Vector2 end)
        {
            return WorldInteractionQuery.Query(InteractionShape.Capsule(start, end, animal.Config.BodyRadiusMeters),
                WorldInteractionKind.Collision | WorldInteractionKind.BodyCollision,
                animal.Map, Scene, ignore: animal.transform,
                previous: InteractionShape.Circle(start, animal.Config.BodyRadiusMeters));
        }
    }
}
