# Explicit character secondary motion

`CharacterSecondaryMotionProfile` is shared authoring data for Avatar and NPC
pipelines. It contains exact source-relative paths and model-specific settings,
without depending on game assemblies. Generated content uses native Unity/SDK
components and must not reference this profile or a custom runtime DLL.

The existing **Secondary Motion** option is backward compatible: without a
profile it still uses the source Marrow Avatar's two breast assignments and the
legacy sphere/drive setup. Selecting a profile opts a newly generated NPC into
the explicit profile route. Existing assets are never migrated automatically.

An explicit profile requires the separate `ExplicitSecondaryMotionProfile`
provider capability, even when `LocalGrip` is disabled. A legacy breast-only
provider cannot silently discard the profile and build its older default rig.

## Open an existing NPC

Right-click a single **NPC Definition** in the Project window and choose
**Marrow NPC Toolkit > Edit Sphere Contacts**. The shortcut requires a source
prefab, enabled Secondary Motion and at least one all-sphere region.
Alternatively, drag the definition into **Step 2 > NPC Definition** under
**Tools > Marrow NPC Toolkit**. For a new profile, use **Assets > Create >
Marrow NPC Toolkit > Character Secondary Motion Profile**, configure its regions
in the Inspector and assign it to **Explicit motion profile** in Step 2.

## Model preparation

Author breast/butt deform bones and smooth skin weights in the source model.
Covering garments must have corresponding weights. A bone name is not proof of
deformation support: validation requires positive skin weights on each assigned
bone. Use unique hierarchy paths, explicit Left/Right semantics and the correct
canonical physical owner. Review contact geometry, mass and spring tuning per
model and outfit, then set `SettingsReviewed`. Example numbers are starting
values, not a universal quality preset.

Compound sphere, capsule and box contacts are supported. Each NPC profile region
uses two configurable joints: a compliant inner linear limit and an outer hard
limit, with rotation locked and target-position drives off. The Patch 6 provider
registers each passive body and both joint caches in MarrowEntity for pool
restoration; passive regions are not additional driven PuppetMaster muscles.

**Localized secondary grips are a separate provider capability.** Setting
`LocalGrip` requires `SecondaryMotionGrips`. The project Patch 6 provider supplies
a GenericGrip over the complete authored contact set, a contour-centered grip
target, an InteractableHost and Entity tracker linked to that region's own
MarrowBody. It appends the host/tracker/pool/AgentLink references in deterministic
profile order. Provider preflight requires the project's valid hand-pose assets.
Other providers must explicitly advertise this capability. Editor structure
validation does not establish BONELAB runtime feel or performance.

For player Avatars, use the official Marrow soft-body bone assignments and body
shape authoring. Do not apply the NPC rigidbody builder directly to animated
Avatar bones: that can compete with the runtime Avatar solver.

## Adjust sphere contacts in Scene view

In **Secondary Motion**, assign an explicit NPC motion profile, then click
**Edit sphere contacts in Scene view**. This opens the source prefab as a
backdrop. Edits write to the assigned motion profile. Duplicate and reassign
the profile first if another definition or avatar uses it.

1. Choose a region. Use **Refresh skin and frame region** after changing the
   pose or renderer visibility. Orange marks the selected sphere, white the
   rest of its group and cyan the other groups. Compare front and side views.
2. Use **Move** or **Resize** in the Scene view, or enter bone-local values
   in millimetres. Duplicate and position a sphere to cover a missed area.
   The group keeps one secondary body and one grip. Undo works on the profile.
3. Green skin samples are within the selected tolerance, blue samples lie
   outside the contacts and pink ones lie inside. The measurement uses the
   minimum signed distance across the spheres at each vertex with at least
   50% weight on this bone. It includes enabled skinned clothing. For dense
   meshes the display subsamples dots, while the count uses every sample.
   This measures the current pose, with more influence from dense geometry.
4. Check the gap to the opposite group. A warning means the closest sphere
   pair has less clearance than the larger single-side hard limit plus the
   displayed margin. Auto Fit reserves half this distance on each side of the prefab’s local X midplane. Check both sides
   under movement and contact in game.
5. Mark each edited region **Settings reviewed** after inspection. Save the
   profile and rebuild the native NPC and pallet. An external authoring script
   that regenerates profiles can replace manual edits. Use the toolkit's native
   build with the saved profile for manual adjustments.

### Fit and compare

- Save a JSON preset before a large adjustment. Loading replaces only this
  region’s spheres and requires a matching region ID and bone path. Use the same
  rig and scale. The preset stores centres and radii in bone-local coordinates.
- Set the sphere count and radius range. **Auto Fit this side** uses the sampled
  mesh and works on paired regions. **Exclude center gap** omits samples in the
  reserved central strip during fitting. The full sample count still includes
  those vertices. The window flags coverage below 80% as a visual reminder.
  Inspect the distribution and the visible surface before approving a fit.
- **Mirror to other side** reflects the world-space contacts through the prefab
  root’s local X midplane and converts them to the opposite bone’s coordinates.
  This replaces that group and clears its review flag. Asymmetric models can
  benefit from fitting the two sides separately. Use Undo to reverse either action.
- **Show owner collider** draws the configured anatomy shape at the owner bone
  in amber. Automatic provider fitting can change the final collider.
- **Preview push and release** lets you drag a green outline to the travel limit.
  Releasing it runs a local spring estimate with the region’s mass, gravity,
  drag, soft and hard limits, spring and damping. This model omits skin deformation,
  contacts, angular motion and the game solver. It leaves the source untouched.
- **Protect profile** labels the profile asset with `ProtectNpcContacts` and
  disables automatic fitting, mirroring into it and loading presets. Direct
  edits remain available. Generators must check `NpcContactTools.IsProtected`
  before replacing a saved profile. Unity labels cannot prevent writes by
  external scripts that ignore them.

Only groups made entirely of spheres use this editor. Boxes and capsules remain
available in the profile Inspector. No preview component ships with the NPC.

For scripted fitting, pass a curved patch of world-space skin samples to
`CharacterContactFitting.FitSurfaceSpheres`. Use the same midplane origin,
opposite normals and half the desired gap as clearance on each side. Check
the resulting pair with `SphereGap` and test the generated prefab under load.

## Hair

Use a separate skinned hair renderer. Record `ExpectedMesh` and
`ExpectedMeshFingerprint = CharacterSecondaryMotionUtility.MeshFingerprint(mesh)`
when painting `MaxDistances`. The array must match the actual Cloth simulation
vertex order/count, which may differ from render vertices because of welding.
Root vertices should remain fixed and selected tips should have limited travel.
Reordered/reimported mesh content invalidates the paint even if the same Mesh
asset and vertex count remain.

`ConfigureHair(profile, root)` creates new Cloth only; it refuses to overwrite
an existing simulation and rolls back newly added Cloth on any failure. Hair
collision uses explicitly listed capsule paths. This is controlled hair motion,
not automatically grabbable hair or arbitrary world/hand interaction.

Build hair on the source Avatar first. The NPC provider preserves that authored
Cloth and replaces inert source collision references with reserved trigger
capsule helpers under physical renderer bridges, so the collision follows the
ragdoll. Native graph validation excludes only those named hair helpers from the
canonical body-contact collider count and checks their exact authored geometry.

Inspect slow contact, pulling, release, locomotion, rapid turns, falls, pooling
and several simultaneous NPCs on Quest. Source validation and prefab reload
checks establish the graph; BONELAB testing establishes feel and performance.
