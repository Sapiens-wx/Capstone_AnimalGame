using System;

namespace Capstone.Audio
{
    internal enum Milestone3Cue
    {
        TumbleStart, TumbleMove, TumbleImpact, RockImpact, RecoveredUpright,
        SettledFallen, SupportStart, SupportLoad, ForceAccepted, ForceRejected,
        PullBalance, SupportFailed, RightingChassis, RightingLand,
        PushStart, PushLoop, RecycleSmall, RecycleMediumStep, RecycleComplete,
        TumbleImpact02, TumbleImpact03,
        // Append only: the first 21 slots are already serialized and delivered.
        HeavyPullStart, HeavyPullLoop, HeavyPullBlocked, HeavyPullTension, HeavyPullCancel,
        HeavyBreak, FragmentScatter, GarbageSlide, GarbageBreak, GarbageImpact,
        BushRustle, SmallGarbageClimb, ClimbableLand, ScanDeploy, ScanReady, ScanHit,
        RecycleCrush, RecycleCrushSmall, HeavyTearMiddle, HeavyTearLate,
        WaterMove, BushCrush, DeadTreeImpact, LiveTreeImpact, ReedRustle, RuinImpact,
        BigGarbageImpact, HatchOpen, HatchClose,
        TowerSignalReceive, TowerSignalEmit, LiftStart, LiftRun, LiftArrive, LiftDoorOpen, LiftDoorClose,
        DamagedDriveImpact, StationPlugSeat, ScrapRepair, StationPopupStart,
        HoofDirt, HoofGrass, HoofSand, HoofGravel, HoofRock, HoofSnow,
        ClawDirt, ClawGrass, ClawSand, ClawGravel, ClawRock, ClawSnow,
        SwimStroke, Count
    }

    internal enum Milestone3Parameter { Speed, Progress, Effort, Impact, Count }

    public static class Milestone3AudioCatalog
    {
        public const string SourceFolder = "FMOD/SourceAudio/Milestone3/PlayerActions";
        public const string BankName = "RobotFoley";
        public const string RecycleHoldParameter = "RecycleHold";
        public const int RecycleClosePositionMs = 800;
        public const int CueCount = (int)Milestone3Cue.Count;

        private static readonly string[] Paths =
        {
            "event:/Robot/Balance/TumbleStart", "event:/Robot/Balance/TumbleMove",
            "event:/Robot/Balance/TumbleImpact", "event:/Robot/Balance/RockImpact",
            "event:/Robot/Balance/RecoveredUpright", "event:/Robot/Balance/SettledFallen",
            "event:/Robot/Balance/SupportStart", "event:/Robot/Balance/SupportLoad",
            "event:/Robot/Balance/ForceAccepted", "event:/Robot/Balance/ForceRejected",
            "event:/Robot/Balance/PullBalance", "event:/Robot/Balance/SupportFailed",
            "event:/Robot/Balance/RightingChassis", "event:/Robot/Balance/RightingLand",
            "event:/Robot/Recycle/PushStart", "event:/Robot/Recycle/PushLoop",
            "event:/Robot/Recycle/Small", "event:/Robot/Recycle/Intake",
            "event:/Robot/Recycle/Complete", "event:/Robot/Balance/TumbleImpact02",
            "event:/Robot/Balance/TumbleImpact03",
            "event:/Robot/Garbage/HeavyPullStart", "event:/Robot/Garbage/HeavyPullLoop",
            "event:/Robot/Garbage/HeavyPullBlocked", "event:/Robot/Garbage/HeavyPullTension",
            "event:/Robot/Garbage/HeavyPullCancel", "event:/Robot/Garbage/HeavyBreak",
            "event:/Robot/Garbage/FragmentScatter", "event:/Robot/Garbage/GarbageSlide",
            "event:/Robot/Garbage/GarbageBreak", "event:/Robot/Garbage/GarbageImpact",
            "event:/Robot/Contact/BushRustle", "event:/Robot/Contact/SmallGarbageClimb",
            "event:/Robot/Contact/ClimbableLand", "event:/Robot/Scan/Deploy",
            "event:/Robot/Scan/Ready", "event:/Robot/Scan/Hit",
            "event:/Robot/Recycle/Crush", "event:/Robot/Recycle/CrushSmall",
            "event:/Robot/Garbage/HeavyTearMiddle", "event:/Robot/Garbage/HeavyTearLate",
            "event:/Robot/Terrain/WaterMove", "event:/Robot/Terrain/BushCrush",
            "event:/Robot/Terrain/DeadTreeImpact", "event:/Robot/Terrain/LiveTreeImpact",
            "event:/Robot/Terrain/ReedRustle", "event:/Robot/Terrain/RuinImpact",
            "event:/Robot/Terrain/BigGarbageImpact",
            "event:/Robot/Arm/HatchOpen", "event:/Robot/Arm/HatchClose",
            "event:/Robot/Station/SignalReceive", "event:/Robot/Station/SignalEmit",
            "event:/Robot/Station/LiftStart", "event:/Robot/Station/LiftRun", "event:/Robot/Station/LiftArrive",
            "event:/Robot/Station/LiftDoorOpen", "event:/Robot/Station/LiftDoorClose",
            "event:/Robot/Move/DamagedDriveImpact", "event:/Robot/Arm/StationPlugSeat",
            "event:/Robot/Station/ScrapRepair", "event:/Robot/Station/PopupStart"
        };

        private static readonly string[] Files =
        {
            null, "Balance/B02_Tumble_Move_Loop.wav",
            "Balance/B03_Tumble_Impact_01.wav", "Balance/B04_Tumble_Rock_Impact.wav",
            "Balance/B05_Tumble_Recovered.wav", "Balance/B06_Tumble_Settled.wav",
            "Balance/B07_Support_Start.wav", "Balance/B07_Support_Load_Loop.wav",
            "Balance/B08_Righting_Force.wav", "Balance/B09_Righting_Reject.wav",
            "Balance/B10_Righting_Pull_Loop.wav", "Balance/B11_Righting_Fail.wav",
            "Balance/B12_Righting_Chassis_Loop.wav", "Balance/B13_Righting_Land.wav",
            "Recycling/G01_Push_Start.wav", "Recycling/G01_Push_Loop.wav",
            "Recycling/G03_Recycle.wav", "Recycling/G03_Recycle.wav",
            "Recycling/G04_Recycle_Complete.wav", "Balance/B03_Tumble_Impact_02.wav",
            "Balance/B03_Tumble_Impact_03.wav",
            "HeavyGarbage/G05_HeavyPull_Start.wav", "HeavyGarbage/G05_G09_HeavyPull_Tear.wav",
            "HeavyGarbage/G07_HeavyPull_Blocked.wav", "HeavyGarbage/G07_HeavyPull_Tension_Loop.wav",
            "HeavyGarbage/G08_HeavyPull_Cancel.wav", "HeavyGarbage/G05_G09_HeavyPull_Tear.wav",
            null, "World/G11_Garbage_Slide_Loop.wav",
            "World/G12_Garbage_Break.wav", "World/G13_Garbage_Impact.wav",
            "World/G14_Bush_Rustle_Loop.wav", "World/G15_SmallGarbage_Climb_Loop.wav",
            null, "Scan/S02_Scan_Deploy.wav", "Scan/S04_Scan_Ready.wav", "Scan/S07_Scan_Hit.wav",
            "Recycling/G03_Recycle_Crush_Loop.wav", "Recycling/G03_Recycle_Crush_Loop.wav",
            "HeavyGarbage/G05_G09_HeavyPull_Tear.wav", "HeavyGarbage/G05_G09_HeavyPull_Tear.wav",
            "Terrain/T01_Water_Move_Loop.wav", "Terrain/T02_Bush_Crush_Loop.wav",
            "Terrain/T03_DeadTree_Impact.wav", "Terrain/T04_LiveTree_Impact.wav",
            "Terrain/T05_Reed_Rustle_Loop.wav", "Terrain/T06_Ruin_Metal_Impact.wav",
            "Terrain/T07_Garbage_Impact.wav",
            "Arm/A11_Hatch_Open.wav", "Arm/A12_Hatch_Close.wav",
            "Scan/S07_Scan_Hit.wav", "World/Tower_Signal_Emit.wav",
            "World/Lift_Run.wav", "World/Lift_Run.wav", "World/Lift_Run.wav",
            "World/Lift_Door_Open.wav", "World/Lift_Door_Close.wav",
            "World/Damage_Drive.wav", "Arm/Station_Plug_Set.wav",
            "World/Scrap_repair_120pct.wav", null
        };

        private static readonly string[] AnimalContactNames =
        {
            "Hoof_Dirt", "Hoof_Grass", "Hoof_Sand", "Hoof_Gravel", "Hoof_Rock", "Hoof_Snow",
            "Claw_Dirt", "Claw_Grass", "Claw_Sand", "Claw_Gravel", "Claw_Rock", "Claw_Snow",
            "Swim_Stroke"
        };
        public static bool IsAnimalContact(int index) => index >= (int)Milestone3Cue.HoofDirt && index <= (int)Milestone3Cue.SwimStroke;
        private static readonly string[,] ParameterNames = CreateParameterNames();

        public static string EventPath(int index) => IsAnimalContact(index)
            ? "event:/Robot/Animals/" + AnimalContactNames[index - (int)Milestone3Cue.HoofDirt] : Paths[index];
        public static float DefaultGainDb(int index)
        {
            switch ((Milestone3Cue)index)
            {
                case Milestone3Cue.ForceAccepted:
                case Milestone3Cue.ForceRejected:
                case Milestone3Cue.PullBalance:
                case Milestone3Cue.SupportFailed: return -4.436975f;
                case Milestone3Cue.ClimbableLand: return -6.0206f;
                case Milestone3Cue.WaterMove: return -4.436975f;
                default: return 0f;
            }
        }
        // Shared source files remain in their existing M2 delivery folders.
        // B13 also layers M08_Land_shatter in the Studio authoring definition.
        public static string SourceFile(int index)
        {
            if (index == (int)Milestone3Cue.SwimStroke)
                return "FMOD/SourceAudio/Milestone3/Animals/Swim/Swimming.wav";
            if (IsAnimalContact(index))
            {
                string name = AnimalContactNames[index - (int)Milestone3Cue.HoofDirt];
                return "FMOD/SourceAudio/Milestone3/Animals/" + name.Substring(0, name.IndexOf('_')) + "/" + name + ".wav";
            }
            switch ((Milestone3Cue)index)
            {
                case Milestone3Cue.TumbleStart:
                    return Milestone2ActionCatalog.SourceFolder + "/Movement/M06_Move_LoseGrip.wav";
                case Milestone3Cue.ForceAccepted:
                case Milestone3Cue.PullBalance:
                    return Milestone2ActionCatalog.SourceFolder + "/Arm/A02_Arm_Servo_Loop.wav";
                case Milestone3Cue.ForceRejected:
                    return Milestone2ActionCatalog.SourceFolder + "/Arm/A03_Arm_Blocked_01.wav";
                case Milestone3Cue.SupportFailed:
                    return Milestone2ActionCatalog.SourceFolder + "/Arm/A01_Arm_Deploy_Loop.wav";
                case Milestone3Cue.FragmentScatter:
                    return Milestone2ActionCatalog.SourceFolder + "/Arm/A09_Drop_01.wav";
                case Milestone3Cue.StationPopupStart:
                    return "FMOD/SourceAudio/Milestone3/UI/Console/Console_PopUp.wav";
                case Milestone3Cue.RightingLand:
                case Milestone3Cue.ClimbableLand:
                    return Milestone2ActionCatalog.SourceFolder + "/Movement/M08_Land_Impact.wav";
                default:
                    return SourceFolder + "/" + Files[index];
            }
        }
        // Keep the removed corner-impact slot stable for serialized settings.
        public static bool HasSeparateEvent(int index) => index != (int)Milestone3Cue.TumbleStart
            && index != (int)Milestone3Cue.TumbleImpact02 && index != (int)Milestone3Cue.RecycleSmall;
        public static bool IsSpatial(int index) => index == (int)Milestone3Cue.TowerSignalEmit || IsAnimalContact(index);
        public static bool HasObservableTrigger(int index) => HasSeparateEvent(index) && index != (int)Milestone3Cue.PushStart
            && index != (int)Milestone3Cue.PushLoop && index != (int)Milestone3Cue.RecycleComplete
            // Heavy conversion is observed from the committed source/held-object state.
            // GarbageBreak still has no reliable completion signal.
            && index != (int)Milestone3Cue.GarbageBreak
            && index != (int)Milestone3Cue.LiftDoorOpen
            && index != (int)Milestone3Cue.LiftDoorClose;
        public static bool IsLoop(int index) => index == (int)Milestone3Cue.TumbleMove
            || index == (int)Milestone3Cue.SupportLoad || index == (int)Milestone3Cue.PullBalance
            || index == (int)Milestone3Cue.RightingChassis || index == (int)Milestone3Cue.PushLoop
            || index == (int)Milestone3Cue.RecycleMediumStep
            || index == (int)Milestone3Cue.HeavyPullLoop || index == (int)Milestone3Cue.HeavyPullTension
            || index == (int)Milestone3Cue.GarbageSlide || index == (int)Milestone3Cue.BushRustle
            || index == (int)Milestone3Cue.SmallGarbageClimb
            || index == (int)Milestone3Cue.HeavyTearMiddle || index == (int)Milestone3Cue.HeavyTearLate
            || index == (int)Milestone3Cue.WaterMove || index == (int)Milestone3Cue.BushCrush
            || index == (int)Milestone3Cue.ReedRustle || index == (int)Milestone3Cue.LiftStart
            || index == (int)Milestone3Cue.LiftRun || index == (int)Milestone3Cue.SwimStroke;

        internal static string ParameterName(Milestone3Cue cue, Milestone3Parameter parameter) =>
            ParameterNames[(int)cue, (int)parameter];

        private static string[,] CreateParameterNames()
        {
            var names = new string[Paths.Length, (int)Milestone3Parameter.Count];
            for (int cue = 0; cue < Paths.Length; cue++)
                for (int parameter = 0; parameter < (int)Milestone3Parameter.Count; parameter++)
                    names[cue, parameter] = "M3_" + Paths[cue].Substring(Paths[cue].LastIndexOf('/') + 1)
                        + "_" + ((Milestone3Parameter)parameter).ToString();
            return names;
        }
    }
}
