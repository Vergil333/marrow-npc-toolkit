using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Vergil333.MarrowNpcToolkit.Authoring;
using Vergil333.MarrowNpcToolkit.Editor.Alignment;
using Object = UnityEngine.Object;

namespace Vergil333.MarrowNpcToolkit.Tests.Editor
{
    public sealed class NpcContactToolsTests
    {
        [Test] public void ReflectsWorldSpheresAcrossRotatedRootWithUnequalBoneScale()
        {
            var root = new GameObject("Root").transform;
            try
            {
                root.SetPositionAndRotation(new Vector3(3, 5, 7), Quaternion.Euler(12, 41, -21));
                var a = new GameObject("Left").transform;
                var b = new GameObject("Right").transform;
                a.SetParent(root, false);
                b.SetParent(root, false);
                a.localScale = Vector3.one * 2;
                b.localRotation = Quaternion.Euler(-22, 8, 53);
                b.localPosition = Vector3.right * .1f;
                var source = new CharacterMotionCollider { Center = new Vector3(-.06f, .02f, .03f), Radius = .01f };
                var mirrored = NpcContactTools.Mirror(root, a, b, new[] { source });
                Assert.Less(Vector3.Distance(b.TransformPoint(mirrored[0].Center),
                    root.TransformPoint(new Vector3(.12f, .04f, .06f))), .00001f);
                Assert.AreEqual(.02f, mirrored[0].Radius, 1e-6f);
                Assert.AreEqual(.01f, source.Radius);
                var back = NpcContactTools.Mirror(root, b, a, mirrored);
                Assert.Less(Vector3.Distance(source.Center, back[0].Center), 1e-5f);
            }
            finally { Object.DestroyImmediate(root.gameObject); }
        }

        [Test] public void PresetIsIndependentAndRejectsMismatchedBonesAndInvalidShapes()
        {
            var region = new CharacterMotionRegion { Id = "Left", BonePath = "A/B" };
            region.Colliders.Add(new CharacterMotionCollider { Radius = .04f });
            string json = NpcContactTools.Capture(region);
            region.Colliders[0].Radius = .01f;
            Assert.AreEqual(.04f, NpcContactTools.Restore(json, region)[0].Radius);
            region.BonePath = "A/C";
            Assert.Throws<ArgumentException>(() => NpcContactTools.Restore(json, region));
            region.Colliders[0].Radius = float.NaN;
            Assert.Throws<ArgumentException>(() => NpcContactTools.Capture(region));
        }

        [Test] public void SpringBoundsDisplacementAndSettlesAfterRelease()
        {
            var r = new CharacterMotionRegion { Mass = .6f, Drag = 7, LimitSpring = 1300, LimitDamper = 100, HardLimit = .06f };
            var position = Vector3.right * .08f;
            var speed = Vector3.right * .3f;
            for (int i = 0; i < 720; i++)
            {
                NpcContactTools.Advance(r, 1f / 360, ref position, ref speed);
                Assert.LessOrEqual(position.magnitude, .06001f);
            }
            Assert.Less(position.magnitude, .025f);
            Assert.Less(speed.magnitude, .005f);
        }

        [Test] public void ProtectionPreservesOtherAssetLabels()
        {
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/ContactProtectionTest.asset");
            var profile = ScriptableObject.CreateInstance<CharacterSecondaryMotionProfile>();
            try
            {
                AssetDatabase.CreateAsset(profile, path);
                AssetDatabase.SetLabels(profile, new[] { "OtherLabel" });
                NpcContactTools.SetProtected(profile, true);
                Assert.IsTrue(NpcContactTools.IsProtected(profile));
                NpcContactTools.SetProtected(profile, false);
                CollectionAssert.AreEquivalent(new[] { "OtherLabel" }, AssetDatabase.GetLabels(profile));
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }
    }
}
