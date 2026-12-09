/*
 * Author delivered M3 balance/recycling sources in the external FMOD 2.03 project.
 * Back up the complete Studio project first. Sync replacements byte-for-byte to
 * its flat Assets directory and refresh existing AudioFile metadata before use.
 * No source audio, earlier event, master mix or bank build is changed here.
 * Author only present deliveries; log missing sources without substitutes and
 * preserve any previously authored events whose delivery is absent this time.
 * New M3 deliveries keep their full source/intro. Explicitly approved M2 reuse
 * can select an instrument window without changing the WAV. Reviewed loop markers
 * avoid exported silence and separate closing/impact tails. Parameter mix curves
 * remain unset. Save only; build Desktop and bind Unity GUIDs separately.
 * To author a specific delivery, prepend a global M3_AUTHORING_PATHS array of
 * exact event paths to an external execution copy. Omit it for all deliveries.
 */
(function () {
    "use strict";
    var expectedProject = "c:/users/pc/fmodprojects/capstone_animalgame/capstone_animalgame.fspro";
    var sourceRoot = "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/PlayerActions/";
    var reusedSourceRoot = "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone2/PlayerActions/";
    var inventorySourceRoot = "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Inventory/";
    var consoleSourceRoot = "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Console/";
    var pauseSourceRoot = "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Pause/";
    var mapSourceRoot = "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Map/";
    var bankName = "RobotFoley";
    var parameterKinds = ["Speed", "Progress", "Effort", "Impact"];
    var definitions = [
        openingLogEntry(),
        { path: "event:/Robot/Opening/Glitch", file: "Opening_Glitch.wav",
            sourceRoot: "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Tutorial/",
            trimEnd: 2.0, stream: false },
        // Long original recordings retain their progression. The transition
        // reads the final source margin while restarting the sustained texture.
        { path: "event:/Robot/Terrain/WaterMove", file: "Terrain/T01_Water_Move_Loop.wav", loop: true,
            loopStart: 2.10, loopEnd: 29.90, crossfade: 0.10 },
        { path: "event:/Robot/Terrain/BushCrush", file: "Terrain/T02_Bush_Crush_Loop.wav", loop: true,
            loopStart: 0, loopEnd: 5.4982086167, crossfade: 0.10 },
        { path: "event:/Robot/Terrain/DeadTreeImpact", file: "Terrain/T03_DeadTree_Impact.wav", trimEnd: 1.102 },
        { path: "event:/Robot/Terrain/LiveTreeImpact", file: "Terrain/T04_LiveTree_Impact.wav", trimEnd: 1.102 },
        // Exclude only the exact two-second silent export tail in event metadata.
        // The WAV remains complete. Runtime randomizes within this audible loop.
        { path: "event:/Robot/Terrain/ReedRustle", file: "Terrain/T05_Reed_Rustle_Loop.wav", loop: true,
            trimEnd: 32.1167800453, loopStart: 0, loopEnd: 32.0167, crossfade: 0.10 },
        { path: "event:/Robot/Terrain/RuinImpact", file: "Terrain/T06_Ruin_Metal_Impact.wav", trimEnd: 1.600 },
        // Medium and large body impacts share this existing layered event and GUID.
        { path: "event:/Robot/Terrain/BigGarbageImpact", layers: [
            { file: "Terrain/T07_Garbage_Impact.wav", track: "Impact", trimEnd: 1.0, volumeDb: -1.5 },
            { file: "Arm/A09_Drop_01.wav", sourceRoot: reusedSourceRoot, track: "Garbage Drop",
                trimStart: 0.075, trimEnd: 0.750, timelineStart: 0.035, volumeDb: -4.436975, fadeIn: 0.005 }
        ] },
        { path: "event:/Robot/Arm/HatchOpen", file: "Arm/A11_Hatch_Open.wav", trimEnd: 0.66 },
        { path: "event:/Robot/Arm/HatchClose", file: "Arm/A12_Hatch_Close.wav", trimEnd: 1.35 },
        { path: "event:/Robot/Station/SignalReceive", file: "Scan/S07_Scan_Hit.wav" },
        // Three separate broadcasts in the delivery. One wave uses the first complete call.
        { path: "event:/Robot/Station/SignalEmit", file: "World/Tower_Signal_Emit.wav",
            trimStart: 0.46, trimEnd: 3.65, spatialRange: [12, 65], volumeDb: -9, stream: false },
        // One recording, kept at its original pitch. The floor change starts braking;
        // the first docking transient (peaking near 5.8 s) waits for the actual arrival.
        { path: "event:/Robot/Station/LiftStart", file: "World/Lift_Run.wav", trimEnd: 3.4, stream: false,
            fadeIn: 1.10, loop: true, loopStart: 1.65, loopEnd: 3.32, crossfade: 0.05 },
        { path: "event:/Robot/Station/LiftRun", file: "World/Lift_Run.wav", trimStart: 3.4, trimEnd: 5.58, stream: false,
            fadeIn: 0.16, loop: true, loopStart: 0.50, loopEnd: 2.11, crossfade: 0.05 },
        { path: "event:/Robot/Station/LiftArrive", file: "World/Lift_Run.wav", trimStart: 5.58, trimEnd: 8.0, stream: false,
            fadeIn: 0.10 },
        { path: "event:/Robot/Station/LiftDoorOpen", file: "World/Lift_Door_Open.wav", reserved: true },
        { path: "event:/Robot/Station/LiftDoorClose", file: "World/Lift_Door_Close.wav", reserved: true },
        // The blocked servo supplies the mechanical catch under the shorter electronic fault.
        { path: "event:/Robot/Move/DamagedDriveImpact", layers: [
            { track: "Drive fault", file: "World/Damage_Drive.wav", trimEnd: 0.240,
                randomSlice: true, stream: false, fadeIn: 0.006, fadeOut: 0.012, volumeDb: -5.248775 },
            { track: "Metal impact", file: "Terrain/T06_Ruin_Metal_Impact.wav", trimEnd: 1.600, volumeDb: -4.0 },
            { track: "Servo catch", file: "Arm/A03_Arm_Blocked_01.wav", sourceRoot: reusedSourceRoot,
                trimEnd: 0.32, fadeOut: 0.030, volumeDb: 4.0 }
        ] },
        // Begin just before the contact transient; the earlier approach is voiced by the arm movement.
        { path: "event:/Robot/Arm/StationPlugSeat", file: "Arm/Station_Plug_Set.wav",
            trimStart: 0.430, trimEnd: 0.900, fadeIn: 0.003, stream: false },
        // Overlap the quiet assembly sounds so the locking impact lands 0.10 s after the 1 s repair.
        { path: "event:/Robot/Station/ScrapRepair", layers: [
            { track: "Assembly", file: "World/Scrap_repair_120pct.wav", trimEnd: 1.25, fadeOut: 0.015, stream: false },
            { track: "Lock", file: "World/Scrap_repair_120pct.wav", trimStart: 1.25, timelineStart: 0.535,
                fadeIn: 0.015, fadeOut: 0.10, stream: false }
        ] },
        { path: "event:/Robot/Station/PopupStart", file: "Console_PopUp.wav", sourceRoot: consoleSourceRoot,
            trimEnd: 0.768, fadeIn: 1 / 44100, fadeOut: 0.001, stream: false },
        // Both original recordings share the six-second loop. The wet recording ends at 6.0982 s.
        { path: "event:/Robot/Terrain/GrassRoll", loop: true, loopStart: 0, loopEnd: 6.0, crossfade: 0.095,
            limiterCeilingDb: -12, outputGainDb: -2.4, layers: [
                { track: "Grass", file: "Terrain/TE01_Grass_Roll_Loop.wav", trimEnd: 6.108, volumeDb: -5.7794 },
                { track: "Wet ground", file: "Terrain/TE01_Grass_Roll_Loop_Wetlayer.wav", volumeDb: -0.8382 }
            ] },
        // Play the full acceleration pass; its ending is shared by both speed cases.
        { path: "event:/Robot/Terrain/GrassRollAccel", file: "Terrain/TE01_Grass_Roll_Accel.wav",
            volumeDb: -13.9794, fadeOut: 0.50 },
        { path: "event:/Robot/Terrain/SandRoll", loop: true, loopStart: 2.5, loopEnd: 7.66, crossfade: 0.10,
            layers: [
                { track: "Sand grains", file: "Terrain/TE02_Sand_Grains_Loop.wav" },
                { track: "Gravel base", file: "Terrain/TE04_Gravel_Roll_Loop.wav", introSourceEnd: 2.0 }
            ] },
        { path: "event:/Robot/Terrain/RockRoll", file: "Terrain/TE03_Rock_Roll_Loop.wav", loop: true,
            loopStart: 2.0, loopEnd: 7.80179, crossfade: 0.10 },
        { path: "event:/Robot/Terrain/GravelRoll", file: "Terrain/TE04_Gravel_Roll_Loop.wav", loop: true,
            loopStart: 2.0, loopEnd: 7.80179, crossfade: 0.10 },
        { path: "event:/Robot/Terrain/SnowRoll", file: "Terrain/TE05_Snow_Roll_Loop.wav", loop: true,
            loopStart: 0, loopEnd: 6.0, crossfade: 0.095 },
        { path: "event:/Robot/Map/PinPlace", file: "M02_Map_Pin_Place.wav", sourceRoot: mapSourceRoot },
        { path: "event:/Robot/Map/PinRemove", file: "M03_Map_Pin_Remove.wav", sourceRoot: mapSourceRoot },
        { path: "event:/Robot/Map/Select", file: "M04_Map_Select.wav", sourceRoot: mapSourceRoot,
            trimEnd: 0.50, fadeOut: 0.015 },
        { path: "event:/Robot/Map/Open", file: "Map_Open.wav", sourceRoot: mapSourceRoot,
            trimEnd: 1.23, parameterStem: "MapOpen", stream: false },
        // Map_Close is the frame-for-frame reverse of the 1.23-second Map_Open window.
        { path: "event:/Robot/Map/Close", file: "Map_Close.wav", sourceRoot: mapSourceRoot,
            parameterStem: "MapClose", stream: false },
        { path: "event:/Robot/Map/FogReveal", file: "Map_Fog_Reveal.wav", sourceRoot: mapSourceRoot,
            trimStart: 0.070, trimEnd: 1.640, stream: false },
        // Six inventory deliveries; Discard follows the confirmed inventory deletion.
        { path: "event:/Robot/Inventory/Open", file: "C01_Inventory_Open.wav", sourceRoot: inventorySourceRoot,
            trimEnd: 0.50, fadeOut: 0.04 },
        { path: "event:/Robot/Inventory/Close", file: "C02_Inventory_Close.wav", sourceRoot: inventorySourceRoot,
            trimEnd: 0.50, fadeOut: 0.04 },
        { path: "event:/Robot/Inventory/Navigate", file: "C03_Inventory_Navigate.wav", sourceRoot: inventorySourceRoot,
            fadeOut: 0.005 },
        { path: "event:/Robot/Inventory/MoveSelect", file: "C04_Inventory_Move_Select.wav", sourceRoot: inventorySourceRoot,
            fadeOut: 0.005 },
        { path: "event:/Robot/Inventory/MoveConfirm", file: "C05_Inventory_Move_Confirm.wav", sourceRoot: inventorySourceRoot },
        { path: "event:/Robot/Inventory/Discard", file: "C06_Inventory_Discard.wav", sourceRoot: inventorySourceRoot },
        { path: "event:/Robot/Console/Navigate", file: "Console_navigate.wav", sourceRoot: consoleSourceRoot,
            trimEnd: 0.362, stream: false, parameterStem: "ConsoleNavigate" },
        { path: "event:/Robot/Console/Confirm", file: "Console_confirm.wav", sourceRoot: consoleSourceRoot,
            trimEnd: 0.451, stream: false, parameterStem: "ConsoleConfirm" },
        { path: "event:/Robot/Pause/Confirm", file: "Pause_Confirm.wav", sourceRoot: pauseSourceRoot,
            trimEnd: 0.475, stream: false, parameterStem: "PauseConfirm" },
        { path: "event:/Robot/Pause/Navigate", file: "Pause_Nav.wav", sourceRoot: pauseSourceRoot,
            stream: false, parameterStem: "PauseNavigate" },
        { path: "event:/Robot/Inventory/Switch", file: "Inventory_Switch.wav", sourceRoot: inventorySourceRoot,
            stream: false, parameterStem: "InventorySwitch" },
        { path: "event:/Robot/Notebook/Write", parameterStem: "NotebookWrite", variantParameter: "NotebookWriteTake",
            sourceRoot: "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Notebook/",
            layers: [[0.100, 1.000], [1.645, 3.440], [4.200, 5.750], [6.710, 8.180]].map(function (window, index) {
                return { track: "Take " + (index + 1), file: "Notebook_Write_UI.wav",
                    trimStart: window[0], trimEnd: window[1], stream: false, fadeIn: 0.30, fadeOut: 0.30 };
            }) },
        { path: "event:/Robot/Notebook/Robot", parameterStem: "NotebookRobot", layers: [
            { track: "Plug seat", file: "Arm/Station_Plug_Set.wav", trimStart: 0.430, trimEnd: 0.900, fadeIn: 0.003, stream: false },
            { track: "Chassis impact", file: "Notebook_Impact.wav", trimEnd: 0.410, fadeOut: 0.008, stream: false,
                sourceRoot: "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Notebook/" }
        ] },
        // B01 reuses the existing M2 Slide event with a runtime pitch adjustment.
        // No separate B01 source is required; any older TumbleStart event survives.
        { path: "event:/Robot/Balance/TumbleMove", file: "Balance/B02_Tumble_Move_Loop.wav", loop: true,
            loopStart: 0.70, loopEnd: 2.04, crossfade: 0.04 },
        // Runtime chooses between 01 and 03 in a shared exclusive voice.
        // The corner-impact variant 02 is retired; any older event survives.
        { path: "event:/Robot/Balance/TumbleImpact", file: "Balance/B03_Tumble_Impact_01.wav" },
        { path: "event:/Robot/Balance/TumbleImpact03", file: "Balance/B03_Tumble_Impact_03.wav" },
        { path: "event:/Robot/Balance/RockImpact", file: "Balance/B04_Tumble_Rock_Impact.wav" },
        { path: "event:/Robot/Balance/RecoveredUpright", file: "Balance/B05_Tumble_Recovered.wav" },
        { path: "event:/Robot/Balance/SettledFallen", file: "Balance/B06_Tumble_Settled.wav" },
        { path: "event:/Robot/Balance/SupportStart", file: "Balance/B07_Support_Start.wav" },
        { path: "event:/Robot/Balance/SupportLoad", file: "Balance/B07_Support_Load_Loop.wav", loop: true,
            loopStart: 0.25, loopEnd: 1.25, crossfade: 0.05 },
        // Explicitly approved reuse: only new event instrument windows/fades;
        // never alter these M2 source assets or their existing M2 events.
        { path: "event:/Robot/Balance/ForceAccepted", file: "Arm/A02_Arm_Servo_Loop.wav", sourceRoot: reusedSourceRoot,
            trimStart: 0.25, trimEnd: 0.40, fadeIn: 0.01, fadeOut: 0.02 },
        { path: "event:/Robot/Balance/ForceRejected", file: "Arm/A03_Arm_Blocked_01.wav", sourceRoot: reusedSourceRoot },
        { path: "event:/Robot/Balance/PullBalance", file: "Arm/A02_Arm_Servo_Loop.wav", sourceRoot: reusedSourceRoot,
            loop: true, loopStart: 0.05, loopEnd: 0.65, crossfade: 0.04 },
        { path: "event:/Robot/Balance/SupportFailed", file: "Arm/A01_Arm_Deploy_Loop.wav", sourceRoot: reusedSourceRoot,
            trimStart: 0.80 },
        { path: "event:/Robot/Balance/RightingChassis", file: "Balance/B12_Righting_Chassis_Loop.wav", loop: true,
            loopStart: 0.30, loopEnd: 1.45, crossfade: 0.05 },
        { path: "event:/Robot/Balance/RightingLand", sourceRoot: reusedSourceRoot, layers: [
            { file: "Movement/M08_Land_Impact.wav", track: "Impact" },
            { file: "Movement/M08_Land_shatter.wav", track: "Parts" }
        ] },
        // No reliable public gameplay hook yet. Optional delivery does not imply
        // a runtime trigger; missing reserved sources do not block active cues.
        { path: "event:/Robot/Recycle/PushStart", file: "Recycling/G01_Push_Start.wav", reserved: true },
        { path: "event:/Robot/Recycle/PushLoop", file: "Recycling/G01_Push_Loop.wav", loop: true, reserved: true },
        // Unified intake starts at source zero. Its crossfade reads only through
        // 0.58 s; runtime ends RecycleHold and seeks to the closing tail at 0.80 s.
        { path: "event:/Robot/Recycle/Intake", file: "Recycling/G03_Recycle.wav", loop: true,
            loopStart: 0.20, loopEnd: 0.54, crossfade: 0.04, holdName: "RecycleHold", tailStart: 0.80 },
        { path: "event:/Robot/Recycle/Complete", file: "Recycling/G04_Recycle_Complete.wav", reserved: true },
        // Progress selects original-rate tear stages. Loop markers are relative
        // to each trimmed instrument, and crossfades cannot reach the 4.35 s snap.
        { path: "event:/Robot/Garbage/HeavyPullStart", file: "HeavyGarbage/G05_HeavyPull_Start.wav" },
        { path: "event:/Robot/Garbage/HeavyPullLoop", file: "HeavyGarbage/G05_G09_HeavyPull_Tear.wav",
            trimStart: 0, trimEnd: 1.35, loop: true, loopStart: 0.10, loopEnd: 1.30, crossfade: 0.03 },
        { path: "event:/Robot/Garbage/HeavyTearMiddle", file: "HeavyGarbage/G05_G09_HeavyPull_Tear.wav",
            trimStart: 1.35, trimEnd: 2.90, loop: true, loopStart: 0.05, loopEnd: 1.50, crossfade: 0.03 },
        { path: "event:/Robot/Garbage/HeavyTearLate", file: "HeavyGarbage/G05_G09_HeavyPull_Tear.wav",
            trimStart: 2.90, trimEnd: 4.30, loop: true, loopStart: 0.05, loopEnd: 1.35, crossfade: 0.03 },
        { path: "event:/Robot/Garbage/HeavyPullBlocked", file: "HeavyGarbage/G07_HeavyPull_Blocked.wav" },
        { path: "event:/Robot/Garbage/HeavyPullTension", file: "HeavyGarbage/G07_HeavyPull_Tension_Loop.wav", loop: true },
        { path: "event:/Robot/Garbage/HeavyPullCancel", file: "HeavyGarbage/G08_HeavyPull_Cancel.wav" },
        // Completion alone triggers the isolated snap and the staggered scatter.
        { path: "event:/Robot/Garbage/HeavyBreak", file: "HeavyGarbage/G05_G09_HeavyPull_Tear.wav",
            trimStart: 4.35, trimEnd: 5.00, fadeIn: 0.001, fadeOut: 0.010 },
        // Each drop is 70% of the delivered Drop cue's 0.6 gain: 0.42 linear.
        { path: "event:/Robot/Garbage/FragmentScatter", sourceRoot: reusedSourceRoot, layers: [
            { file: "Arm/A09_Drop_01.wav", track: "Left", trimStart: 0, trimEnd: 0.75,
                timelineStart: 0, volumeDb: -7.53501419, stereoPan: -65 },
            { file: "Arm/A09_Drop_01.wav", track: "Right", trimStart: 0, trimEnd: 0.75,
                timelineStart: 0.30, volumeDb: -7.53501419, stereoPan: 60 },
            { file: "Arm/A09_Drop_01.wav", track: "Center", trimStart: 0, trimEnd: 0.75,
                timelineStart: 0.60, volumeDb: -7.53501419, stereoPan: -15 }
        ] },
        // Steep descents retain the 0..1 s hopping intro; gentle descents seek
        // to 1 s before start. Only the sustained slide repeats, before silence.
        { path: "event:/Robot/Garbage/GarbageSlide", file: "World/G11_Garbage_Slide_Loop.wav", loop: true,
            loopStart: 1.00, loopEnd: 2.85, crossfade: 0.04 },
        { path: "event:/Robot/Garbage/GarbageBreak", file: "World/G12_Garbage_Break.wav", reserved: true },
        // The delivered five-second file has a complete impact in the first
        // 0.4 s. The instrument omits its silent padding without editing audio.
        { path: "event:/Robot/Garbage/GarbageImpact", file: "World/G13_Garbage_Impact.wav", trimEnd: 0.40 },
        { path: "event:/Robot/Contact/BushRustle", file: "World/G14_Bush_Rustle_Loop.wav", loop: true,
            loopStart: 0.10, loopEnd: 3.60, crossfade: 0.04 },
        { path: "event:/Robot/Contact/SmallGarbageClimb", file: "World/G15_SmallGarbage_Climb_Loop.wav", loop: true,
            loopStart: 0.03, loopEnd: 2.87, crossfade: 0.04 },
        // G16 explicitly reuses the delivered landing impact at reduced Unity gain.
        { path: "event:/Robot/Contact/ClimbableLand", file: "Movement/M08_Land_Impact.wav", sourceRoot: reusedSourceRoot },
        { path: "event:/Robot/Scan/Deploy", file: "Scan/S02_Scan_Deploy.wav" },
        { path: "event:/Robot/Scan/Ready", file: "Scan/S04_Scan_Ready.wav" },
        { path: "event:/Robot/Scan/Hit", file: "Scan/S07_Scan_Hit.wav" },
        // Progressive compression is a single pass despite the delivery filename.
        // Medium uses the full original. Small retains loose, dense and compacted
        // stages in 350 ms using source windows and overlapping instrument fades.
        { path: "event:/Robot/Recycle/Crush", file: "Recycling/G03_Recycle_Crush_Loop.wav",
            fadeIn: 0.005, fadeOut: 0.010 },
        { path: "event:/Robot/Recycle/CrushSmall", layers: [
            { file: "Recycling/G03_Recycle_Crush_Loop.wav", track: "Loose",
                trimStart: 0, trimEnd: 0.100, fadeIn: 0.005, fadeOut: 0.020 },
            { file: "Recycling/G03_Recycle_Crush_Loop.wav", track: "Compressing",
                trimStart: 1.900, trimEnd: 2.060, timelineStart: 0.080, fadeIn: 0.020, fadeOut: 0.020 },
            { file: "Recycling/G03_Recycle_Crush_Loop.wav", track: "Compacted",
                trimStart: 2.100, trimEnd: 2.230, timelineStart: 0.220, fadeIn: 0.020, fadeOut: 0.010 }
        ] }
    ];
    var animalRoot = "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/Animals/";
    // Align the first contact and keep its material tail. Each delivery is one footfall.
    [
        { surface: "Dirt",   start: 0.067, end: 0.730, gain: -4.0 },
        { surface: "Grass",  start: 0.040, end: 0.565, gain: -1.0 },
        { surface: "Sand",   start: 0.020, end: 0.465, gain: -1.5 },
        { surface: "Gravel", start: 0.008, end: 0.690, gain: -5.5 },
        { surface: "Rock",   start: 0.012, end: 0.400, gain: -9.5 },
        { surface: "Snow",   start: 0.022, end: 0.675, gain: -6.0 }
    ].forEach(function (contact) {
        var hoof = "Hoof_" + contact.surface;
        definitions.push({ path: "event:/Robot/Animals/" + hoof, sourceRoot: animalRoot,
            file: "Hoof/" + hoof + ".wav", trimStart: contact.start, trimEnd: contact.end,
            fadeIn: 0.001, fadeOut: 0.020, volumeDb: contact.gain, spatialRange: [1.2, 14], stream: false });
        var claw = "Claw_" + contact.surface;
        definitions.push({ path: "event:/Robot/Animals/" + claw, sourceRoot: animalRoot,
            file: "Claw/" + claw + ".wav", spatialRange: [1.2, 14], stream: false });
    });
    definitions.push({ path: "event:/Robot/Animals/Swim_Stroke", sourceRoot: animalRoot,
        file: "Swim/Swimming.wav", spatialRange: [1.2, 14], loop: true, stream: true,
        loopStart: 0.020, loopEnd: 30.860, crossfade: 0.120, volumeDb: -3.0 });
    var workspace = studio.project.workspace;
    var preserved = [];
    var imported = {};

    function requireCondition(value, message) {
        if (!value) throw new Error("Milestone 3 authoring: " + message);
    }
    function exactType(object, type) { return object && object.isOfExactType(type); }
    function closeEnough(a, b) { return Math.abs(a - b) < 0.000001; }
    function leafName(path) { return path.substring(path.lastIndexOf("/") + 1); }
    function openingLogEntry() {
        // Six complete takes in the delivered recording, including their quiet tails.
        return { path: "event:/Robot/Opening/LogEntry", variantParameter: "LogEntryVariant",
            sourceRoot: "C:/Users/PC/Capstone_AnimalGame/FMOD/SourceAudio/Milestone3/UI/Tutorial/",
            layers: [0, 1.188, 2.377, 3.566, 4.756, 5.945].map(function (start, index) {
                return { track: "Take " + (index + 1), file: "Opening_Log_Entry.wav",
                    trimStart: start, trimEnd: start + 0.490, stream: false };
            }) };
    }
    function configureVariantTakes(event, definition, authored) {
        var name = definition.variantParameter;
        var matches = event.getParameterPresets().map(normalizeParameter).filter(function (p) {
            return p.presetOwner && p.presetOwner.name === name;
        });
        requireCondition(matches.length <= 1, "Duplicate take selector in " + definition.path);
        var parameter = matches.length ? matches[0] : normalizeParameter(event.addGameParameter({
            name: name, type: studio.project.parameterType.UserDiscrete, min: 0, max: authored.length - 1
        }));
        parameter.presetOwner.name = name;
        parameter.initialValue = 0;
        authored.forEach(function (layer, index) {
            var conditions = layer.sound.triggerConditions;
            requireCondition(conditions.length <= 1, "Unexpected conditions on take " + index);
            var condition = conditions.length ? conditions[0] : layer.sound.addParameterCondition(parameter, index, index);
            requireCondition(exactType(condition, "ParameterCondition") && condition.parameter.id === parameter.id,
                "Unexpected parameter on take " + index);
            condition.minimum = index;
            condition.maximum = index;
        });
    }
    function layersFor(definition) { return definition.layers || [definition]; }
    function sourcePath(definition, layer) { return (layer.sourceRoot || definition.sourceRoot || sourceRoot) + layer.file; }
    function timelineStart(layer) {
        var start = layer.timelineStart === undefined ? 0 : layer.timelineStart;
        requireCondition(typeof start === "number" && isFinite(start) && start >= 0,
            "Invalid timeline start for " + layer.file);
        return start;
    }
    function validateLayerMix(layer) {
        if (layer.volumeDb !== undefined)
            requireCondition(typeof layer.volumeDb === "number" && isFinite(layer.volumeDb)
                && layer.volumeDb >= -80 && layer.volumeDb <= 10,
                "Invalid layer volume for " + layer.file);
        if (layer.stereoPan !== undefined)
            requireCondition(typeof layer.stereoPan === "number" && isFinite(layer.stereoPan)
                && layer.stereoPan >= -100 && layer.stereoPan <= 100,
                "Invalid layer stereo pan for " + layer.file);
    }
    function parameterName(definition, kind) { return "M3_" + (definition.parameterStem || leafName(definition.path)) + "_" + kind; }
    function normalizeParameter(parameter) {
        if (exactType(parameter, "ParameterProxy")) return parameter.preset;
        if (exactType(parameter, "ParameterPreset")) return parameter.parameter;
        return parameter;
    }
    function assetMatches(file) {
        return studio.project.model.AudioFile.findInstances().filter(function (asset) {
            return String(asset.getAssetPath()).replace(/\\/g, "/") === leafName(file);
        });
    }
    function existingLoops(event) {
        return studio.project.model.LoopRegion.findInstances().filter(function (region) {
            return region.timeline && region.timeline.id === event.timeline.id;
        });
    }
    function checkSimpleEvent(event, definition, bank) {
        requireCondition(event.isValid && event.is3D() === !!definition.spatialRange,
            "Unexpected event spatialization in " + definition.path);
        requireCondition(event.banks.length === 0 ||
            (bank && event.banks.length === 1 && event.banks[0].id === bank.id),
            "Existing event belongs to another bank: " + definition.path);
        var layerSpecs = layersFor(definition);
        requireCondition(event.groupTracks.length <= layerSpecs.length, "Refusing to replace extra tracks in " + definition.path);
        requireCondition(event.timeline.modules.every(function (module) {
            return exactType(module, "SingleSound") && module.audioTrack && event.groupTracks.some(function (track) {
                return module.audioTrack.id === track.id;
            });
        }), "Refusing to replace complex timeline content in " + definition.path);
        event.groupTracks.forEach(function (track, index) {
            requireCondition(event.timeline.modules.filter(function (module) {
                return module.audioTrack && module.audioTrack.id === track.id;
            }).length <= (layerSpecs[index].introSourceEnd ? 2 : 1), "Refusing to replace extra sounds in " + definition.path);
        });
        var loops = existingLoops(event);
        requireCondition(loops.length <= (definition.loop ? 1 : 0), "Unexpected loop regions in " + definition.path);
        requireCondition(loops.every(function (loop) {
            var conditions = loop.triggerConditions;
            if (conditions.length > (definition.holdName ? 1 : 0)) return false;
            if (conditions.length && (!exactType(conditions[0], "ParameterCondition") ||
                !conditions[0].parameter.presetOwner ||
                conditions[0].parameter.presetOwner.name !== definition.holdName)) return false;
            var transition = loop.transitionTimeline;
            return !transition || (definition.crossfade > 0 && exactType(transition, "TransitionTimeline") &&
                transition.modules.length === 2 * event.groupTracks.length && event.groupTracks.every(function (track) {
                    var proxies = transition.modules.filter(function (module) {
                        return module.audioTrack && module.audioTrack.id === track.id;
                    });
                    return proxies.length === 2 && proxies.some(function (module) {
                        return exactType(module, "TransitionSourceSound");
                    }) && proxies.some(function (module) { return exactType(module, "TransitionDestinationSound"); });
                }));
        }), "Refusing to replace custom loop conditions or transitions in " + definition.path);
        parameterKinds.forEach(function (kind) {
            var name = parameterName(definition, kind);
            var matches = event.getParameterPresets().map(normalizeParameter).filter(function (parameter) {
                return parameter.presetOwner && parameter.presetOwner.name === name;
            });
            requireCondition(matches.length <= 1 && matches.every(function (parameter) {
                return exactType(parameter, "GameParameter");
            }), "Invalid or duplicate parameter " + name);
        });
    }
    function findFolder(name, parent) {
        var matches = studio.project.model.EventFolder.findInstances().filter(function (item) {
            return item.name === name && item.folder && item.folder.id === parent.id;
        });
        requireCondition(matches.length <= 1, "Duplicate folder " + name);
        if (matches.length) return matches[0];
        var folder = studio.project.create("EventFolder");
        folder.name = name;
        folder.folder = parent;
        return folder;
    }
    function deliveredAsset(definition, layer) {
        var path = sourcePath(definition, layer);
        if (imported[path]) return imported[path];
        var matches = assetMatches(layer.file);
        requireCondition(matches.length <= 1, "Duplicate root audio asset " + leafName(layer.file));
        // Existing assets retain their GUIDs. They must have been synchronized
        // before this authoring pass; replacing or processing WAVs is separate.
        var asset = matches.length ? matches[0] : studio.project.importAudioFile(path);
        requireCondition(asset && asset.isValid && asset.length > 0, "Import or lookup failed for " + layer.file);
        // A short synchronized call can come from a long file of separate takes.
        if (layer.stream !== undefined) asset.isStreaming = layer.stream;
        imported[path] = asset;
        return asset;
    }
    function sourceWindow(layer, asset) {
        var start = layer.trimStart === undefined ? 0 : layer.trimStart;
        var end = layer.trimEnd === undefined ? asset.length : layer.trimEnd;
        requireCondition(start >= 0 && end > start && end <= asset.length,
            "Requested source window exceeds " + layer.file);
        return { start: start, end: end, length: end - start };
    }
    function configureFade(sound, seconds, fadeIn) {
        requireCondition(seconds > 0 && seconds < sound.length, "Fade exceeds source window");
        var property = fadeIn ? "fadeInCurve" : "fadeOutCurve";
        var curve = sound[property];
        requireCondition(!curve || exactType(curve, "FadeCurve"), "Unexpected sound fade type");
        if (!curve) {
            curve = studio.project.create("FadeCurve");
            sound[property] = curve;
            curve.startPoint = studio.project.create("AutomationPoint");
            curve.endPoint = studio.project.create("AutomationPoint");
        }
        curve.startPoint.position = fadeIn ? sound.start : sound.start + sound.length - seconds;
        curve.startPoint.value = fadeIn ? 0 : 1;
        curve.startPoint.curveShape = 0;
        curve.endPoint.position = fadeIn ? sound.start + seconds : sound.start + sound.length;
        curve.endPoint.value = fadeIn ? 1 : 0;
        requireCondition(curve.isValid, "Invalid sound fade");
    }
    function configureParameters(event, definition) {
        return parameterKinds.map(function (kind) {
            var name = parameterName(definition, kind);
            var matches = event.getParameterPresets().map(normalizeParameter).filter(function (parameter) {
                return parameter.presetOwner && parameter.presetOwner.name === name;
            });
            requireCondition(matches.length <= 1, "Duplicate parameter " + name);
            var parameter = matches.length ? matches[0] : normalizeParameter(event.addGameParameter({
                name: name, type: studio.project.parameterType.User, min: 0, max: 1
            }));
            requireCondition(exactType(parameter, "GameParameter"), "Expected a game parameter for " + name);
            // FMOD preset names are project-wide unique although these parameter
            // values belong to each event instance. Runtime caches their IDs.
            parameter.presetOwner.name = name;
            parameter.minimum = 0;
            parameter.maximum = 1;
            parameter.initialValue = 0;
            parameter.isGlobal = false;
            parameter.isReadOnly = false;
            parameter.isHeld = false;
            requireCondition(parameter.isValid && parameter.presetOwner.name === name, "Invalid parameter " + name);
            return name;
        });
    }
    function configureGrassIntro(event, definition) {
        // During the dry acceleration one-shot, play just the wet track of the same continuous loop.
        var progress = event.getParameterPresets().map(normalizeParameter).filter(function (p) {
            return p.presetOwner.name === parameterName(definition, "Progress");
        })[0];
        var dry = event.groupTracks[0].mixerGroup;
        var automator = dry.automators.filter(function (a) { return a.nameOfPropertyBeingAutomated === "volume"; })[0]
            || dry.addAutomator("volume");
        requireCondition(automator.automationCurves.length <= 1, "Unexpected grass track automation curves");
        var curve = automator.automationCurves[0] || automator.addAutomationCurve(progress);
        requireCondition(curve.parameter.id === progress.id && curve.automationPoints.length <= 2,
            "Unexpected grass track volume automation");
        var points = curve.automationPoints.slice().sort(function (a, b) { return a.position - b.position; });
        var rolling = points[0] || curve.addAutomationPoint(0, 0);
        var starting = points[1] || curve.addAutomationPoint(1, -80);
        rolling.position = 0;
        rolling.value = 0;
        starting.position = 1;
        starting.value = -80;
    }
    function configureHold(event, loop, name) {
        var matches = event.getParameterPresets().map(normalizeParameter).filter(function (parameter) {
            return parameter.presetOwner && parameter.presetOwner.name === name;
        });
        requireCondition(matches.length <= 1, "Duplicate hold parameter " + name);
        var hold = matches.length ? matches[0] : normalizeParameter(event.addGameParameter({
            name: name, type: studio.project.parameterType.User, min: 0, max: 1
        }));
        requireCondition(exactType(hold, "GameParameter"), "Hold must be a game parameter");
        hold.presetOwner.name = name;
        hold.minimum = 0;
        hold.maximum = 1;
        hold.initialValue = 1;
        hold.isGlobal = false;
        hold.isReadOnly = false;
        hold.isHeld = false;
        var conditions = loop.triggerConditions;
        requireCondition(conditions.length <= 1, "Unexpected extra loop conditions in " + event.getPath());
        var condition = conditions.length ? conditions[0] : loop.addParameterCondition(hold, 0.5, 1);
        requireCondition(exactType(condition, "ParameterCondition") && condition.parameter.id === hold.id,
            "Unexpected condition on " + event.getPath());
        condition.minimum = 0.5;
        condition.maximum = 1;
        requireCondition(hold.isValid && condition.isValid && hold.presetOwner.name === name, "Invalid hold condition");
    }
    function configureCrossfade(loop, sound, seconds) {
        var transition = loop.transitionTimeline;
        if (!transition) {
            transition = studio.project.create("TransitionTimeline");
            transition.event = loop;
        }
        transition.length = seconds;
        function proxy(type) {
            var matches = transition.modules.filter(function (module) {
                return exactType(module, type) && module.audioTrack && module.audioTrack.id === sound.audioTrack.id;
            });
            requireCondition(matches.length <= 1, "Duplicate transition proxy " + type);
            var result = matches.length ? matches[0] : studio.project.create(type);
            result.audioTrack = sound.audioTrack;
            result.parameter = transition;
            result.start = 0;
            result.length = seconds;
            result.isAsync = true;
            return result;
        }
        var source = proxy("TransitionSourceSound");
        var destination = proxy("TransitionDestinationSound");
        function fade(owner, related, fadeIn) {
            var type = fadeIn ? "TransitionDestinationFadeInCurve" : "TransitionSourceFadeOutCurve";
            var relation = fadeIn ? "fadeInCurve" : "fadeOutCurve";
            var curve = owner[relation];
            requireCondition(!curve || exactType(curve, type), "Unexpected transition fade type");
            if (!curve) {
                curve = studio.project.create(type);
                owner[relation] = curve;
                curve.startPoint = studio.project.create("AutomationPoint");
                curve.endPoint = studio.project.create("AutomationPoint");
            }
            curve.relatedModule = related;
            curve.startPoint.position = 0;
            curve.startPoint.value = fadeIn ? 0 : 1;
            curve.startPoint.curveShape = fadeIn ? -0.2547189 : 0.25471893;
            curve.endPoint.position = seconds;
            curve.endPoint.value = fadeIn ? 1 : 0;
            requireCondition(curve.isValid && owner.isValid, "Invalid transition fade");
        }
        fade(source, destination, false);
        fade(destination, source, true);
        requireCondition(transition.isValid, "Invalid loop transition");
    }

    requireCondition(String(studio.project.filePath).replace(/\\/g, "/").toLowerCase() === expectedProject,
        "Refusing to modify a different Studio source project");
    requireCondition(studio.version.productVersion === 2 && studio.version.majorVersion === 3,
        "Requires the FMOD Studio 2.03 scripting API");
    studio.project.model.Event.findInstances().forEach(function (event) {
        preserved.push({ path: event.getPath(), id: event.id });
    });
    var selected = definitions;
    if (typeof M3_AUTHORING_PATHS !== "undefined") {
        requireCondition(Array.isArray(M3_AUTHORING_PATHS) && M3_AUTHORING_PATHS.length > 0,
            "M3_AUTHORING_PATHS must be a non-empty array of exact event paths");
        var requested = {};
        M3_AUTHORING_PATHS.forEach(function (path) {
            requireCondition(typeof path === "string" && definitions.some(function (definition) {
                return definition.path === path;
            }), "Unknown event path in M3_AUTHORING_PATHS: " + path);
            requireCondition(!requested[path], "Duplicate event path in M3_AUTHORING_PATHS: " + path);
            requested[path] = true;
        });
        selected = definitions.filter(function (definition) { return requested[definition.path]; });
    }
    var active = selected.filter(function (definition) {
        var ready = true;
        layersFor(definition).forEach(function (layer) {
            timelineStart(layer);
            validateLayerMix(layer);
            var path = sourcePath(definition, layer);
            if (!studio.system.getFile(path).exists()) {
                console.log((definition.reserved ? "M3_RESERVED_NOT_DELIVERED " : "M3_NOT_DELIVERED ") + path);
                ready = false;
            }
        });
        return ready;
    });
    requireCondition(active.length > 0, "No delivered sources found (nothing changed)");
    var banks = studio.project.model.Bank.findInstances().filter(function (bank) { return bank.name === bankName; });
    requireCondition(banks.length <= 1, "Duplicate " + bankName + " banks");
    var bank = banks.length ? banks[0] : null;
    requireCondition(!bank || !bank.isMasterBank, bankName + " cannot replace the master bank");
    active.forEach(function (definition) {
        layersFor(definition).forEach(function (layer) {
            var matches = assetMatches(layer.file);
            requireCondition(matches.length <= 1 && matches.every(function (asset) {
                return asset.isValid && asset.length > 0;
            }), "Invalid or duplicate root asset for " + layer.file);
            if (matches.length) {
                var window = sourceWindow(layer, matches[0]);
                if (definition.loopEnd !== undefined) {
                    var steadyStart = layer.introSourceEnd === undefined ? timelineStart(layer) : definition.loopStart;
                    var clipEnd = steadyStart + window.end - (layer.introSourceEnd === undefined ? window.start : layer.introSourceEnd);
                    requireCondition(definition.loopStart >= steadyStart && definition.loopEnd + (definition.crossfade || 0) <= clipEnd,
                        "Loop and crossfade exceed source " + layer.file);
                }
            }
        });
        var event = studio.project.lookup(definition.path);
        if (event) checkSimpleEvent(event, definition, bank);
    });

    // All no-delivery and conflicting-existing-event checks above are read-only.
    var robot = findFolder("Robot", workspace.masterEventFolder);
    var folders = {};
    if (!bank) {
        bank = studio.project.create("Bank");
        bank.name = bankName;
        bank.folder = workspace.masterBankFolder;
    }
    active.forEach(function (definition) {
        var event = studio.project.lookup(definition.path);
        var previousId = event ? event.id : null;
        if (!event) event = workspace.addEvent(leafName(definition.path), !!definition.spatialRange);
        event.mixerInput.output = definition.path.indexOf("event:/Robot/Pause/") === 0
            ? workspace.mixer.masterBus : studio.project.lookup("bus:/Gameplay");
        requireCondition(event && event.isValid, "Invalid event " + definition.path);
        if (definition.spatialRange) {
            event.automatableProperties.minimumDistance = definition.spatialRange[0];
            event.automatableProperties.maximumDistance = definition.spatialRange[1];
        }
        var folderName = definition.path.split("/")[2];
        if (!folders[folderName]) folders[folderName] = findFolder(folderName, robot);
        event.folder = folders[folderName];
        if (!event.banks.length) event.relationships.banks.add(bank);
        var layers = layersFor(definition);
        var authored = layers.map(function (layer, index) {
            var asset = deliveredAsset(definition, layer);
            var window = sourceWindow(layer, asset);
            var start = timelineStart(layer);
            var track = event.groupTracks.length > index ? event.groupTracks[index] : event.addGroupTrack(layer.track || "Audio");
            var sounds = event.timeline.modules.filter(function (module) {
                return module.audioTrack && module.audioTrack.id === track.id;
            }).sort(function (a, b) { return a.start - b.start; });
            if (layer.introSourceEnd !== undefined) {
                // Stretch only this source's attack; split at steady speed so direct seeks also land on the right sample.
                var introLength = definition.loopStart - start;
                var sourceLength = layer.introSourceEnd - window.start;
                requireCondition(introLength > 0 && sourceLength > 0 && layer.introSourceEnd < window.end,
                    "Invalid acceleration window in " + definition.path);
                var intro = sounds.length ? sounds.shift() : track.addSound(event.timeline, "SingleSound", start, introLength);
                intro.audioFile = asset;
                intro.start = start;
                intro.length = introLength;
                intro.pitch = 12 * Math.log(sourceLength / introLength) / Math.LN2;
                intro.startOffset = 100 * window.start / asset.length;
                if (layer.volumeDb !== undefined) intro.volume = layer.volumeDb;
                start = definition.loopStart;
                window = { start: layer.introSourceEnd, end: window.end, length: window.end - layer.introSourceEnd };
            }
            requireCondition(sounds.length <= 1, "Unexpected extra layer sounds in " + definition.path);
            var sound = sounds.length ? sounds[0] : track.addSound(event.timeline, "SingleSound", start, window.length);
            sound.audioFile = asset;
            sound.start = start;
            sound.length = window.length;
            sound.isAsync = false;
            sound.looping = false;
            sound.startOffset = 100 * window.start / asset.length;
            if (layer.randomSlice) {
                // Non-dB randomizers span both sides of the base. Leave room for the complete slice.
                var span = 100 * (asset.length - window.length) / asset.length;
                sound.startOffset = span / 2;
                var randomizers = sound.modulators.filter(function (m) {
                    return exactType(m, "RandomizerModulator") && m.nameOfPropertyBeingModulated === "startOffset";
                });
                requireCondition(randomizers.length <= 1, "Duplicate start offset randomizer in " + definition.path);
                var randomizer = randomizers.length ? randomizers[0] : sound.addModulator("RandomizerModulator", "startOffset");
                randomizer.amount = span;
            }
            // Omitted fields preserve existing authored gains and panning.
            if (layer.volumeDb !== undefined) sound.volume = layer.volumeDb;
            if (layer.stereoPan !== undefined) {
                requireCondition(track.mixerGroup && exactType(track.mixerGroup.panner, "MixerBusPanner"),
                    "Missing track output panner in " + definition.path);
                track.mixerGroup.panner.stereoPan = layer.stereoPan;
            }
            if (layer.fadeIn) configureFade(sound, layer.fadeIn, true);
            if (layer.fadeOut) configureFade(sound, layer.fadeOut, false);
            requireCondition(sound.isValid, "Invalid source sound in " + definition.path);
            return { sound: sound, sourceSeconds: asset.length, file: sourcePath(definition, layer), window: window,
                volumeDb: layer.volumeDb, stereoPan: layer.stereoPan };
        });
        var sound = authored[0].sound;
        if (definition.loop) {
            var loopStart = definition.loopStart === undefined ? 0 : definition.loopStart;
            var loopEnd = definition.loopEnd === undefined ? sound.length : definition.loopEnd;
            var crossfade = definition.crossfade || 0;
            requireCondition(loopStart >= 0 && loopEnd > loopStart && authored.every(function (layer) {
                return layer.sound.start <= loopStart && loopEnd + crossfade <= layer.sound.start + layer.sound.length;
            }), "Loop and crossfade exceed a source in " + definition.path);
            if (definition.tailStart !== undefined)
                requireCondition(loopEnd + crossfade < definition.tailStart && definition.tailStart < sound.length,
                    "Loop crosses the closing tail in " + definition.path);
            var loops = existingLoops(event);
            var markerTrack = event.markerTracks.length ? event.markerTracks[0] : event.addMarkerTrack();
            var loop = loops.length ? loops[0] : markerTrack.addRegion(loopStart, loopEnd - loopStart, "Loop",
                studio.project.regionLoopMode.Looping);
            loop.position = loopStart;
            loop.length = loopEnd - loopStart;
            if (definition.holdName) configureHold(event, loop, definition.holdName);
            if (crossfade > 0) {
                authored.forEach(function (layer) { configureCrossfade(loop, layer.sound, crossfade); });
                requireCondition(loop.transitionTimeline.modules.length === 2 * authored.length, "Unexpected transition content");
            }
            requireCondition(loop.isValid && closeEnough(loop.position + loop.length, loopEnd), "Invalid loop in " + definition.path);
        }
        if (definition.limiterCeilingDb !== undefined) {
            // Catch isolated peaks in the grass texture without limiting other tracks.
            var chain = event.masterTrack.mixerGroup.effectChain;
            var limiters = chain.effects.filter(function (effect) { return exactType(effect, "LimiterEffect"); });
            requireCondition(limiters.length <= 1, "Duplicate limiter in " + definition.path);
            var limiter = limiters.length ? limiters[0] : chain.addEffect("LimiterEffect");
            limiter.ceiling = definition.limiterCeilingDb;
            limiter.release = 10;
            // The limiter follows the event fader. Trim both grass layers together after it.
            var trims = chain.effects.filter(function (effect) { return exactType(effect, "GainEffect"); });
            requireCondition(trims.length <= 1, "Duplicate output trim in " + definition.path);
            var trim = trims.length ? trims[0] : chain.addEffect("GainEffect");
            trim.gain = definition.outputGainDb;
        }
        if (definition.variantParameter) configureVariantTakes(event, definition, authored);
        var parameters = definition.sourceRoot === animalRoot ? [] : configureParameters(event, definition);
        if (definition.path === "event:/Robot/Terrain/GrassRoll") configureGrassIntro(event, definition);
        requireCondition(sound.isValid && event.is3D() === !!definition.spatialRange,
            "Unexpected event spatialization in " + definition.path);
        requireCondition(event.isOneShot() === !definition.loop, "Unexpected one-shot state in " + definition.path);
        requireCondition(!previousId || previousId === event.id, "Existing M3 event GUID changed");
        console.log("M3_EVENT " + JSON.stringify({ path: definition.path, guid: event.id,
            sources: authored.map(function (layer) { return { file: layer.file, sourceSeconds: layer.sourceSeconds,
                trimStart: layer.window.start, trimEnd: layer.window.end, timelineStart: layer.sound.start,
                soundSeconds: layer.sound.length, volumeDb: layer.volumeDb, stereoPan: layer.stereoPan }; }), loop: !!definition.loop,
            loopStart: definition.loopStart, loopEnd: definition.loopEnd, crossfade: definition.crossfade || 0,
            hold: definition.holdName || null, tailStart: definition.tailStart,
            parameters: parameters, reserved: !!definition.reserved }));
    });
    preserved.forEach(function (entry) {
        var event = studio.project.lookup(entry.path);
        requireCondition(event && event.id === entry.id, "Existing event GUID changed: " + entry.path);
    });
    requireCondition(studio.project.save(), "Saving the M3 source project failed");
    console.log("M3_READY " + active.length + " delivered events in " + bankName +
        "; " + preserved.length + " existing event GUIDs retained. Build and bind separately.");
}());
