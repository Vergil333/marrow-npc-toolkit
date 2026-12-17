using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Vergil333.MarrowNpcToolkit.Authoring;

namespace Vergil333.MarrowNpcToolkit.Editor.SecondaryMotion
{
    /// <summary>SDK-neutral native Unity components. No custom runtime behaviour is generated.</summary>
    public static class CharacterSecondaryMotionUtility
    {
        public static Transform Resolve(Transform root, string path)
        {
            if (root == null || string.IsNullOrWhiteSpace(path) || path.StartsWith("/") || path.Split('/').Any(p => p == ".." || p == "." || p.Length == 0))
                throw new InvalidOperationException("An exact, non-empty source-relative path is required: " + path);
            Transform cursor = root;
            foreach (string segment in path.Split('/'))
            {
                Transform[] matches = Enumerable.Range(0, cursor.childCount).Select(i => cursor.GetChild(i)).Where(t => string.Equals(t.name, segment, StringComparison.Ordinal)).ToArray();
                if (matches.Length != 1) throw new InvalidOperationException("Source path is missing or ambiguous: " + path + " at " + segment);
                cursor = matches[0];
            }
            return cursor;
        }

        public static void Validate(CharacterSecondaryMotionProfile profile, GameObject root)
        {
            if (profile == null || root == null) throw new ArgumentNullException("Secondary motion profile/root");
            if (profile.Regions == null || profile.Hair == null) throw new InvalidOperationException("Profile lists must not be null.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var bones = new HashSet<Transform>();
            var pairs = new HashSet<string>(StringComparer.Ordinal);
            foreach (CharacterMotionRegion region in profile.Regions)
            {
                if (region == null || string.IsNullOrWhiteSpace(region.Id) || !ids.Add(region.Id)) throw new InvalidOperationException("Every region needs a unique non-empty Id.");
                if (!Enum.IsDefined(typeof(CharacterMotionKind), region.Kind) || !Enum.IsDefined(typeof(CharacterMotionSide), region.Side) || !Enum.IsDefined(typeof(HumanBodyBones), region.OwnerRole) || region.OwnerRole == HumanBodyBones.LastBone)
                    throw new InvalidOperationException(region.Id + ": invalid role, kind or side.");
                if (region.Kind != CharacterMotionKind.Other && (region.Side == CharacterMotionSide.None || !pairs.Add(region.Kind + ":" + region.Side))) throw new InvalidOperationException(region.Id + ": breast/butt regions need a distinct Left or Right side.");
                Transform bone = Resolve(root.transform, region.BonePath);
                if (!bones.Add(bone)) throw new InvalidOperationException(region.Id + ": duplicate deformation bone.");
                if (!HasWeightedVertices(root, bone)) throw new InvalidOperationException(region.Id + ": bone has no positive skin weights; author model weights before adding physics.");
                if (!region.SettingsReviewed) throw new InvalidOperationException(region.Id + ": explicitly review model-specific motion settings first.");
                if (!Positive(region.Mass) || !Nonnegative(region.Drag) || !Nonnegative(region.AngularDrag) || !Nonnegative(region.SoftLimit) || !Positive(region.HardLimit) || region.SoftLimit >= region.HardLimit || !Positive(region.LimitSpring) || !Nonnegative(region.LimitDamper)) throw new InvalidOperationException(region.Id + ": invalid mass, damping or soft/hard limit settings.");
                if (region.Colliders == null || region.Colliders.Count == 0) throw new InvalidOperationException(region.Id + ": author at least one contact collider.");
                if (!Enum.IsDefined(typeof(CharacterMotionJointAnchor), region.JointAnchor)) throw new InvalidOperationException(region.Id + ": invalid joint anchor.");
                foreach (CharacterMotionCollider c in region.Colliders) ValidateCollider(c, region.Id);
            }
            var hairPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (CharacterHairMotion hair in profile.Hair)
            {
                if (hair == null || !hairPaths.Add(hair.RendererPath ?? "")) throw new InvalidOperationException("Duplicate/null hair binding.");
                SkinnedMeshRenderer renderer = Resolve(root.transform, hair.RendererPath).GetComponent<SkinnedMeshRenderer>();
                if (renderer == null || renderer.sharedMesh == null || hair.ExpectedMesh != renderer.sharedMesh) throw new InvalidOperationException(hair.RendererPath + ": expected hair mesh identity does not match.");
                if (string.IsNullOrWhiteSpace(hair.ExpectedMeshFingerprint) || hair.ExpectedMeshFingerprint != MeshFingerprint(renderer.sharedMesh)) throw new InvalidOperationException(hair.RendererPath + ": hair mesh content/order changed since painting; review and repaint constraints.");
                if (hair.MaxDistances == null || hair.MaxDistances.Length == 0 || hair.MaxDistances.Any(v => !Nonnegative(v)) || !hair.MaxDistances.Any(v => v == 0f) || !hair.MaxDistances.Any(v => v > 0f)) throw new InvalidOperationException(hair.RendererPath + ": paint finite movement limits, including pinned and movable vertices.");
                if (!Unit(hair.Damping) || !Unit(hair.WorldVelocityScale) || !Unit(hair.WorldAccelerationScale) || !Unit(hair.StretchingStiffness) || !Unit(hair.BendingStiffness) || !Positive(hair.SolverFrequency) || !Finite(hair.ExternalAcceleration)) throw new InvalidOperationException(hair.RendererPath + ": invalid cloth settings.");
                if (hair.CapsuleColliderPaths == null || hair.CapsuleColliderPaths.Distinct().Count() != hair.CapsuleColliderPaths.Length) throw new InvalidOperationException("Duplicate/null cloth collider paths.");
                foreach (string path in hair.CapsuleColliderPaths) if (Resolve(root.transform, path).GetComponents<CapsuleCollider>().Length != 1) throw new InvalidOperationException(path + ": cloth needs exactly one explicit CapsuleCollider.");
            }
        }

        public static bool HasWeightedVertices(GameObject root, Transform bone)
        {
            foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer.sharedMesh == null) continue;
                var indices = new HashSet<int>(Enumerable.Range(0, renderer.bones.Length).Where(i => renderer.bones[i] == bone));
                if (indices.Count == 0) continue;
                var weights = renderer.sharedMesh.GetAllBoneWeights();
                try { for (int i = 0; i < weights.Length; i++) if (indices.Contains(weights[i].boneIndex) && weights[i].weight > 0f) return true; }
                finally { if (weights.IsCreated) weights.Dispose(); }
            }
            return false;
        }

        public static Collider[] ConfigureColliders(CharacterMotionRegion region, GameObject target)
        {
            if (target.GetComponents<Collider>().Length != 0) throw new InvalidOperationException("Secondary contact target already has colliders: " + target.name);
            if (region == null || region.Colliders == null || region.Colliders.Count == 0) throw new InvalidOperationException("An authored contact region is required.");
            foreach (CharacterMotionCollider candidate in region.Colliders) ValidateCollider(candidate, region.Id);
            var result = new List<Collider>();
            foreach (CharacterMotionCollider c in region.Colliders)
            {
                ValidateCollider(c, region.Id);
                Collider created;
                if (c.Kind == CharacterMotionColliderKind.Sphere) { var s = target.AddComponent<SphereCollider>(); s.center = c.Center; s.radius = c.Radius; created = s; }
                else if (c.Kind == CharacterMotionColliderKind.Capsule) { var s = target.AddComponent<CapsuleCollider>(); s.center = c.Center; s.radius = c.Radius; s.height = c.Height; s.direction = c.Direction; created = s; }
                else { var s = target.AddComponent<BoxCollider>(); s.center = c.Center; s.size = c.Size; created = s; }
                created.isTrigger = false;
                created.enabled = true;
                result.Add(created);
            }
            return result.ToArray();
        }

        /// <summary>The joints' anchor in the secondary body's frame (the region bone's frame): its origin, or the
        /// mean centre of the region's contacts for <see cref="CharacterMotionJointAnchor.ContactCentre"/>.</summary>
        public static Vector3 JointAnchor(CharacterMotionRegion region)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            switch (region.JointAnchor)
            {
                case CharacterMotionJointAnchor.BodyOrigin: return Vector3.zero;
                case CharacterMotionJointAnchor.ContactCentre:
                    if (region.Colliders == null || region.Colliders.Count == 0) throw new InvalidOperationException(region.Id + ": a contact-centre joint anchor needs contacts.");
                    Vector3 sum = Vector3.zero;
                    foreach (CharacterMotionCollider c in region.Colliders) sum += c.Center;
                    return sum / region.Colliders.Count;
                default: throw new InvalidOperationException(region.Id + ": unknown joint anchor " + region.JointAnchor);
            }
        }

        public static ConfigurableJoint[] ConfigureJoints(CharacterMotionRegion region, Rigidbody movingBody, Rigidbody owner)
        {
            if (movingBody == null || owner == null || movingBody == owner || movingBody.GetComponents<Joint>().Length != 0) throw new InvalidOperationException("Secondary joint target must be fresh and have a distinct owner.");
            movingBody.mass = region.Mass; movingBody.drag = region.Drag; movingBody.angularDrag = region.AngularDrag;
            movingBody.useGravity = true; movingBody.isKinematic = false; movingBody.detectCollisions = true;
            movingBody.interpolation = RigidbodyInterpolation.Interpolate;
            Vector3 anchor = JointAnchor(region);
            var result = new ConfigurableJoint[2];
            for (int i = 0; i < 2; i++)
            {
                var joint = movingBody.gameObject.AddComponent<ConfigurableJoint>();
                joint.connectedBody = owner;
                joint.autoConfigureConnectedAnchor = false;
                joint.anchor = anchor;
                joint.connectedAnchor = owner.transform.InverseTransformPoint(movingBody.transform.TransformPoint(anchor));
                joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Limited;
                joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Locked;
                joint.linearLimit = new SoftJointLimit { limit = i == 0 ? region.SoftLimit : region.HardLimit };
                joint.linearLimitSpring = new SoftJointLimitSpring { spring = i == 0 ? region.LimitSpring : 0f, damper = i == 0 ? region.LimitDamper : 0f };
                joint.xDrive = joint.yDrive = joint.zDrive = new JointDrive();
                joint.projectionMode = JointProjectionMode.None;
                joint.enableCollision = false;
                result[i] = joint;
            }
            return result;
        }

        public sealed class VertexColorClothPaint
        {
            public float[] MaxDistances;
            public int RenderVertices;
            public int ParticleCount;
            public int PinnedCount;
            public float MaximumPositionError;
            public string ParticleFrame;
        }

        /// <summary>Map imported red-channel paint to actual welded Cloth particles.
        /// Cloth vertices can use a skin root's frame instead of the mesh frame.
        /// The temporary native component is always removed and existing Cloth is rejected.
        /// </summary>
        public static VertexColorClothPaint PaintHairFromVertexColors(
            GameObject root, SkinnedMeshRenderer renderer, float maximumDistance)
        {
            if (!root || !renderer || !renderer.sharedMesh || !renderer.transform.IsChildOf(root.transform))
                throw new ArgumentException("Select a skinned renderer within the source root.");
            if (!Positive(maximumDistance) || maximumDistance > 0.2f)
                throw new ArgumentException("Review a positive hair reach no greater than 0.2 metres.");
            if (renderer.GetComponent<Cloth>())
                throw new InvalidOperationException("Existing Cloth must be preserved; paint on a disposable source clone.");
            var mesh = renderer.sharedMesh;
            var colors = mesh.colors;
            if (colors.Length != mesh.vertexCount || colors.Any(c => !Nonnegative(c.r) || c.r > 1f))
                throw new InvalidOperationException("Import one finite red-channel paint value in [0,1] per render vertex.");
            // This direct geometric correspondence is for small, reviewed moving sections.
            if (mesh.vertexCount > 20000)
                throw new InvalidOperationException("Reduce the moving hair section below 20000 render vertices before mapping Cloth paint.");
            Vector3[] positions = CharacterContactFitting.BakedWorldVertices(renderer);
            Func<Vector3, KeyValuePair<int, float>> closest = point =>
            {
                int index = -1; float error = float.PositiveInfinity;
                for (int j = 0; j < positions.Length; j++)
                {
                    float distance = (positions[j] - point).sqrMagnitude;
                    if (distance < error) { error = distance; index = j; }
                }
                return new KeyValuePair<int, float>(index, error);
            };
            Cloth cloth = null;
            try
            {
                cloth = renderer.gameObject.AddComponent<Cloth>();
                var particles = cloth.vertices;
                if (particles.Length == 0 || particles.Length != cloth.coefficients.Length)
                    throw new InvalidOperationException("Native Cloth did not expose its actual simulation particles.");
                var frames = root.GetComponentsInChildren<Transform>(true)
                    .Select(t => new KeyValuePair<string, Matrix4x4>(UnityEditor.AnimationUtility.CalculateTransformPath(t, root.transform), t.localToWorldMatrix)).ToList();
                frames.Add(new KeyValuePair<string, Matrix4x4>("World", Matrix4x4.identity));
                var frame = frames.OrderBy(f => particles.Take(32).Sum(v => (double)closest(f.Value.MultiplyPoint3x4(v)).Value)).First();
                var distances = new float[particles.Length]; float maxError = 0f;
                for (int i = 0; i < particles.Length; i++)
                {
                    Vector3 point = frame.Value.MultiplyPoint3x4(particles[i]);
                    var match = closest(point);
                    maxError = Mathf.Max(maxError, Mathf.Sqrt(match.Value));
                    float paint = colors[match.Key].r;
                    // Welded vertices must agree on whether the simulation particle is pinned.
                    for (int j = 0; j < positions.Length; j++)
                        if ((positions[j] - positions[match.Key]).sqrMagnitude < 1e-12f && Mathf.Abs(colors[j].r - paint) > 0.001f)
                            throw new InvalidOperationException("Welded render vertices disagree on Cloth paint; review the source seam.");
                    distances[i] = paint * maximumDistance;
                }
                if (maxError > 0.0001f)
                    throw new InvalidOperationException("Cannot resolve Cloth particle frame against the skinned source geometry.");
                if (!distances.Any(d => d == 0f) || !distances.Any(d => d > 0f))
                    throw new InvalidOperationException("Paint both pinned roots and a movable region.");
                return new VertexColorClothPaint { MaxDistances = distances, RenderVertices = mesh.vertexCount,
                    ParticleCount = particles.Length, PinnedCount = distances.Count(d => d == 0f),
                    MaximumPositionError = maxError, ParticleFrame = frame.Key };
            }
            finally { if (cloth) UnityEngine.Object.DestroyImmediate(cloth); }
        }

        public static void ConfigureHair(CharacterSecondaryMotionProfile profile, GameObject root)
        {
            Validate(profile, root);
            var created = new List<Cloth>();
            try
            {
                foreach (CharacterHairMotion hair in profile.Hair)
                {
                    Transform target = Resolve(root.transform, hair.RendererPath);
                    if (target.GetComponent<Cloth>() != null) throw new InvalidOperationException(hair.RendererPath + ": existing Cloth must be preserved or explicitly removed by its author before regeneration.");
                    Cloth cloth = target.gameObject.AddComponent<Cloth>();
                    created.Add(cloth);
                    ClothSkinningCoefficient[] coefficients = cloth.coefficients;
                    if (coefficients.Length != hair.MaxDistances.Length) throw new InvalidOperationException(hair.RendererPath + ": painted coefficient count " + hair.MaxDistances.Length + " differs from actual Cloth simulation vertices " + coefficients.Length + ".");
                    for (int i = 0; i < coefficients.Length; i++) { coefficients[i].maxDistance = hair.MaxDistances[i]; coefficients[i].collisionSphereDistance = float.MaxValue; }
                    cloth.coefficients = coefficients;
                    cloth.capsuleColliders = hair.CapsuleColliderPaths.Select(p => Resolve(root.transform, p).GetComponent<CapsuleCollider>()).ToArray();
                    cloth.sphereColliders = Array.Empty<ClothSphereColliderPair>();
                    cloth.damping = hair.Damping; cloth.worldVelocityScale = hair.WorldVelocityScale; cloth.worldAccelerationScale = hair.WorldAccelerationScale;
                    cloth.stretchingStiffness = hair.StretchingStiffness; cloth.bendingStiffness = hair.BendingStiffness;
                    cloth.externalAcceleration = hair.ExternalAcceleration; cloth.clothSolverFrequency = hair.SolverFrequency;
                    cloth.useTethers = true; cloth.useGravity = true; cloth.enableContinuousCollision = true; cloth.useVirtualParticles = 1f;
                    cloth.selfCollisionDistance = 0f;
                    EditorUtility.SetDirty(cloth);
                }
            }
            catch { foreach (Cloth cloth in created) UnityEngine.Object.DestroyImmediate(cloth); throw; }
        }

        public static string Fingerprint(CharacterSecondaryMotionProfile profile)
        {
            if (profile == null) return "<legacy-secondary-motion>";
            // Unity object instance IDs are process-local; authoring identity is not.
            CharacterSecondaryMotionProfile copy = UnityEngine.Object.Instantiate(profile);
            try
            {
                var identities = new StringBuilder();
                foreach (var hair in copy.Hair ?? new List<CharacterHairMotion>())
                {
                    if (hair == null) continue;
                    if (hair.ExpectedMesh != null)
                    {
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(hair.ExpectedMesh, out string guid, out long fileId);
                        identities.Append(guid).Append(':').Append(fileId).Append(':');
                        try { identities.Append(MeshFingerprint(hair.ExpectedMesh)); }
                        catch (Exception error) { identities.Append("<unreadable-mesh:").Append(error.GetType().Name).Append('>'); }
                        identities.Append('|');
                        hair.ExpectedMesh = null;
                    }
                }
                return Hash128.Compute(JsonUtility.ToJson(copy) + "|" + identities).ToString();
            }
            finally { UnityEngine.Object.DestroyImmediate(copy); }
        }

        public static string MeshFingerprint(Mesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            var value = new StringBuilder("cloth-mesh-v1|");
            foreach (Vector3 vertex in mesh.vertices) { AppendFloat(value, vertex.x); AppendFloat(value, vertex.y); AppendFloat(value, vertex.z); }
            value.Append("submeshes:").Append(mesh.subMeshCount).Append('|');
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                value.Append((int)mesh.GetTopology(i)).Append(':');
                foreach (int index in mesh.GetIndices(i)) value.Append(index).Append(',');
                value.Append('|');
            }
            foreach (Matrix4x4 matrix in mesh.bindposes)
                for (int row = 0; row < 4; row++) for (int column = 0; column < 4; column++) AppendFloat(value, matrix[row, column]);
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            try
            {
                foreach (byte count in counts) value.Append(count).Append(',');
                value.Append('|');
                foreach (BoneWeight1 weight in weights) { value.Append(weight.boneIndex).Append(':'); AppendFloat(value, weight.weight); }
            }
            finally { if (counts.IsCreated) counts.Dispose(); if (weights.IsCreated) weights.Dispose(); }
            return Hash128.Compute(value.ToString()).ToString();
        }

        static void AppendFloat(StringBuilder target, float value) => target.Append(value.ToString("R", CultureInfo.InvariantCulture)).Append(',');

        static void ValidateCollider(CharacterMotionCollider c, string id)
        {
            if (c == null || !Enum.IsDefined(typeof(CharacterMotionColliderKind), c.Kind) || !Finite(c.Center) || c.Kind == CharacterMotionColliderKind.Box && (!Positive(c.Size.x) || !Positive(c.Size.y) || !Positive(c.Size.z)) || c.Kind != CharacterMotionColliderKind.Box && !Positive(c.Radius) || c.Kind == CharacterMotionColliderKind.Capsule && (!Positive(c.Height) || c.Height < c.Radius * 2f || c.Direction < 0 || c.Direction > 2)) throw new InvalidOperationException(id + ": invalid collider dimensions.");
        }
        static bool Finite(Vector3 v) => Nonnegative(Mathf.Abs(v.x)) && Nonnegative(Mathf.Abs(v.y)) && Nonnegative(Mathf.Abs(v.z));
        static bool Nonnegative(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && v >= 0f;
        static bool Positive(float v) => Nonnegative(v) && v > 0f;
        static bool Unit(float v) => Nonnegative(v) && v <= 1f;
    }
}
