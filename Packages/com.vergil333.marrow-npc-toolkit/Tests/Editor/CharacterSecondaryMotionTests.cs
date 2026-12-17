using System;
using NUnit.Framework;
using UnityEngine;
using Vergil333.MarrowNpcToolkit.Authoring;
using Vergil333.MarrowNpcToolkit.Editor.SecondaryMotion;
using Vergil333.MarrowNpcToolkit.Editor.Compatibility;

namespace Vergil333.MarrowNpcToolkit.Tests.Editor
{
    public sealed class CharacterSecondaryMotionTests
    {
        GameObject root;
        CharacterSecondaryMotionProfile profile;
        Mesh mesh;
        [SetUp] public void SetUp()
        {
            root = new GameObject("Character");
            profile = ScriptableObject.CreateInstance<CharacterSecondaryMotionProfile>();
        }
        [TearDown] public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(profile);
            if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
        }
        Transform Child(string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(root.transform, false);
            return child;
        }
        void WeightedRenderer(Transform bone)
        {
            mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = new[] { Weight(), Weight(), Weight() };
            var renderer = Child("Skin").gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { bone };
            renderer.rootBone = bone;
        }
        static BoneWeight Weight() => new BoneWeight { boneIndex0 = 0, weight0 = 1f };
        CharacterMotionRegion Region()
        {
            Transform bone = Child("AuthoredDeformBone");
            WeightedRenderer(bone);
            var region = new CharacterMotionRegion { Id = "left-butt", Kind = CharacterMotionKind.Butt, Side = CharacterMotionSide.Left, BonePath = "AuthoredDeformBone", OwnerRole = HumanBodyBones.Hips, SettingsReviewed = true };
            region.Colliders.Add(new CharacterMotionCollider());
            profile.Regions.Add(region);
            return region;
        }
        [Test] public void HairVertexColorsMapThroughRotatedTranslatedSkinRootAndCleanUp()
        {
            var bone = Child("HairRoot");
            bone.localPosition = new Vector3(0f, 1.1f, 0.02f);
            bone.localRotation = Quaternion.Euler(65f, 20f, 0f);
            WeightedRenderer(bone);
            mesh.colors = new[] { Color.black, Color.white, new Color(0.5f, 0f, 0f) };
            var renderer = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var paint = CharacterSecondaryMotionUtility.PaintHairFromVertexColors(root, renderer, 0.035f);
            Assert.That(paint.ParticleCount, Is.EqualTo(3));
            Assert.That(paint.PinnedCount, Is.EqualTo(1));
            Assert.That(paint.MaximumPositionError, Is.LessThan(0.0001f));
            Array.Sort(paint.MaxDistances);
            Assert.That(paint.MaxDistances[0], Is.Zero);
            Assert.That(paint.MaxDistances[1], Is.EqualTo(0.0175f).Within(0.00001f));
            Assert.That(paint.MaxDistances[2], Is.EqualTo(0.035f).Within(0.00001f));
            Assert.That(renderer.GetComponent<Cloth>(), Is.Null);
            mesh.colors = new Color[0];
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.PaintHairFromVertexColors(root, renderer, 0.035f));
            Assert.That(renderer.GetComponent<Cloth>(), Is.Null);
        }

        [Test] public void DuplicateSiblingPathIsRejected()
        {
            Child("Bone"); Child("Bone");
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.Resolve(root.transform, "Bone"));
        }
        [Test] public void UnweightedDeformationBoneIsRejected()
        {
            CharacterMotionRegion region = Region();
            Child("Unweighted"); region.BonePath = "Unweighted";
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.Validate(profile, root));
        }
        [Test] public void ModelSpecificReviewAndBoundedLimitsAreRequired()
        {
            CharacterMotionRegion region = Region();
            CharacterSecondaryMotionUtility.Validate(profile, root);
            region.SettingsReviewed = false;
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.Validate(profile, root));
            region.SettingsReviewed = true; region.SoftLimit = region.HardLimit;
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.Validate(profile, root));
        }
        [Test] public void DualLimitJointsKeepIndependentSoftAndHardConstraints()
        {
            CharacterMotionRegion region = Region();
            var owner = Child("Owner").gameObject.AddComponent<Rigidbody>();
            var moving = Child("Moving").gameObject.AddComponent<Rigidbody>();
            ConfigurableJoint[] joints = CharacterSecondaryMotionUtility.ConfigureJoints(region, moving, owner);
            Assert.That(joints.Length, Is.EqualTo(2));
            Assert.That(joints[0].linearLimitSpring.spring, Is.EqualTo(region.LimitSpring));
            Assert.That(joints[1].linearLimitSpring.spring, Is.Zero);
            Assert.That(joints[0].linearLimit.limit, Is.EqualTo(region.SoftLimit));
            Assert.That(joints[1].linearLimit.limit, Is.EqualTo(region.HardLimit));
            Assert.That(joints[0].xDrive.positionSpring, Is.Zero);
            Assert.That(joints[0].angularXMotion, Is.EqualTo(ConfigurableJointMotion.Locked));
            Assert.That(joints[1].connectedBody, Is.EqualTo(owner));
        }
        [Test] public void ContactCentreAnchorPutsTheLimitsOnTheFleshNotTheBonePivot()
        {
            CharacterMotionRegion region = Region();
            region.Colliders[0].Center = new Vector3(0f, 0.2f, 0.01f);   // skin 20 cm along the bone
            var owner = Child("Owner").gameObject.AddComponent<Rigidbody>();
            owner.transform.localPosition = new Vector3(0f, 1.3f, 0f);
            var moving = Child("Moving").gameObject.AddComponent<Rigidbody>();
            moving.transform.localPosition = new Vector3(0.1f, 1.35f, 0.05f);
            moving.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Assert.That(CharacterSecondaryMotionUtility.ConfigureJoints(region, moving, owner)[1].anchor, Is.EqualTo(Vector3.zero));   // default keeps the pivot
            foreach (var j in moving.GetComponents<ConfigurableJoint>()) UnityEngine.Object.DestroyImmediate(j);
            region.JointAnchor = CharacterMotionJointAnchor.ContactCentre;
            ConfigurableJoint[] joints = CharacterSecondaryMotionUtility.ConfigureJoints(region, moving, owner);
            foreach (ConfigurableJoint joint in joints)
            {
                Assert.That(Vector3.Distance(joint.anchor, region.Colliders[0].Center), Is.LessThan(1e-6f));
                // At rest both ends of the joint are the same world point, so the limits start centred.
                Assert.That(Vector3.Distance(moving.transform.TransformPoint(joint.anchor), owner.transform.TransformPoint(joint.connectedAnchor)), Is.LessThan(1e-5f));
            }
            region.Colliders.Clear();
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.JointAnchor(region));
        }
        [Test] public void LocalGripsRequireTheirOwnNativeCapability()
        {
            CharacterMotionRegion region = Region();
            var definition = ScriptableObject.CreateInstance<NpcDefinition>();
            try
            {
                definition.IncludeSecondaryMotion = true;
                definition.SecondaryMotionProfile = profile;
                Assert.That(NpcCompatibilityRequirements.ForDefinition(definition) & NpcCompatibilityCapabilities.SecondaryMotionGrips, Is.EqualTo(NpcCompatibilityCapabilities.None));
                region.LocalGrip = true;
                Assert.That(NpcCompatibilityRequirements.ForDefinition(definition) & NpcCompatibilityCapabilities.SecondaryMotionGrips, Is.EqualTo(NpcCompatibilityCapabilities.SecondaryMotionGrips));
                definition.IncludeSecondaryMotion = false;
                Assert.That(NpcCompatibilityRequirements.ForDefinition(definition) & NpcCompatibilityCapabilities.SecondaryMotionGrips, Is.EqualTo(NpcCompatibilityCapabilities.None));
            }
            finally { UnityEngine.Object.DestroyImmediate(definition); }
        }
        [Test] public void TuningChangesAuthoringIdentity()
        {
            CharacterMotionRegion region = Region();
            string before = CharacterSecondaryMotionUtility.Fingerprint(profile);
            region.LimitDamper += 1f;
            Assert.That(CharacterSecondaryMotionUtility.Fingerprint(profile), Is.Not.EqualTo(before));
        }
        [Test] public void HairTopologyMismatchRollsBackNewCloth()
        {
            CharacterMotionRegion region = Region();
            var renderer = root.transform.Find("Skin").GetComponent<SkinnedMeshRenderer>();
            profile.Hair.Add(new CharacterHairMotion { RendererPath = "Skin", ExpectedMesh = renderer.sharedMesh, ExpectedMeshFingerprint = CharacterSecondaryMotionUtility.MeshFingerprint(renderer.sharedMesh), MaxDistances = new[] { 0f, 0.01f } });
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.ConfigureHair(profile, root));
            Assert.That(renderer.GetComponent<Cloth>(), Is.Null);
        }
        [Test] public void SameMeshObjectWithReorderedVerticesInvalidatesPaint()
        {
            Region();
            var renderer = root.transform.Find("Skin").GetComponent<SkinnedMeshRenderer>();
            profile.Hair.Add(new CharacterHairMotion { RendererPath = "Skin", ExpectedMesh = mesh, ExpectedMeshFingerprint = CharacterSecondaryMotionUtility.MeshFingerprint(mesh), MaxDistances = new[] { 0f, 0.01f, 0.01f } });
            CharacterSecondaryMotionUtility.Validate(profile, root);
            mesh.vertices = new[] { Vector3.right, Vector3.zero, Vector3.up };
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.Validate(profile, root));
        }
        [Test] public void ExistingHairSimulationIsPreservedOnFailure()
        {
            Region();
            var renderer = root.transform.Find("Skin").GetComponent<SkinnedMeshRenderer>();
            Cloth existing = renderer.gameObject.AddComponent<Cloth>();
            profile.Hair.Add(new CharacterHairMotion { RendererPath = "Skin", ExpectedMesh = renderer.sharedMesh, ExpectedMeshFingerprint = CharacterSecondaryMotionUtility.MeshFingerprint(renderer.sharedMesh), MaxDistances = new[] { 0f, 0.01f, 0.01f } });
            Assert.Throws<InvalidOperationException>(() => CharacterSecondaryMotionUtility.ConfigureHair(profile, root));
            Assert.That(renderer.GetComponent<Cloth>(), Is.SameAs(existing));
        }
    }
}
