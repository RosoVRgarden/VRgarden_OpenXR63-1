# GoDNA → Unity importer (stage 1)

Builds a Unity prefab from a MetaHuman exported with GoDNA Human Exporter (the `.gdna` folder).

## Install

1. Package Manager → **Add package by name** → `com.unity.nuget.newtonsoft-json`.
2. Copy the `Editor` folder into your project, e.g. `Assets/GoDNAUnity/Editor/`.
3. Project Settings → Quality → **Skin Weights: Unlimited** (MetaHuman faces use up to 8 influences per vertex).

## Use

1. Copy the whole export folder (`one.gdna`, `meshes/`, `textures/`) into `Assets/Characters`
   Its textures and FBX import with the right settings automatically. If you copied it before installing this, select the `.gdna` and run **Assets → GoDNA → Reapply Import Settings**.
2. Select the `.gdna` → **Assets → GoDNA → Build Character Prefab** (also on the right-click menu).
3. The prefab is written next to the `.gdna`; generated meshes, materials and textures go in `Generated/`.
   Rebuilding overwrites them in place.

## What stage 1 does

| Part | Status |
|---|---|
| Body, face, clothes on one skeleton | Done: rebound to the body's bones by name; the face's FACIAL_* joints are moved over |
| Materials | URP Lit (or Built-in Standard), chosen per surface through `section_slots` |
| Skin, teeth | Baked base colour + normal + roughness (from SRMF / SRM, assumed in G) |
| Eyes | Provisional: iris composited over the sclera (`GdnaMaterials.IrisRadiusScale` to tune) |
| Eye occlusion, lacrimal fluid, saliva, cartilage | Hidden (triangles removed from a mesh copy) |
| Eyelashes, hair cards | Colour from Unreal's melanin formula, alpha-clipped by the card coverage |
| Clothes | Fabric A colour + normal + AO only |
| Hair cards | Rigid on the `head` bone |
| Humanoid avatar | Built from Unreal's bone names |
| Non-MetaHuman (glTF / plain) materials | From the manifest's `graph` block |

## Not yet (next stages)

- ARKit blend shapes baked from `*_arkit_poses.fbx` (66 frames, 24 fps; frame 0 neutral).
- Skin weights for eyebrow/hair cards from the face mesh, so eyebrows follow expressions.
- Skin (subsurface), eye (refraction), hair (anisotropic) and fabric shaders.
- Card LODs 1–4, LOD groups.
