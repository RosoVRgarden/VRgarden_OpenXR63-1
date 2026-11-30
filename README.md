# VRgarden_OpenXR63-1

This VR template is ready to use with the Oculus Quest and the HTC Vive Pro. It includes examples of action-based locomotion, direct interactables, ray interactables, simple objects, physics-based objects, as well as actions such as climbing a ladder, moving with a lift, and cranking. It also introduces the concept of presence as a way to trigger events, in this case starting an animation. This version adds three new locomotion modes: jumping (the Y button on the Oculus), swimming and diving (using a breaststroke motion when you are in a body of water) and a boat moved with the triggers and grips.

This update also includes a working version of Quixel Bridge for Unity 6 and a manual import when using Quixel textures from Fab.com, as well as helper tools for lighting, lightmapping and optimisation (**Tools › VRgarden**).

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
- `SwimLocomotionProvider.cs` (XRI 3 locomotion provider) on `XR Origin > Locomotion > Swim`.
- Hold both grips and sweep the controllers to swim; release grips to bring the hands forward without moving back. Water drag, max speed, buoyancy and vertical swimming are adjustable.
- Only active inside a trigger collider tagged **water**. Gravity and jumping are suspended in the water.
- **Head Above Water**: the eyes float 15 cm above the surface (slider, can be changed during Play).
- **Diving**: hold the grips without moving the hands to go down, hold a trigger to go up (never above the floating height). Diving stops at the bottom of the water volume.
- **Exit**: Y or B (Vive: trackpad) swims to the nearest ground tagged `surface` and steps out.

### 2. Gravity and jump (Oculus: Y button; Vive: left trackpad click)
- XRI **Jump Provider** (`Locomotion > Jump`) on the left controller Y button, 1.25 m, hold-to-jump-higher, no double jump. Uses the XRI **Gravity Provider** (`Locomotion > Gravity`, ground check ignores triggers).

### 3. Automatic doors (Door_Animation, Door_Sliding)
- `AutoDoor.cs` on `Door_Animation > Door Trigger Zone`.
- The door opens when the Player approaches (enters an invisible collider) and closes once the player is a door-width past the threshold; it reverses smoothly mid-swing.
- **Door_Sliding**: the same door as a sliding door (animation `Door Slide`, controller `Door_Sliding`), sliding into a wall pocket.

### 4. Crank with sliding cubes
- `CrankWheel.cs` (grabbable crank following the hand, 3 turns, haptic ticks, 0–1 value + event) and `CrankCubeSeparator.cs`.
- `Direct Interaction > Crank` left of the cabinet at standing height (post, hub, arm, handle) with two cubes (blue/orange) behind it that slide apart when cranking clockwise and come back anticlockwise.

### 5. Presence pad works with the CharacterController
- `PlayAnimation.cs`: the pad trigger reaches 2 mm up (Trigger Height), uses a kinematic rigidbody, tracks the player more robustly.

### 6. Lift
- `lift.cs`: the lift carries the player by its movement instead of parenting the XR Origin (no more rig distortion / falling through the platform).
- `lift > Sphere`: Simple Interactable + Poke Filter; the lift starts on press (Select) anywhere on the button, colour feedback kept.
- XRI interaction layer **Poke**; **Poke Interactor** on each hand (fingertip).

### 7. XR Origin
- **Move** on the right stick, **continuous turn** on the left stick.
- Climb provider disables Move and Jump while climbing.
- CharacterController radius 0.1 → 0.2 m so it can interact with objects on the ground.
- Poke interactors: handedness Left/Right, added (first) to each hand's Interaction Group.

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
- **Tools › Material › Material Importer (Quixel Fab)**
- Loads a Fab download folder (auto-detects BaseColor, Normal, Roughness, Gloss, Metalness, AO, Displacement, Opacity, ORM/ORDp), packs Metallic+Smoothness and Opacity into alpha like Bridge did, sets import settings, creates a URP/Lit material in `Megascans/Surfaces/<name>`.

### 11. Timeline Clip Offset Tool rewritten
- **Tools › VRgarden › Timeline Clip Offset Tool** (`Editor/TimelineOffsetEditor.cs`): saving and Undo fixed, 'Apply to all clips' limited to the selected character, Scene-view hook always active, normal selection kept (Shift only), no constant repainting, character ignored by the click, correct track-space conversion, facing direction option, typed position, Timeline refresh, clip markers in the Scene view.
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
- **Tools › Performance › Optimiser** (or right-click an FBX)
- Based on the wiki [LOD](https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/LOD) page.
- Scene triangles, heaviest objects and objects without LOD; **Measure** plays the scene and reads draw calls, SetPass, shadow casters and texture memory.
- Level of detail of the selected model, with a checklist for smooth LOD transitions.

### 17. Texel Density Checker
A Unity editor tool for measuring and fixing **texel density**, so every model in a scene gets the same texture sharpness. It is a C# port of [Texel Density Checker](https://mrven.artstation.com/projects/e0Odaw) by Ivan "mrven" Vostrikov and contributors. It keeps the add-on's formulas, presets and colour gradient. Requires some testing. 

Select a mesh, pick your texture size and click a button:

- **Calculate** texel density and UV space for objects or selected faces, with square, non-square or custom texture sizes
- **Set** a target density by rescaling UV islands, using presets or Half / Double
- **Copy** the density of the active object to the other selected objects
- **Select** faces or UV islands by texel density or UV space
- **Visualise** texel density, UV islands, UV space and distortion with a checker material and colour overlays in the Scene view
  
Works with all render pipelines. Open it from **Tools ▸ Texel Density Checker**.
Released under GPL-3.0-or-later, like the original add-on.

### 18. Animation Browser
- **Tools › Animation › Animation Browser**.
- Scans a folder (and its subfolders) for Animator Controllers and lists their clips, with length, ⟳ for looping clips and **H** for Humanoid ones. Clips that no controller uses are grouped by the FBX file they come from.
- **Drag** a clip, or a whole controller or file (all its clips), onto a Timeline Animation track.

### 19. Attach Prop to Hand
- **Tools › Animation › Attach Prop to Hand**.
- Choose a Timeline clip (select it in the Timeline window, or drop its animation), a prop (a knife, a bottle…) and the left or right hand.
- The prop is parented to the character's hand bone, so it follows the animation, and an **Activation track** shows it only while that clip plays.
- **Props on this character** lists the props in each hand with a **Select** button, to rotate them into the grip.

### 20. Fix Unreal Animation
- **Tools › Animation › Fix Unreal Animation**.
- Clips made for an Unreal skeleton (pelvis, spine_01, thigh_l…) are imported as Generic and only play on the exact same skeleton, e.g. a UE5 clip fails on a UE4 mannequin. The tool re-imports them as **Humanoid** so Unity retargets them onto any Humanoid character.
- Works on selected files or a whole folder, with Bake Into Pose options for root rotation, height and position, and **Undo last fix**. Character models are left alone unless ticked.



