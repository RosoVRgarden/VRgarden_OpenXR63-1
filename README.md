# VRgarden_OpenXR63-1

This VR template is ready to use with the Oculus Quest and the HTC Vive Pro. It includes examples of action-based locomotion, direct interactables, ray interactables, simple objects, physics-based objects, as well as actions such as climbing a ladder, moving with a lift, and cranking. It also introduces the concept of presence as a way to trigger events, in this case starting an animation. This version adds three new locomotion modes: jumping (the Y button on the Oculus), swimming and diving (using a breaststroke motion when you are in a body of water) and a boat moved with the triggers and grips.

This update also includes a working version of Quixel Bridge for Unity 6 and a manual import when using Quixel textures from Fab.com, as well as helper tools for characters, animation, sound, materials, lighting and optimisation (**Tools** menu: Animation, Audio, Material, Performance, Utils).

Requires Unity 6000.3.23f1 or later, with XR Interaction Toolkit 3.3.2 or later.

Thanks to Another Creative Technologist, C-Through and ValemVR for their tutorials.

## VR hands controls

| | **Left hand (interaction)** | **Right hand (locomotion)** |
|---|---|---|
| **Joystick** (Vive: trackpad) | Continuous turn (75°/s) | Move (2.5 m/s) |
| **Trigger** | Use the object you're holding | Use the object you're holding |
| **Grip** | Grab · climb | Grab · climb |
| **X button** | Start / pause the sun animation | - |
| **Y button** (Vive: trackpad click) | Jump · Exit | - |
| **B button** (Vive: trackpad click) | - | Exit |
| **Index fingertip** | Poke (lift button) | Poke (lift button) |
| **In the water** | Grips + sweep the arms: swim · grips held still: dive · trigger: go up | Same as left |
| **In the boat** | Trigger: left oar forwards · grip: left oar backwards | Trigger: right oar forwards · grip: right oar backwards |

Notes: On the Meta controller, the **trigger** is under your index finger and the **grip** button is on the side, under your middle finger. Because the trigger sits above the grip, you can use the trigger to swim up and the grip to swim down. **Exit** takes you out of the boat or the water and places you on the nearest ground tagged surface. In the boat, both triggers go forwards, both grips go backwards.

## Change log

All scripts are in `Assets/VRgarden2026/Scripts` (editor tools in `Scripts/Editor`).

### 1. Swimming locomotion (breaststroke and diving)
- `SwimLocomotionProvider.cs` (locomotion provider) on `XR Origin > Locomotion > Swim`.
- Hold both grips and sweep the controllers to swim; release grips to bring the hands forward without moving back. Water drag, max speed, buoyancy and vertical swimming are adjustable.
- Active inside a trigger collider tagged **water**. Gravity and jumping are suspended in the water.
- **Head Above Water**: the eyes float 15 cm above the surface (can be changed).
- **Diving**: hold the grips without moving the hands to go down, hold a trigger to go up.
- **Exit**: Y or B (Vive: trackpad) swims to the nearest ground tagged `surface` and steps out.

### 2. Gravity and jump (Oculus: Y button; Vive: left trackpad click)
- **Jump Provider** (locomotion provider) on `XR Origin > Locomotion > Jump`. Use left controller Y button.
- 
### 3. Automatic doors (Door_Animation, Door_Sliding)
- `AutoDoor.cs` on `Door_Animation > Door Trigger Zone`.
- The door opens when the Player approaches (enters an invisible collider) and closes once the player is a door-width past the threshold; it reverses smoothly mid-swing.
- **Door_Sliding**: the same door as a sliding door (animation `Door Slide`, controller `Door_Sliding`), sliding into a wall pocket.

### 4. Crank with sliding cubes
- `CrankWheel.cs` (grabbable crank following the hand, 3 turns).
- `Direct Interaction > Crank` left of the cabinet at standing height with two cubes (blue/orange) behind it that slide apart when cranking clockwise and come back anticlockwise.

### 5. Presence pad works with the CharacterController
- `PlayAnimation.cs`: the pad trigger reaches 2 mm up (Trigger Height), uses a kinematic rigidbody, tracks the player more robustly.

### 6. Lift
- The lift carries the player by its movement: `lift.cs`.
- Simple Interactable + Poke Filter sphere; the lift starts on press (Select) anywhere on the button with colour feedback. 
- **Poke Interactor** on each hand (fingertip).

### 7. XR Origin
- **Move** on the right stick, **continuous turn** on the left stick.
- Climb provider disables Move and Jump while climbing.
- CharacterController radius 0.1 → 0.2 m so it can interact with objects on the ground.

### 8. Scene Status (beginner report)
- Object **Scene Status** with `SceneStatus.cs` and `Editor/SceneStatusEditor.cs`.
- Colour-coded Inspector report: Things to check, Camera, Audio, Locomotion, Directional light, Post-processing volumes, Hands & interaction, Lights & Forward+, Lights, Scene interactables.
- Checks include: opaque/depth texture (only required when KWS, KWS2 or R.A.M 3 is installed), extra cameras (e.g. imported with an FBX), FBX models without collider (with Discard / Restore).

### 9. Sun Controller
- Sun position from the real solar position (NOAA) for a chosen city, capable of animating the sun.
- `SunController.cs` and `Editor/SunControllerEditor.cs` on the Directional Light (Realtime, not Static).
- City menu (Taichung, Taipei, Kaohsiung, Tokyo, Sapporo, London, Antarctica), north offset with Scene-view compass, time of day.
- Synchronise Clock (computer clock, Taiwan time, converted to the city's time zone).
- Play-mode animation: 1–5 minutes for 3, 6, 12 or 24 hours of sun. **X button** starts / pauses it in VR, and the simulated time is shown at the top right of the headset view while it runs.
- Warm sunrise/sunset colours, darker sky and ambient at night, light fades below the horizon.
- Interactive 'Sun Over The Day' bar (sunrise, solar noon, sunset) and Kelvin colour sliders.

### 10. Megascans / Fab manual material importer
- **Tools › Material › Material Importer**
- Loads a Fab download folder (auto-detects BaseColor, Normal, Roughness, Gloss, Metalness, AO, Displacement, Opacity, ORM/ORDp), packs Metallic+Smoothness and Opacity into alpha like Bridge did, sets import settings, creates a URP/Lit material in `Megascans/Surfaces/<name>`.

### 11. Timeline Clip Offset Tool rewritten
- **Tools › Animation › Timeline Clip Offset Tool** (`Editor/TimelineOffsetEditor.cs`): saving and Undo fixed, 'Apply to all clips' limited to the selected character, Scene-view hook always active, normal selection kept (Shift only), no constant repainting, character ignored by the click, correct track-space conversion, facing direction option, typed position, Timeline refresh, clip markers in the Scene view.
- Fills in the character, Timeline and Playable Director automatically from the selection.

### 12. Boat
- `RowingBoat.cs` on the boat (tag **boat**), `BoatRowingProvider.cs` on `XR Origin > Locomotion > Row`.
- Walk into the boat to sit down facing the bow; press any trigger or grip to push off from the shore.
- Each hand is one oar: **trigger = forwards, grip = backwards**; one hand turns the boat. Smooth start and stop, the boat stays on the water.
- **Forward Speed**, **Backward Speed** and **Turn Speed** sliders on the boat.
- Exit (Y or B; Vive: trackpad): the boat returns to the nearest shore tagged **surface** and the player steps out.

### 13. Lighting Check
- Object **`* Lighting Check *`** in the Hierarchy.
- Finds lighting and lightmapping problems based on Unity's [Lightmapping Troubleshooting Guide](https://discussions.unity.com/t/lightmapping-troubleshooting-guide/895352) and recommends fixes.
- **VR safe** section: lighting settings checked against the wiki [Light Settings](https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/Light-Settings) page.
- Scene lighting: lamps Baked with soft shadows, Light Probe Group, Baked GI, SSAO on `PC_Renderer`.

### 14. Lightmap Model Check
- **Tools › Material › Lightmap Model Check**
- Checks an imported model's lightmap UVs, static flags and materials (predicted reflectivity, half-metal warning) and recommends Lighting settings.

### 15. Texture & Material Flip
- **Tools › Material › Texture & Material Flip**
- Flip X, Y or XY, rotate 90°, with a preview; works on textures and on every texture of a material.

### 16. Optimiser
- **Tools › Performance › Optimiser** (select the FBX first)
- Based on the wiki [LOD](https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/LOD) page.
- Scene triangles, heaviest objects and objects without LOD; **Measure** plays the scene and reads draw calls, SetPass, shadow casters and texture memory.
- Level of detail of the selected model, with a checklist for smooth LOD transitions.

### 17. Texel Density Checker
**Tools › Material › Texel Density Checker**. A Unity editor tool for measuring and fixing **texel density**, so every model in a scene gets the same texture sharpness. It is a C# port of [Texel Density Checker](https://mrven.artstation.com/projects/e0Odaw) by Ivan "mrven" Vostrikov and contributors. It keeps the add-on's formulas, presets and colour gradient. Requires some testing. 

Select a mesh, pick your texture size and click a button:

- **Calculate** texel density and UV space for objects or selected faces, with square, non-square or custom texture sizes
- **Set** a target density by rescaling UV islands, using presets or Half / Double
- **Copy** the density of the active object to the other selected objects
- **Select** faces or UV islands by texel density or UV space
- **Visualise** texel density, UV islands, UV space and distortion with a checker material and colour overlays in the Scene view
  
Works with all render pipelines.
Released under GPL-3.0-or-later, like the original add-on.

### 18. Animation Browser
- **Tools › Animation › Animation Browser**.
- Scans a folder (and its subfolders) for Animator Controllers and lists their clips, with length, ⟳ for looping clips and **H** for Humanoid ones. Clips that no controller uses are grouped by the FBX file they come from.
- **Drag** a clip, or a whole controller or file (all its clips), onto a Timeline Animation track.
- Opens the `VRgarden Animations` folder by default; **Group by** Controllers or Folders; search by name.

### 19. Attach Prop to Hand
- **Tools › Animation › Attach Prop to Hand**.
- Choose a Timeline clip: select the character (or its track, or a clip) and the clip under the Timeline playhead is used; or drop its animation. Then a prop (a knife, a bottle…) and the left or right hand.
- The prop is parented to the character's hand bone, so it follows the animation, and an **Activation track** shows it only while that clip plays.
- **Props on this character** lists the props in each hand with a **Select** button, to rotate them into the grip.

### 20. Fix Animations
- **Tools › Animation › Fix Animations**. Drop the clip that doesn't play into **Drop a clip**, or check selected files or a whole folder.
- Clips made for an Unreal skeleton (pelvis, spine_01, thigh_l…) or downloaded from Mixamo (mixamorig:Hips…) are imported as Generic and only play on the exact same skeleton, e.g. a UE5 clip fails on a UE4 mannequin, a Mixamo walk does nothing on another character. The tool re-imports them as **Humanoid** so Unity retargets them onto any Humanoid character.
- **Loop walk, run and idle clips** (by name) so they repeat when stretched on the Timeline instead of freezing after one cycle.
- Works on selected files or a whole folder, with Bake Into Pose options for root rotation, height and position (explained under **What is root motion?**), and **Undo last fix**. Character models are left alone unless ticked.
- Also fixes Unreal exports whose bones carry a prefix (e.g. `rig_Manny1:pelvis`) and Humanoid files with a wrong avatar (no animation imported); clips named "Take 001" are renamed after their file.

### 21. Character Creator Import
- **Tools › Animation › Character Creator Import**: from a Character Creator export to an animated character, in four steps.
- **1. Import**: load the exported folder (checks for the .fbx, .json and textures folder) and copy it into `Assets/_Characters`.
- **2. Build**: opens Reallusion's **Import Characters** next to the Hierarchy, with the character chosen; press Build, then drag the new prefab into the scene.
- **3. Timeline**: select the character and create its Timeline (in `Assets/_Characters/Timelines`), with a Playable Director and an Animation Track bound to it; add clips from the Animation Browser.
- **4. Clips Positioning**: Shift + click in the Scene view (or Manual mode) to place where the clips start, like the Timeline Clip Offset Tool.

### 22. Timeline Trigger Zone
- **Tools › Animation › Timeline Trigger Zone** (`TimelineTrigger.cs` on a trigger collider).
- **Start zone** or **Stop zone**: walking in plays or stops one or more Timelines, Animators (fire a trigger, play a state, set a bool, switch off) and **Events** (call a function on any object).
- Loops, end action (hide the characters, keep the last pose or go back to the first pose), hidden until triggered, play again.
- Saves resources: characters don't animate before or after their Timeline plays. The zone is see-through in the Scene view (blue = start, red = stop) and invisible in Play mode.
- From a script: `TimelineRunner.For(director).Play(loops, endAction)` / `.Stop(endAction)`.

### 23. Walk Path
- **Tools › Animation › Walk Path** (`WalkPath.cs` on the character).
- The character walks along a spline (Unity Splines package) while its Timeline plays, facing the way it goes; **Create a path** makes a first spline.
- **Walk speed** to match the walking animation (no sliding feet), or 0 to spread the walk over the Timeline. At the end of the path it waits while the Timeline carries on.
- **Stop when it bumps into something**: a *Bump sensor* capsule stops the character and returns it to its first pose; **Log bumps in the Console** shows what it touched.

### 24. Sound Browser
- **Tools › Audio › Sound Browser**: lists the sounds of the `VRgarden Sounds` folder (or any folder), by subfolder, with length and search.
- Click a sound to play it, click again to stop; **Loop** to check background sounds.
- **Make an Audio Source**: a 3D Audio Source with the sound (Play on Awake and Loop on, Output Master, Spatial Blend 1, Min/Max Distance 5/10 m).
- **Normalise**: measures loudness in LUFS (ITU-R BS.1770 / EBU R128) and saves a `_norm` copy at the target loudness (-16 LUFS by default) without clipping.

### 25. Export New Version as Package
- **Tools › Utils › Export New Version as Package**: packs the assets changed since the last export, to update the student computers.
- Never exported: scenes, baked lighting, samples, `VRgarden Animations` and `VRgarden Sounds` (shared separately).

All tool windows share the same look: a title banner and framed sections with tips on hover.
