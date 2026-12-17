using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Vergil333.MarrowNpcToolkit.Authoring;

namespace Vergil333.MarrowNpcToolkit.Editor.SecondaryMotion
{
    /// <summary>Fits compact contact shapes for dual-limit secondary bodies from the skin a region's bone
    /// actually deforms, and measures how close mirrored regions' contacts sit. A secondary body can travel up
    /// to its hard limit in any direction, so two regions on the same owner whose contacts are closer than that
    /// travel can push each other when the runtime lets secondary bodies collide.</summary>
    public static class CharacterContactFitting
    {
        /// <summary>World positions of every vertex of the renderer in its current pose (bones and blend shapes).
        /// BakeMesh already applies the renderer's transform scale and reports relative to its position and
        /// rotation only, so its output must not be transformed with the full localToWorld matrix: that applies
        /// the scale twice (a renderer scaled 2.5 lands its skin 2.5 times as far from the origin).</summary>
        public static Vector3[] BakedWorldVertices(SkinnedMeshRenderer renderer)
        {
            if (renderer == null || renderer.sharedMesh == null) throw new ArgumentNullException(nameof(renderer), "Baking needs a renderer with a mesh.");
            var baked = new Mesh();
            try
            {
                renderer.BakeMesh(baked);
                Transform t = renderer.transform;
                Matrix4x4 placement = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                return baked.vertices.Select(v => placement.MultiplyPoint3x4(v)).ToArray();
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); }
        }

        /// <summary>World positions of the renderer's vertices, in its current pose, whose skin weight for
        /// <paramref name="bone"/> is at least <paramref name="minWeight"/>.</summary>
        public static List<Vector3> WeightedSkinPoints(SkinnedMeshRenderer renderer, Transform bone, float minWeight)
        {
            if (renderer == null || renderer.sharedMesh == null || bone == null) throw new ArgumentNullException(nameof(renderer), "Weighted skin needs a renderer with a mesh and a bone.");
            if (!(minWeight > 0f && minWeight <= 1f)) throw new ArgumentOutOfRangeException(nameof(minWeight), "Minimum weight must be in (0, 1].");
            var result = new List<Vector3>();
            int[] indices = Enumerable.Range(0, renderer.bones.Length).Where(i => renderer.bones[i] == bone).ToArray();
            if (indices.Length == 0) return result;
            Vector3[] vertices = BakedWorldVertices(renderer);
            var counts = renderer.sharedMesh.GetBonesPerVertex();
            var weights = renderer.sharedMesh.GetAllBoneWeights();
            try
            {
                for (int v = 0, w = 0; v < counts.Length; w += counts[v], v++)
                {
                    float sum = 0f;
                    for (int k = 0; k < counts[v]; k++) if (Array.IndexOf(indices, weights[w + k].boneIndex) >= 0) sum += weights[w + k].weight;
                    if (sum >= minWeight) result.Add(vertices[v]);
                }
            }
            finally { if (counts.IsCreated) counts.Dispose(); if (weights.IsCreated) weights.Dispose(); }
            return result;
        }

        /// <summary>One sphere in <paramref name="bone"/>'s local frame, centred on the points' centroid, with a
        /// radius of <paramref name="radiusFraction"/> times the points' RMS distance from that centroid.</summary>
        public static CharacterMotionCollider FitSphere(Transform bone, IReadOnlyList<Vector3> worldPoints, float radiusFraction)
        {
            if (bone == null) throw new ArgumentNullException(nameof(bone));
            if (worldPoints == null || worldPoints.Count == 0) throw new InvalidOperationException(bone.name + ": no weighted skin points to fit a contact to.");
            if (!(radiusFraction > 0f && radiusFraction <= 1f)) throw new ArgumentOutOfRangeException(nameof(radiusFraction), "Radius fraction must be in (0, 1].");
            Vector3 centroid = Vector3.zero;
            foreach (Vector3 p in worldPoints) centroid += p;
            centroid /= worldPoints.Count;
            double squares = 0;
            foreach (Vector3 p in worldPoints) squares += (p - centroid).sqrMagnitude;
            float worldRadius = radiusFraction * (float)Math.Sqrt(squares / worldPoints.Count);
            if (!(worldRadius > 0f)) throw new InvalidOperationException(bone.name + ": weighted skin points have no spread.");
            return new CharacterMotionCollider
            {
                Kind = CharacterMotionColliderKind.Sphere,
                Center = bone.InverseTransformPoint(centroid),
                Radius = worldRadius / MaxAbsScale(bone),
            };
        }

        /// <summary>Fit a compound surface to weighted skin in world metres. Each sphere remains on
        /// its side of a world-space plane, including clearance. Use the same midplane and opposite
        /// normals on mirrored partners. Intended for curved patches, not an entire closed model.</summary>
        public static List<CharacterMotionCollider> FitSurfaceSpheres(Transform bone, IReadOnlyList<Vector3> points,
            Vector3 planeOrigin, Vector3 side, float clearance, int count, float minRadius, float maxRadius)
        {
            if (!bone || points == null || points.Count < 4 || !(side.sqrMagnitude > 1e-10f)
                || !(clearance >= 0) || !(maxRadius >= minRadius && minRadius > 0) || count < 1 || count > 8)
                throw new ArgumentException("Surface fit needs a bone, skin patch, plane, positive radius range and 1–8 spheres.");
            side.Normalize();
            var mean = points.Aggregate(Vector3.zero, (p, q) => p + q) / points.Count;
            float scale = MaxAbsScale(bone);
            if (!(scale > 0) || !(Vector3.Dot(mean - planeOrigin, side) > clearance)
                || !points.Any(p => (p - mean).sqrMagnitude > 1e-10f))
                throw new ArgumentException("Check bone scale and skin spread on the selected side of the plane.");

            // Keep the search in a character-relative frame even if the prefab is rotated.
            Vector3 up = Vector3.ProjectOnPlane(bone.root.up, side);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(bone.root.forward, side);
            up.Normalize();
            Vector3[] axes = { Vector3.zero, side, up, Vector3.Cross(side, up) };
            var centers = new Vector3[count];
            var radii = new float[count];
            var other = new float[points.Count];
            Vector3 ClampCenter(Vector3 c, float radius) =>
                c + side * Mathf.Max(0, radius + clearance - Vector3.Dot(c - planeOrigin, side));

            // Signed distance to the union. Penalize contacts protruding through visible skin
            // more than recessed ones. Cache the unchanged spheres during each coordinate step.
            double Loss(Vector3 c, float r)
            {
                double sum = 0;
                for (int v = 0; v < points.Count; v++)
                {
                    float d = Mathf.Min(other[v], Vector3.Distance(points[v], c) - r);
                    sum += d * d * (d < 0 ? 2.25 : 1);
                }
                return sum;
            }
            int DistancesExcept(int skip, int length)
            {
                int worst = 0;
                for (int v = 0; v < points.Count; v++)
                {
                    other[v] = float.PositiveInfinity;
                    for (int j = 0; j < length; j++)
                        if (j != skip) other[v] = Mathf.Min(other[v], Vector3.Distance(points[v], centers[j]) - radii[j]);
                    if (other[v] > other[worst]) worst = v;
                }
                return worst;
            }
            for (int n = 0; n < count; n++)
            {
                // Add a sphere near the least covered point, then refine all spheres together.
                var seed = n == 0 ? mean : Vector3.Lerp(mean, points[DistancesExcept(-1, n)], .7f);
                radii[n] = Mathf.Lerp(minRadius, maxRadius, .63f);
                centers[n] = ClampCenter(seed, radii[n]);
                foreach (float step in new[] { .010f, .005f, .002f, .001f, .0005f })
                for (int pass = 0; pass < 10; pass++)
                {
                    bool changed = false;
                    for (int i = 0; i <= n; i++)
                    {
                        DistancesExcept(i, n + 1);
                        double best = Loss(centers[i], radii[i]);
                        for (int k = 0; k < axes.Length; k++)
                        {
                            Vector3 start = centers[i];
                            float radius = radii[i];
                            for (int sign = -1; sign <= 1; sign += 2)
                            {
                                float delta = sign * step;
                                float r = k == 0 ? Mathf.Clamp(radius + delta, minRadius, maxRadius) : radius;
                                Vector3 c = ClampCenter(start + axes[k] * delta, r);
                                double error = Loss(c, r);
                                if (error >= best) continue;
                                best = error;
                                centers[i] = c;
                                radii[i] = r;
                                changed = true;
                            }
                        }
                    }
                    if (!changed) break;
                }
            }
            return Enumerable.Range(0, count).Select(i => new CharacterMotionCollider
            {
                Kind = CharacterMotionColliderKind.Sphere,
                Center = bone.InverseTransformPoint(centers[i]),
                Radius = radii[i] / scale
            }).ToList();
        }

        /// <summary>Moves a fitted sphere along <paramref name="outward"/> (world) until its outermost point lies on
        /// the outermost skin point in that direction, keeping its radius and its position across that direction.
        /// A centroid-centred sphere sits inside the flesh, behind the owner's core contact, so a hand pressing the
        /// visible skin would meet the core first; a contact that reaches the skin is what the hand touches.</summary>
        public static void PlaceOnSurface(Transform bone, CharacterMotionCollider sphere, IReadOnlyList<Vector3> worldPoints, Vector3 outward)
        {
            if (bone == null || sphere == null) throw new ArgumentNullException(bone == null ? nameof(bone) : nameof(sphere));
            if (sphere.Kind != CharacterMotionColliderKind.Sphere) throw new NotSupportedException("Only sphere contacts are placed on the surface.");
            if (worldPoints == null || worldPoints.Count == 0) throw new InvalidOperationException(bone.name + ": no skin points to place a contact on.");
            if (!(outward.sqrMagnitude > 1e-12f)) throw new ArgumentException("Outward direction must be non-zero.", nameof(outward));
            Vector3 n = outward.normalized;
            float front = worldPoints.Max(p => Vector3.Dot(p, n));
            Vector3 center = bone.TransformPoint(sphere.Center);
            float worldRadius = sphere.Radius * MaxAbsScale(bone);
            sphere.Center = bone.InverseTransformPoint(center + n * (front - worldRadius - Vector3.Dot(center, n)));
        }

        /// <summary>Smallest world-space surface gap between two regions' sphere contacts (negative when they
        /// overlap). Only sphere contacts are supported, which is what <see cref="FitSphere"/> produces.</summary>
        public static float SphereGap(Transform boneA, IEnumerable<CharacterMotionCollider> a, Transform boneB, IEnumerable<CharacterMotionCollider> b)
        {
            float gap = float.PositiveInfinity;
            foreach (CharacterMotionCollider x in a)
                foreach (CharacterMotionCollider y in b)
                {
                    if (x.Kind != CharacterMotionColliderKind.Sphere || y.Kind != CharacterMotionColliderKind.Sphere) throw new NotSupportedException("SphereGap measures sphere contacts only.");
                    float distance = Vector3.Distance(boneA.TransformPoint(x.Center), boneB.TransformPoint(y.Center));
                    gap = Mathf.Min(gap, distance - x.Radius * MaxAbsScale(boneA) - y.Radius * MaxAbsScale(boneB));
                }
            if (float.IsPositiveInfinity(gap)) throw new InvalidOperationException("SphereGap needs at least one contact per region.");
            return gap;
        }

        /// <summary>Shrinks two sphere contacts by the same factor, about their centres, until their surface gap is
        /// at least <paramref name="requiredGap"/>. Returns the factor applied (1 when they are already far enough
        /// apart). Throws when even zero radii would not leave the gap.</summary>
        public static float SeparateSpheres(Transform boneA, CharacterMotionCollider a, Transform boneB, CharacterMotionCollider b, float requiredGap)
        {
            if (a.Kind != CharacterMotionColliderKind.Sphere || b.Kind != CharacterMotionColliderKind.Sphere) throw new NotSupportedException("SeparateSpheres handles sphere contacts only.");
            if (!(requiredGap >= 0f)) throw new ArgumentOutOfRangeException(nameof(requiredGap));
            float distance = Vector3.Distance(boneA.TransformPoint(a.Center), boneB.TransformPoint(b.Center));
            float radii = a.Radius * MaxAbsScale(boneA) + b.Radius * MaxAbsScale(boneB);
            if (distance - radii >= requiredGap) return 1f;
            float factor = (distance - requiredGap) / radii;
            if (!(factor > 0f)) throw new InvalidOperationException("Contact centres are " + distance + " m apart; no sphere sizes leave a " + requiredGap + " m gap.");
            a.Radius *= factor; b.Radius *= factor;
            return factor;
        }

        /// <summary>The other region on the same owner and of the same kind on the opposite side, or null.</summary>
        public static CharacterMotionRegion MirrorPartner(IEnumerable<CharacterMotionRegion> regions, CharacterMotionRegion region)
        {
            if (region.Side == CharacterMotionSide.None) return null;
            CharacterMotionSide other = region.Side == CharacterMotionSide.Left ? CharacterMotionSide.Right : CharacterMotionSide.Left;
            CharacterMotionRegion[] matches = regions.Where(r => r != region && r.Kind == region.Kind && r.OwnerRole == region.OwnerRole && r.Side == other).ToArray();
            if (matches.Length > 1) throw new InvalidOperationException(region.Id + ": more than one mirror partner.");
            return matches.Length == 1 ? matches[0] : null;
        }

        static float MaxAbsScale(Transform t)
        {
            Vector3 s = t.lossyScale;
            return Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }
    }
}
