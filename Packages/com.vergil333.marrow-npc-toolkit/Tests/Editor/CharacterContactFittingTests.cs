using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Vergil333.MarrowNpcToolkit.Authoring;
using Vergil333.MarrowNpcToolkit.Editor.SecondaryMotion;

namespace Vergil333.MarrowNpcToolkit.Tests.Editor
{
    public sealed class CharacterContactFittingTests
    {
        GameObject root;
        Mesh mesh;
        [SetUp] public void SetUp() => root = new GameObject("Character");
        [TearDown] public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(root);
            if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
        }
        Transform Child(string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(root.transform, false);
            return child;
        }

        /// <summary>Three vertices: fully on A, 60/40 A/B, fully on B; both bones bound at the origin.</summary>
        SkinnedMeshRenderer TwoBoneRenderer(Transform a, Transform b)
        {
            mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            mesh.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 0.6f, boneIndex1 = 1, weight1 = 0.4f },
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
            };
            var renderer = Child("Skin").gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh; renderer.bones = new[] { a, b }; renderer.rootBone = a;
            return renderer;
        }

        [Test] public void WeightedSkinPointsFollowThePoseAndTheWeightThreshold()
        {
            Transform a = Child("A"), b = Child("B");
            SkinnedMeshRenderer renderer = TwoBoneRenderer(a, b);
            a.localPosition = new Vector3(0f, 0f, 0.5f);   // posed away from the bind pose
            var points = CharacterContactFitting.WeightedSkinPoints(renderer, a, 0.5f);
            Assert.That(points.Count, Is.EqualTo(2));
            Assert.That(Vector3.Distance(points[0], new Vector3(0f, 0f, 0.5f)), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(points[1], new Vector3(1f, 0f, 0.3f)), Is.LessThan(1e-4f));
            Assert.That(CharacterContactFitting.WeightedSkinPoints(renderer, b, 0.5f).Count, Is.EqualTo(1));
            Assert.That(CharacterContactFitting.WeightedSkinPoints(renderer, b, 0.4f).Count, Is.EqualTo(2));
            Assert.That(CharacterContactFitting.WeightedSkinPoints(renderer, Child("Unbound"), 0.5f), Is.Empty);
        }

        /// <summary>A renderer can carry a 2.5 transform scale. Linear blend skinning puts a vertex
        /// at bone.localToWorld * bindpose * vertex whatever the renderer's own transform is, so the baked world
        /// positions must match that, not the renderer scale applied a second time.</summary>
        [Test] public void BakedWorldVerticesMatchSkinningOnAScaledRotatedRenderer()
        {
            Transform a = Child("A"), b = Child("B");
            SkinnedMeshRenderer renderer = TwoBoneRenderer(a, b);
            renderer.transform.localPosition = new Vector3(0.3f, 0.8f, -0.2f);
            renderer.transform.localRotation = Quaternion.Euler(-90f, 20f, 0f);
            renderer.transform.localScale = Vector3.one * 2.5f;
            Matrix4x4 bind = a.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            mesh.bindposes = new[] { bind, b.worldToLocalMatrix * renderer.transform.localToWorldMatrix };
            a.localPosition = new Vector3(0.1f, 1.2f, 0.4f); a.localRotation = Quaternion.Euler(0f, 35f, 10f);
            Vector3[] world = CharacterContactFitting.BakedWorldVertices(renderer);
            Vector3 expected = a.localToWorldMatrix.MultiplyPoint3x4(bind.MultiplyPoint3x4(mesh.vertices[0]));
            Assert.That(Vector3.Distance(world[0], expected), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(world[2], b.localToWorldMatrix.MultiplyPoint3x4(mesh.bindposes[1].MultiplyPoint3x4(mesh.vertices[2]))), Is.LessThan(1e-4f));
        }

        [Test] public void FittedSphereSitsOnTheSkinCentroidInTheBoneFrame()
        {
            Transform bone = Child("Bone");
            bone.localPosition = new Vector3(0.2f, 1.3f, 0.1f);
            bone.localRotation = Quaternion.Euler(30f, 70f, -10f);
            bone.localScale = Vector3.one * 2f;
            var points = new[] { new Vector3(0.1f, 1.4f, 0.2f), new Vector3(0.3f, 1.4f, 0.2f), new Vector3(0.2f, 1.5f, 0.2f), new Vector3(0.2f, 1.3f, 0.2f) };
            CharacterMotionCollider sphere = CharacterContactFitting.FitSphere(bone, points, 0.5f);
            Assert.That(sphere.Kind, Is.EqualTo(CharacterMotionColliderKind.Sphere));
            Assert.That(Vector3.Distance(bone.TransformPoint(sphere.Center), new Vector3(0.2f, 1.4f, 0.2f)), Is.LessThan(1e-5f));
            Assert.That(sphere.Radius * 2f, Is.EqualTo(0.05f).Within(1e-5f));   // half the 0.1 m RMS spread, in world metres
            Assert.Throws<InvalidOperationException>(() => CharacterContactFitting.FitSphere(bone, new Vector3[0], 0.5f));
            Assert.Throws<InvalidOperationException>(() => CharacterContactFitting.FitSphere(bone, new[] { Vector3.one }, 0.5f));
        }

        [Test] public void SurfaceContactReachesTheOutermostSkinWithoutDriftingSideways()
        {
            Transform bone = Child("Bone");
            bone.localPosition = new Vector3(0.1f, 1.2f, 0f); bone.localRotation = Quaternion.Euler(0f, 40f, 15f); bone.localScale = Vector3.one * 2f;
            // A breast-like cap: the skin bulges 0.08 m forward (+z) of its centroid plane.
            var points = new[] { new Vector3(0.05f, 1.25f, 0.1f), new Vector3(0.15f, 1.25f, 0.1f), new Vector3(0.1f, 1.3f, 0.1f), new Vector3(0.1f, 1.2f, 0.1f), new Vector3(0.1f, 1.25f, 0.18f) };
            CharacterMotionCollider sphere = CharacterContactFitting.FitSphere(bone, points, 0.5f);
            Vector3 before = bone.TransformPoint(sphere.Center); float worldRadius = sphere.Radius * 2f;
            CharacterContactFitting.PlaceOnSurface(bone, sphere, points, new Vector3(0f, 0f, 3f));
            Vector3 after = bone.TransformPoint(sphere.Center);
            Assert.That(after.z + worldRadius, Is.EqualTo(0.18f).Within(1e-5f));   // front of the contact on the front of the skin
            Assert.That(after.x, Is.EqualTo(before.x).Within(1e-5f));
            Assert.That(after.y, Is.EqualTo(before.y).Within(1e-5f));
            Assert.That(sphere.Radius * 2f, Is.EqualTo(worldRadius).Within(1e-6f));
            Assert.Throws<ArgumentException>(() => CharacterContactFitting.PlaceOnSurface(bone, sphere, points, Vector3.zero));
        }

        [Test] public void MirrorPartnersAndTheirGapAreMeasuredInWorldSpace()
        {
            Transform left = Child("L"), right = Child("R");
            left.localPosition = new Vector3(-0.1f, 1.3f, 0f); right.localPosition = new Vector3(0.1f, 1.3f, 0f);
            CharacterMotionRegion Region(string id, CharacterMotionKind kind, CharacterMotionSide side, HumanBodyBones owner) => new CharacterMotionRegion { Id = id, Kind = kind, Side = side, OwnerRole = owner };
            var lb = Region("lb", CharacterMotionKind.Breast, CharacterMotionSide.Left, HumanBodyBones.Chest);
            var rb = Region("rb", CharacterMotionKind.Breast, CharacterMotionSide.Right, HumanBodyBones.Chest);
            var lt = Region("lt", CharacterMotionKind.Butt, CharacterMotionSide.Left, HumanBodyBones.Hips);
            var regions = new[] { lb, rb, lt };
            Assert.That(CharacterContactFitting.MirrorPartner(regions, lb), Is.SameAs(rb));
            Assert.That(CharacterContactFitting.MirrorPartner(regions, lt), Is.Null);
            var sphere = new[] { new CharacterMotionCollider { Kind = CharacterMotionColliderKind.Sphere, Radius = 0.03f } };
            Assert.That(CharacterContactFitting.SphereGap(left, sphere, right, sphere), Is.EqualTo(0.14f).Within(1e-5f));
            sphere[0].Radius = 0.12f;
            Assert.That(CharacterContactFitting.SphereGap(left, sphere, right, sphere), Is.LessThan(0f));
            var a = new CharacterMotionCollider { Kind = CharacterMotionColliderKind.Sphere, Radius = 0.05f };
            var b = new CharacterMotionCollider { Kind = CharacterMotionColliderKind.Sphere, Radius = 0.03f };
            // Centres 0.2 m apart with 0.08 m of radii leave 0.12 m; a 0.16 m gap needs the radii halved.
            Assert.That(CharacterContactFitting.SeparateSpheres(left, a, right, b, 0.16f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(CharacterContactFitting.SphereGap(left, new[] { a }, right, new[] { b }), Is.EqualTo(0.16f).Within(1e-5f));
            Assert.That(a.Radius / b.Radius, Is.EqualTo(0.05f / 0.03f).Within(1e-4f));   // both shrink by the same factor
            Assert.That(CharacterContactFitting.SeparateSpheres(left, a, right, b, 0.16f), Is.EqualTo(1f).Within(1e-4f));
            Assert.Throws<InvalidOperationException>(() => CharacterContactFitting.SeparateSpheres(left, a, right, b, 0.25f));
            var box = new[] { new CharacterMotionCollider { Kind = CharacterMotionColliderKind.Box } };
            Assert.Throws<NotSupportedException>(() => CharacterContactFitting.SphereGap(left, box, right, sphere));
        }

        [Test]
        public void CompoundFit_FollowsTwoLobesAndPreservesWorldGapOnScaledRotatedRig()
        {
            root.transform.SetPositionAndRotation(new Vector3(1,2,-1), Quaternion.Euler(12,40,9));
            root.transform.localScale = Vector3.one * 2;
            var l = Child("L");
            var r = Child("R");
            l.localRotation = Quaternion.Euler(-90, 12, 0);
            Vector3 origin = root.transform.position, axis = root.transform.right;
            Vector3[] Points(float sign) => new[] { -.032f, .032f }.SelectMany(y =>
                new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back, Vector3.up, Vector3.down }
                .Select(p => origin + sign * .085f * axis + root.transform.rotation * (Vector3.up * y + p * .024f))).ToArray();
            var points = Points(-1);
            var left = CharacterContactFitting.FitSurfaceSpheres(l, points, origin, -axis, .035f, 2, .02f, .03f);
            var right = CharacterContactFitting.FitSurfaceSpheres(r, Points(1), origin, axis, .035f, 2, .02f, .03f);
            Assert.That(left.Count, Is.EqualTo(2));
            Assert.That(CharacterContactFitting.SphereGap(l, left, r, right), Is.GreaterThanOrEqualTo(.07f - 1e-5f));
            float Error(int count)
            {
                var fit = CharacterContactFitting.FitSurfaceSpheres(l, points, origin, -axis, .035f, count, .02f, .03f);
                return points.Average(p => Mathf.Abs(fit.Min(c => Vector3.Distance(l.TransformPoint(c.Center), p) - 2 * c.Radius)));
            }
            Assert.That(Error(2), Is.LessThan(Error(1) * .5f));
        }

        [Test]
        public void CompoundFit_RejectsDegenerateOrWrongSideInputs()
        {
            var points = Enumerable.Repeat(Vector3.right, 10).ToArray();
            void Fit(int n) => CharacterContactFitting.FitSurfaceSpheres(root.transform, points, Vector3.zero,
                Vector3.right, .035f, n, .02f, .04f);
            Assert.Throws<ArgumentException>(() => Fit(1));
            points[0] += Vector3.forward;
            Assert.Throws<ArgumentException>(() => Fit(0));
            for (int i = 0; i < points.Length; i++) points[i] *= -1;
            Assert.Throws<ArgumentException>(() => Fit(2));
        }
    }
}
