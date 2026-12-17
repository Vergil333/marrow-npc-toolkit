using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Vergil333.MarrowNpcToolkit.Authoring;
using Vergil333.MarrowNpcToolkit.Editor.SecondaryMotion;

namespace Vergil333.MarrowNpcToolkit.Editor.Alignment
{
    // Only the explicit motion profile receives edits. The source prefab is a read-only backdrop.
    public sealed class NpcContactWindow : EditorWindow
    {
        [SerializeField] NpcDefinition definition;
        [SerializeField] int regionIndex, index;
        [SerializeField] bool samples = true, resize;
        [SerializeField] float tolerance = 10f, margin = 10f;
        Transform bone;
        Vector3[] skin;
        string error;
        Vector2 scroll;
        CharacterSecondaryMotionProfile Profile => definition ? definition.SecondaryMotionProfile : null;
        CharacterMotionRegion Region => Profile && Profile.Regions != null
            ? Profile.Regions.ElementAtOrDefault(regionIndex) : null;

        const string ContactMenu = "Assets/Marrow NPC Toolkit/Edit Sphere Contacts";

        [MenuItem(ContactMenu, true)]
        static bool CanOpenSelected()
        {
            var selected = Selection.activeObject as NpcDefinition;
            return Selection.objects.Length == 1 && selected && selected.IncludeSecondaryMotion
                && selected.SourceAvatar && selected.SecondaryMotionProfile
                && selected.SecondaryMotionProfile.Regions != null
                && selected.SecondaryMotionProfile.Regions.Any(SphereSet);
        }

        [MenuItem(ContactMenu, false, 2000)]
        static void OpenSelected()
        {
            if (CanOpenSelected()) Open((NpcDefinition)Selection.activeObject);
        }

        public static void Open(NpcDefinition value)
        {
            var w = GetWindow<NpcContactWindow>("NPC contacts");
            w.minSize = new Vector2(365, 360);
            w.definition = value;
            w.index = 0;
            w.regionIndex = Mathf.Max(0, w.Profile?.Regions?.FindIndex(SphereSet) ?? 0);
            w.OpenSource();
        }

        void OpenSource()
        {
            PrefabStageUtility.OpenPrefab(AssetDatabase.GetAssetPath(definition.SourceAvatar));
            Refresh();
            Frame();
        }

        void OnEnable()
        {
            SceneView.duringSceneGui += SceneGUI;
            Undo.undoRedoPerformed += Refresh;
            EditorApplication.delayCall += Refresh;
        }

        void OnDisable()
        {
            StopPreview();
            SceneView.duringSceneGui -= SceneGUI;
            Undo.undoRedoPerformed -= Refresh;
            EditorApplication.delayCall -= Refresh;
            SceneView.RepaintAll();
        }

        Transform Root()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            return definition && definition.SourceAvatar && stage != null && stage.prefabContentsRoot
                && stage.assetPath == AssetDatabase.GetAssetPath(definition.SourceAvatar)
                ? stage.prefabContentsRoot.transform : null;
        }

        void Refresh()
        {
            StopPreview();
            toolMessage = null;
            bone = null;
            skin = null;
            error = null;
            var root = Root();
            if (root && Region != null)
            {
                try
                {
                    bone = CharacterSecondaryMotionUtility.Resolve(root, Region.BonePath);
                    skin = root.GetComponentsInChildren<SkinnedMeshRenderer>()
                        .Where(r => r.enabled && r.sharedMesh && r.bones.Contains(bone))
                        .SelectMany(r => CharacterContactFitting.WeightedSkinPoints(r, bone, .5f)).ToArray();
                }
                catch (Exception ex) { error = ex.Message; }
            }
            Repaint();
            SceneView.RepaintAll();
        }

        void Frame()
        {
            if (!bone || !SphereSet(Region)) return;
            var bounds = new Bounds(bone.TransformPoint(Region.Colliders[0].Center), Vector3.zero);
            foreach (var c in Region.Colliders)
                bounds.Encapsulate(new Bounds(bone.TransformPoint(c.Center), Vector3.one * (2 * Radius(bone, c))));
            SceneView.lastActiveSceneView?.Frame(new Bounds(bounds.center, bounds.size * 1.6f), false);
        }

        static bool SphereSet(CharacterMotionRegion r) => r?.Colliders != null && r.Colliders.Count > 0
            && r.Colliders.All(c => c != null && c.Kind == CharacterMotionColliderKind.Sphere);

        static float Radius(Transform t, CharacterMotionCollider c)
        {
            var s = t.lossyScale;
            return c.Radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        float DistanceMm(Vector3 point)
        {
            float d = float.PositiveInfinity;
            foreach (var c in Region.Colliders)
                d = Mathf.Min(d, Vector3.Distance(point, bone.TransformPoint(c.Center)) - Radius(bone, c));
            return d * 1000;
        }

        void Edit(Action change, bool review = false)
        {
            Undo.RecordObject(Profile, "Adjust NPC contacts");
            change();
            Region.SettingsReviewed = review;
            EditorUtility.SetDirty(Profile);
            Repaint();
            SceneView.RepaintAll();
        }

        void OnGUI()
        {
            if (!Profile || !definition.SourceAvatar || !definition.IncludeSecondaryMotion || Profile.Regions == null || Profile.Regions.Count == 0)
            {
                EditorGUILayout.HelpBox("Open a definition with an explicit motion profile from Secondary Motion.", MessageType.Info);
                return;
            }
            using (var view = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = view.scrollPosition;
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("Motion profile", Profile, typeof(CharacterSecondaryMotionProfile), false);
                EditorGUILayout.HelpBox("Edits affect every definition sharing this profile. Use a separate NPC profile for independent tuning.", MessageType.Info);
                if (!Root())
                {
                    if (GUILayout.Button("Open source prefab")) OpenSource();
                    return;
                }
                int next = EditorGUILayout.Popup("Region", regionIndex, Profile.Regions.Select(r => r?.Id ?? "(missing)").ToArray());
                if (next != regionIndex) { regionIndex = next; index = 0; Refresh(); Frame(); }
                if (!SphereSet(Region))
                {
                    EditorGUILayout.HelpBox("This editor supports sphere sets. Use the profile Inspector for boxes or capsules.", MessageType.Info);
                    return;
                }
                if (GUILayout.Button("Refresh skin and frame region")) { Refresh(); Frame(); }
                if (error != null) EditorGUILayout.HelpBox(error, MessageType.Warning);
                if (!bone || bone.root != Root()) return;
                var list = Region.Colliders;
                index = Mathf.Clamp(index, 0, list.Count - 1);
                EditorGUI.BeginChangeCheck();
                index = GUILayout.Toolbar(index, Enumerable.Range(1, list.Count).Select(i => i.ToString()).ToArray());
                resize = GUILayout.Toolbar(resize ? 1 : 0, new[] { "Move", "Resize" }) == 1;
                samples = EditorGUILayout.Toggle("Show weighted skin", samples);
                tolerance = EditorGUILayout.Slider("Tolerance (mm)", tolerance, 1, 25);
                if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();

                showCore = EditorGUILayout.Toggle("Show owner collider", showCore);
                if (GUI.changed) SceneView.RepaintAll();
                if (GUILayout.Button(preview ? "Stop spring preview" : "Preview push and release"))
                {
                    if (preview) StopPreview(); else StartPreview();
                }
                if (preview)
                {
                    EditorGUILayout.HelpBox($"Drag the handle and release it. Green circles show the spring estimate, {offset.magnitude * 1000:F1} mm from rest. Uses gravity, drag and both limits. No skin deformation, hand collisions or game simulation.", MessageType.Info);
                    return;
                }
                var c = list[index];
                EditorGUI.BeginChangeCheck();
                Vector3 center = EditorGUILayout.Vector3Field("Bone-local center (mm)", c.Center * 1000f);
                float radius = EditorGUILayout.FloatField("Local radius (mm)", c.Radius * 1000f);
                if (EditorGUI.EndChangeCheck()) Edit(() => { c.Center = center / 1000; c.Radius = Mathf.Max(1, radius) / 1000; });
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Duplicate")) Edit(() =>
                    {
                        list.Add(new CharacterMotionCollider { Center = c.Center, Radius = c.Radius });
                        index = list.Count - 1;
                    });
                    using (new EditorGUI.DisabledScope(list.Count == 1))
                        if (GUILayout.Button("Remove")) Edit(() => { list.RemoveAt(index); index = 0; });
                }
                if (skin != null && skin.Length > 0)
                {
                    int deep = 0, proud = 0;
                    foreach (var point in skin)
                    {
                        float distance = DistanceMm(point);
                        if (distance > tolerance) deep++;
                        if (distance < -tolerance) proud++;
                    }
                    int close = skin.Length - deep - proud;
                    if (deep + proud > 0) EditorGUILayout.HelpBox($"{deep} recessed and {proud} protruding samples beyond tolerance.",
                        close < skin.Length * .8f ? MessageType.Warning : MessageType.Info);
                    EditorGUILayout.LabelField($"Within tolerance   {close} / {skin.Length} vertices ({100f * close / skin.Length:F0}%)", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("Green fits    •    Blue recessed    •    Pink protruding", EditorStyles.wordWrappedLabel);
                    EditorGUILayout.LabelField("Active meshes, including clothing, with at least 50% weight on this bone.", EditorStyles.wordWrappedMiniLabel);
                }
                else EditorGUILayout.HelpBox("No weighted skin samples found.", MessageType.Warning);
                DrawGap();
                ContactActions();
                bool reviewed = EditorGUILayout.Toggle("Settings reviewed", Region.SettingsReviewed);
                if (reviewed != Region.SettingsReviewed) Edit(() => { }, reviewed);
                if (GUILayout.Button("Save profile")) AssetDatabase.SaveAssetIfDirty(Profile);
                EditorGUILayout.HelpBox("Review each changed region, then rebuild the native NPC and its pallet. External generators may replace this profile.", MessageType.Info);
            }
        }

        [SerializeField] int sphereCount = 4;
        [SerializeField] bool showCore = true, outerOnly = true;
        [SerializeField] float minMm = 18, maxMm = 45;
        string toolMessage;

        void ApplyContacts(CharacterMotionRegion target, System.Collections.Generic.List<CharacterMotionCollider> shapes)
        {
            if (NpcContactTools.IsProtected(Profile)) throw new InvalidOperationException("Unlock generated replacements first.");
            Undo.RecordObject(Profile, "Replace NPC sphere contacts");
            target.Colliders = shapes;
            target.SettingsReviewed = false;
            index = 0;
            EditorUtility.SetDirty(Profile);
            SceneView.RepaintAll();
            Repaint();
        }

        void AutoFit()
        {
            var root = Root();
            var other = CharacterContactFitting.MirrorPartner(Profile.Regions, Region);
            if (other == null) throw new InvalidOperationException("Auto Fit needs a left and right pair.");
            var side = Region.Side == CharacterMotionSide.Left ? -root.right : root.right;
            float clearance = (Mathf.Max(Region.HardLimit, other.HardLimit) + margin * .001f) * .5f;
            var points = outerOnly ? skin.Where(p => Vector3.Dot(p - root.position, side) >= clearance).ToArray() : skin;
            var shapes = CharacterContactFitting.FitSurfaceSpheres(bone, points, root.position, side,
                clearance, sphereCount, minMm * .001f, maxMm * .001f);
            ApplyContacts(Region, shapes);
            Frame();
        }

        void CopyAcross()
        {
            var other = CharacterContactFitting.MirrorPartner(Profile.Regions, Region);
            if (!SphereSet(other)) throw new InvalidOperationException("Choose a region with a matching sphere set.");
            var partner = CharacterSecondaryMotionUtility.Resolve(Root(), other.BonePath);
            ApplyContacts(other, NpcContactTools.Mirror(Root(), bone, partner, Region.Colliders));
            toolMessage = "Copied to " + other.Id + ". Review that side before rebuilding.";
        }

        void ContactActions()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Fit and compare", EditorStyles.boldLabel);
            bool locked = NpcContactTools.IsProtected(Profile);
            using (new EditorGUI.DisabledScope(!EditorUtility.IsPersistent(Profile)))
            {
                bool next = EditorGUILayout.Toggle(new GUIContent("Protect profile", "Block automatic replacements, mirroring and preset loads. Direct edits remain available. External generators must honor the ProtectNpcContacts label."), locked);
                if (next != locked) { NpcContactTools.SetProtected(Profile, next); locked = next; }
            }
            sphereCount = EditorGUILayout.IntSlider("Spheres per fit", sphereCount, 1, 8);
            EditorGUILayout.MinMaxSlider($"Radii {minMm:F0}–{maxMm:F0} mm", ref minMm, ref maxMm, 2, 100);
            outerOnly = EditorGUILayout.Toggle("Exclude center gap", outerOnly);
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(locked))
            {
                using (new EditorGUI.DisabledScope(skin == null || skin.Length < 4))
                    if (GUILayout.Button("Auto Fit this side")) TryAction(AutoFit);
                if (GUILayout.Button("Mirror to other side")) TryAction(CopyAcross);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Save preset…")) TryAction(() => {
                    var path = EditorUtility.SaveFilePanel("Save sphere contacts", "", Region.Id + ".json", "json");
                    if (path.Length > 0) System.IO.File.WriteAllText(path, NpcContactTools.Capture(Region));
                });
                using (new EditorGUI.DisabledScope(locked))
                    if (GUILayout.Button("Load preset…")) TryAction(() => {
                        var path = EditorUtility.OpenFilePanel("Load sphere contacts", "", "json");
                        if (path.Length > 0) ApplyContacts(Region, NpcContactTools.Restore(System.IO.File.ReadAllText(path), Region));
                    });
            }
            if (!string.IsNullOrEmpty(toolMessage)) EditorGUILayout.HelpBox(toolMessage, MessageType.Info);
        }

        void TryAction(Action action)
        {
            toolMessage = null;
            try { action(); }
            catch (Exception ex) { toolMessage = ex.Message; }
        }

        void DrawCore()
        {
            var anatomy = definition.AnatomyProfile;
            var animator = Root().GetComponentInChildren<Animator>();
            if (!showCore || !anatomy || !animator || !animator.isHuman) return;
            var core = anatomy.FindRole(Region.OwnerRole);
            var owner = animator.GetBoneTransform(Region.OwnerRole);
            if (core == null || !owner) return;
            using (new Handles.DrawingScope(new Color(1f, .74f, .25f, .65f),
                owner.localToWorldMatrix * Matrix4x4.TRS(core.ColliderCenter, core.ColliderLocalRotation, Vector3.one)))
                NpcAlignmentWindow.DrawWireShape(core);
        }
        bool preview, dragging;
        Vector3 offset, velocity;
        double tick;

        void StopPreview()
        {
            preview = dragging = false;
            offset = velocity = Vector3.zero;
            EditorApplication.update -= StepPreview;
            SceneView.RepaintAll();
        }

        void StartPreview()
        {
            StopPreview();
            if (!(Region.Mass > 0 && Region.SoftLimit >= 0 && Region.HardLimit > Region.SoftLimit
                && Region.LimitSpring >= 0 && Region.LimitDamper >= 0 && Region.Drag >= 0))
            {
                toolMessage = "Check the mass, spring, drag and travel limits before previewing.";
                return;
            }
            preview = true;
            tick = EditorApplication.timeSinceStartup;
            EditorApplication.update += StepPreview;
        }

        void StepPreview()
        {
            if (!preview || !bone || bone.root != Root() || !SphereSet(Region) || !(Region.Mass > 0 && Region.SoftLimit >= 0 && Region.HardLimit > Region.SoftLimit) || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                StopPreview();
                return;
            }
            double now = EditorApplication.timeSinceStartup;
            const float dt = 1f / 360f;
            int steps = Mathf.Min(36, Mathf.FloorToInt((float)(now - tick) / dt));
            if (steps <= 0) return;
            tick = steps == 36 ? now : tick + steps * dt;
            if (!dragging)
                for (int i = 0; i < steps; i++) NpcContactTools.Advance(Region, dt, ref offset, ref velocity);
            Repaint();
            SceneView.RepaintAll();
        }

        void PreviewHandle(SceneView view, Vector3 position)
        {
            if (Event.current.type == EventType.Repaint)
            {
                Handles.color = Color.green;
                foreach (var shape in Region.Colliders)
                {
                    Vector3 p = bone.TransformPoint(shape.Center) + offset;
                    Handles.DrawWireDisc(p, view.camera.transform.forward, Radius(bone, shape));
                    Handles.DrawWireDisc(p, bone.up, Radius(bone, shape));
                    Handles.DrawWireDisc(p, bone.right, Radius(bone, shape));
                }
                Handles.DrawDottedLine(position, position + offset, 3f);
            }
            EditorGUI.BeginChangeCheck();
            Vector3 next = Handles.PositionHandle(position + offset, Quaternion.identity);
            if (EditorGUI.EndChangeCheck())
            {
                dragging = true;
                offset = Vector3.ClampMagnitude(next - position, Region.HardLimit);
                velocity = Vector3.zero;
            }
            if (GUIUtility.hotControl == 0 || Event.current.rawType == EventType.MouseUp) dragging = false;
        }

        void DrawGap()
        {
            try
            {
                var other = CharacterContactFitting.MirrorPartner(Profile.Regions, Region);
                if (!SphereSet(other)) return;
                var partner = CharacterSecondaryMotionUtility.Resolve(Root(), other.BonePath);
                float gap = 1000 * CharacterContactFitting.SphereGap(bone, Region.Colliders, partner, other.Colliders);
                margin = EditorGUILayout.Slider("Extra clearance (mm)", margin, 0, 30);
                float limit = Mathf.Max(Region.HardLimit, other.HardLimit) * 1000 + margin;
                EditorGUILayout.HelpBox($"Pair gap {gap:F1} mm   •   Single-side travel + margin {limit:F1} mm",
                    gap + .01f < limit ? MessageType.Warning : MessageType.Info);
            }
            catch (InvalidOperationException ex) { EditorGUILayout.HelpBox(ex.Message, MessageType.Warning); }
        }

        void SceneGUI(SceneView view)
        {
            if (!bone || bone.root != Root() || !SphereSet(Region) || !definition.IncludeSecondaryMotion) return;
            var oldZ = Handles.zTest;
            try
            {
                Handles.zTest = CompareFunction.Always;
                using (new Handles.DrawingScope(Color.white, Matrix4x4.identity))
                {
                    if (Event.current.type == EventType.Repaint)
                    {
                        DrawCore();
                        foreach (var r in Profile.Regions.Where(SphereSet))
                        {
                            Transform t;
                            try { t = CharacterSecondaryMotionUtility.Resolve(Root(), r.BonePath); }
                            catch (InvalidOperationException) { continue; }
                            for (int i = 0; i < r.Colliders.Count; i++)
                            {
                                var shape = r.Colliders[i];
                                Handles.color = r != Region ? new Color(.3f, .9f, 1, .45f)
                                    : i == index ? new Color(1, .65f, .12f) : Color.white;
                                var pos = t.TransformPoint(shape.Center);
                                float radius = Radius(t, shape);
                                Handles.DrawWireDisc(pos, view.camera.transform.forward, radius);
                                Handles.DrawWireDisc(pos, t.up, radius);
                                Handles.DrawWireDisc(pos, t.right, radius);
                                Handles.DrawWireDisc(pos, t.forward, radius);
                            }
                        }
                        if (!preview && samples && skin != null)
                        {
                            float size = HandleUtility.GetHandleSize(bone.position) * .014f;
                            int stride = Mathf.Max(1, Mathf.CeilToInt(skin.Length / 2000f));
                            for (int i = 0; i < skin.Length; i += stride)
                            {
                                float d = DistanceMm(skin[i]);
                                Handles.color = d > tolerance ? new Color(.2f,.55f,1) : d < -tolerance
                                    ? new Color(1,.17f,.52f) : new Color(.3f,1,.48f);
                                Handles.DotHandleCap(0, skin[i], Quaternion.identity, size, EventType.Repaint);
                            }
                        }
                    }
                    var c = Region.Colliders.ElementAtOrDefault(index);
                    if (c == null) return;
                    Handles.color = Color.white;
                    Vector3 p = bone.TransformPoint(c.Center);
                    if (preview) { PreviewHandle(view, p); return; }
                    float radiusWorld = Radius(bone, c);
                    EditorGUI.BeginChangeCheck();
                    if (resize)
                    {
                        float next = Handles.RadiusHandle(bone.rotation, p, radiusWorld);
                        if (EditorGUI.EndChangeCheck() && radiusWorld > 0)
                            Edit(() => c.Radius = Mathf.Max(.001f, next * c.Radius / radiusWorld));
                    }
                    else
                    {
                        Vector3 next = Handles.PositionHandle(p, bone.rotation);
                        if (EditorGUI.EndChangeCheck()) Edit(() => c.Center = bone.InverseTransformPoint(next));
                    }
                }
            }
            finally { Handles.zTest = oldZ; }
        }
    }
}
