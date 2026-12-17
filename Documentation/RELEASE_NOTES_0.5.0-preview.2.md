# Marrow NPC Toolkit 0.5.0-preview.2 (unreleased)

This development snapshot adds an optional motion profile and a Scene view
editor for fitting sphere contacts to weighted meshes. Definitions without
a profile keep the two Marrow breast assignments when Secondary Motion is on.

Use Unity 2021.3.16f1 with the official Marrow SDK 1.2.0. Install the core
and Patch 6 provider from the same commit, in that order. Follow the
[installation guide](../README.md#installation) with that commit in place
of the previous tag. Keep donor assets and project settings local.

Right-click a configured NPC Definition and choose **Marrow NPC Toolkit >
Edit Sphere Contacts**. The [authoring guide](../Packages/com.vergil333.marrow-npc-toolkit/Documentation~/secondary-motion.md)
describes the mesh overlay, profile review, local grips and hair binding.

Auto Fit and Mirror replace a sphere group. Save a preset before comparing
fits. The owner guide and sample counts help locate gaps. Protect profile
prevents bulk replacements by tools that honor the asset label. The green
drag-and-release preview estimates spring travel on a fixed pose. Test movement, impacts, grabbing and pool
reuse in BONELAB. Exact-package native builds and in-game validation on Quest
and Windows remain pending. The previous preview's release checklist and
runtime observations do not cover this snapshot.

## Development archive SHA-256

```text
0c4e4a6d31b3f6ddaf451ddf962e6a115f1bcfabb43336c93ba84fee270a0ca3  com.vergil333.marrow-npc-toolkit-0.5.0-preview.2.tgz
38a370656fea62ad0dec05f60cef517622938e8ceeb84fade082312c04f80acf  com.vergil333.marrow-npc-toolkit.patch6-0.5.0-preview.2.tgz
```
