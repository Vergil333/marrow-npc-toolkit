using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Vergil333.MarrowNpcToolkit.Authoring;
using Vergil333.MarrowNpcToolkit.Editor.SecondaryMotion;

namespace Vergil333.MarrowNpcToolkit.Editor.Alignment
{
    /// <summary>Authoring helpers. All shape conversions use world metres, including the reflection plane.</summary>
    public static class NpcContactTools
    {
        const string ProtectionLabel = "ProtectNpcContacts";

        public static bool IsProtected(CharacterSecondaryMotionProfile profile) =>
            profile && EditorUtility.IsPersistent(profile) && AssetDatabase.GetLabels(profile).Contains(ProtectionLabel);

        public static void SetProtected(CharacterSecondaryMotionProfile profile, bool value)
        {
            if (!profile || !EditorUtility.IsPersistent(profile))
                throw new InvalidOperationException("Save the motion profile before protecting it.");
            var labels = AssetDatabase.GetLabels(profile).Where(x => x != ProtectionLabel).ToList();
            if (value) labels.Add(ProtectionLabel);
            AssetDatabase.SetLabels(profile, labels.ToArray());
        }

        static float Scale(Transform bone)
        {
            var s = bone.lossyScale;
            float k = Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
            if (!(k > 0) || Mathf.Abs(s.x * s.y * s.z) < 1e-12f)
                throw new ArgumentException("Cannot reflect through a zero scale.");
            return k;
        }

        public static List<CharacterMotionCollider> Mirror(Transform root, Transform from, Transform to,
            IReadOnlyList<CharacterMotionCollider> shapes)
        {
            if (!root || !from || !to || from == to || shapes == null || shapes.Count == 0)
                throw new ArgumentException("Select two distinct bones and a source sphere set.");
            float ratio = Scale(from) / Scale(to);
            return shapes.Select(c =>
            {
                Validate(c);
                Vector3 p = from.TransformPoint(c.Center);
                p -= 2f * Vector3.Dot(p - root.position, root.right) * root.right;
                return new CharacterMotionCollider { Center = to.InverseTransformPoint(p), Radius = c.Radius * ratio };
            }).ToList();
        }

        static void Validate(CharacterMotionCollider c)
        {
            if (c == null || c.Kind != CharacterMotionColliderKind.Sphere || !(c.Radius > 0)
                || float.IsInfinity(c.Radius) || !(c.Center.sqrMagnitude < float.PositiveInfinity))
                throw new ArgumentException("Only finite spheres with positive radii are supported.");
        }

        // A translational approximation of the two limits. No scene objects or global Physics settings change.
        public static void Advance(CharacterMotionRegion r, float dt, ref Vector3 x, ref Vector3 v)
        {
            if (!(r.Mass > 0 && r.HardLimit > r.SoftLimit && r.SoftLimit >= 0 && dt > 0))
                throw new ArgumentException("Invalid mass, travel or time step.");
            v = (v + Physics.gravity * dt) / (1 + r.Drag * dt);
            float extension = x.magnitude - r.SoftLimit;
            if (extension > 0)
            {
                Vector3 n = x.normalized;
                float speed = Vector3.Dot(v, n);
                float rate = dt / r.Mass;
                float radial = (speed - rate * r.LimitSpring * extension)
                    / (1 + rate * (r.LimitDamper + dt * r.LimitSpring));
                v += (radial - speed) * n;
            }
            x += v * dt;
            if (x.sqrMagnitude > r.HardLimit * r.HardLimit)
            {
                Vector3 n = x.normalized;
                x = n * r.HardLimit;
                v -= Mathf.Max(0, Vector3.Dot(v, n)) * n;
            }
        }

        [Serializable]
        class Preset
        {
            public int version;
            public string path;
            public string region;
            public List<CharacterMotionCollider> contacts;
        }

        public static string Capture(CharacterMotionRegion region)
        {
            if (region.Colliders == null || region.Colliders.Count == 0) throw new ArgumentException("Empty region.");
            region.Colliders.ForEach(Validate);
            return JsonUtility.ToJson(new Preset { version = 1, path = region.BonePath,
                region = region.Id, contacts = region.Colliders }, true);
        }

        public static List<CharacterMotionCollider> Restore(string json, CharacterMotionRegion region)
        {
            var p = JsonUtility.FromJson<Preset>(json);
            if (p == null || p.version != 1 || p.path != region.BonePath || p.region != region.Id
                || p.contacts == null || p.contacts.Count == 0)
                throw new ArgumentException("Choose a contact preset saved for this region and bone.");
            p.contacts.ForEach(Validate);
            return p.contacts;
        }
    }
}
