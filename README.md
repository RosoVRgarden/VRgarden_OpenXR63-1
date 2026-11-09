# VRgarden_OpenXR63-1

This template is ready to use with the Oculus Quest and the HTC Vive Pro. It includes action-based locomotion, direct interactables (right hand), ray interactables (left hand), simple objects (sonic ball, transform), physics-based objects (cabinet, door), a ladder and a lift. It also introduces the concept of presence as a way to trigger events, in this case starting an animation. This version adds two new locomotion modes: jumping (the A button on Oculus / touchpad on Vive Pro) and swimming (which requires breaststroke when you are in a body of water).

This update also includes version 10.3 of Unity MCP (https://github.com/CoplayDev/unity-mcp). You need to follow the instruction in order to install it on your computer then configure it in Unity to work with your AI client. There is also a working version of Quixel Bridge for Unity 6 and a manual import when using Quixel textures from Fab.com.

Requires Unity 6000.3.23f1 or later, with XR Interaction Toolkit 3.0.7 or later.

Thanks to Another Creative Technologist, C-Through and ValemVR for their tutorials.

## VR hands controls

| | **Left hand (locomotion)** | **Right hand (interaction)** |
|---|---|---|
| **Joystick** (Vive: trackpad) | Move (2.5 m/s) | Continuous turn (75°/s) |
| **Grip** | Grab · climb | Grab · climb |
| **Trigger** | Use the object you're holding | Use the object you're holding |
| **A button** (Vive: trackpad click) | – | Jump (1.25 m) |
| **Index fingertip** | Poke (lift button) | Poke (lift button) |
| **In the Water** | Sweep the arms to swim | Sweep the arms to swim |

Notes: Grab touches an object to grab it; distance grab (ray) is off, no Teleport and Hand models animate with the grip and trigger.

## Change log

Unity 6000.3.23 </br>
OpenXR and URP (PC_RPAsset, Forward+)</br>
XR Interaction Toolkit 3.3.2</br>
Main scene: `Assets/VRgarden2026.unity`

### Major Changes

### 1. Swimming locomotion (breaststroke)
- New script `Assets/Scripts/SwimLocomotionProvider.cs` (XRI 3 locomotion provider) on `XR Origin > Locomotion > Swim`.
- Hold both grips and sweep the controllers to swim; release grips to bring the hands forward without moving back. Water drag, max speed, buoyancy and vertical swimming are adjustable.
- Only active inside the a space tagged **Water**.
  
### 2. Gravity and jump (Oculus: A button; Vive: trackpad click))
- Added XRI **Jump Provider** (`Locomotion > Jump`) on the right controller A button, 1.25 m, hold-to-jump-higher, no double jump. Uses the XRI **Gravity Provider** (`Locomotion > Gravity`, ground check ignores triggers).
  
### 3. Automatic door (Door_Animation)
- New script `Assets/Scripts/AutoDoor.cs` that triggers `Door_Animation > Door Trigger Zone`.
- Door opens when the Player approaches (interacts with invisible collider), closes once the player is a door-width past the threshold; reverses smoothly mid-swing.

### 4. Crank with sliding cubes
- New scripts `Assets/Scripts/CrankWheel.cs` (grabbable crank following the hand, 3 turns, haptic ticks, 0–1 value + event) and `Assets/Scripts/CrankCubeSeparator.cs`.
- New object `Direct Interaction > Crank` left of the cabinet at standing height (post, hub, arm, handle) with two cubes (blue/orange) behind it that slide apart when cranking clockwise and come back anticlockwise.

### 5. Presence pad works with the CharacterController
- `Assets/Scripts/PlayAnimation.cs` rewritten: the pad trigger reaches 2 m up (Trigger Height), uses a kinematic rigidbody, tracks the player more robustly. Inspector fields unchanged.

### 6. Lift
- `Assets/Scripts/lift.cs`: the lift now carries the player by its movement instead of parenting the XR Origin (no more rig distortion / falling through the platform).
- `lift > Sphere`: Grab Interactable and Rigidbody removed; now Simple Interactable + Poke Filter; lift starts on press (Select), colour feedback kept.
- New XRI interaction layer **Poke**; new **Poke Interactor** on each hand (fingertip).

### 7. XR Origin
- **Continuous turn** on the right stick (`Locomotion > Turn`, 75°/s).
- Climb provider disables Move and Jump while climbing.
- CharacterController radius 0.1 → 0.2 m so it can interact with objects on the ground.
- Poke interactors: handedness Left/Right, added (first) to each hand's Interaction Group.

### 8. Scene Status (beginner report)
- New object **Scene Status** with `Assets/Scripts/SceneStatus.cs` and `Assets/Scripts/Editor/SceneStatusEditor.cs`.
- Colour-coded Inspector report: Things to check, Camera, Audio, Locomotion, Directional light, Post-processing volumes, Hands & interaction, Lights & Forward+, Lights, Scene interactables.
- Checks include: opaque/depth texture (only required when KWS, KWS2 or R.A.M 3 is installed), extra cameras (e.g. imported with an FBX), FBX models without collider (with Discard / Restore).
  
### 9. Sun Controller
- Sun Controller from real solar position (NOAA) depending on the physical location of the user and capable of animating the sun.
- New scripts `Assets/Scripts/SunController.cs` and `Assets/Scripts/Editor/SunControllerEditor.cs` on the Directional Light.
- City menu (Taipei, Taichung, Kaohsiung, Tokyo, Sapporo, London, Antarctica), north offset with Scene-view compass, time of day, .
- Synchronise Clock (computer clock, Taiwan time, converted to the city's time zone).
- Play-mode animation: 1–5 minutes from 3 hours to one day of sun. 
- Warm sunrise/sunset colours, darker sky and ambient at night, light fades below the horizon.
- Interactive 'Sun Over The Day' bar (sunrise, solar noon, sunset) and Kelvin colour sliders.

### 10. Megascans / Fab manual material importer
- New window `Assets/Scripts/Editor/MegascansManualImporter.cs` (replaces the Quixel Bridge workflow).
- Loads a Fab download folder (auto-detects BaseColor, Normal, Roughness, Gloss, Metalness, AO, Displacement, Opacity, ORM/ORDp), packs Metallic+Smoothness and Opacity into alpha like Bridge did, sets import settings, creates a URP/Lit material in `Megascans/Surfaces/<name>`.

### 11. Timeline Clip Offset Tool rewritten
- `Assets/Scripts/Editor/TimelineOffsetEditor.cs`: saving and Undo fixed, 'Apply to all clips' limited to the selected character, Scene-view hook always active, normal selection kept (Shift only), no constant repainting, character ignored by the click, correct track-space conversion, facing direction option, typed position, Timeline refresh, clip markers in the Scene view.
- Fills in the character, Timeline and Playable Director automatically from the selection.
