using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vergil333.MarrowNpcToolkit.Authoring
{
    public enum CharacterMotionKind { Breast, Butt, Other }
    public enum CharacterMotionSide { None, Left, Right }
    public enum CharacterMotionColliderKind { Sphere, Capsule, Box }
    /// <summary>Where a secondary body's dual-limit joints act. BodyOrigin is the deformation bone's pivot.
    /// ContactCentre is the mean centre of the region's contacts, which is where the body's centre of mass sits:
    /// use it when the bone pivot is far from the flesh it deforms, so contact, grab and owner rotation do not act
    /// through a lever on the angular lock.</summary>
    public enum CharacterMotionJointAnchor { BodyOrigin, ContactCentre }

    [Serializable]
    public sealed class CharacterMotionCollider
    {
        public CharacterMotionColliderKind Kind = CharacterMotionColliderKind.Sphere;
        public Vector3 Center;
        public Vector3 Size = Vector3.one * 0.05f;
        public float Radius = 0.025f;
        public float Height = 0.05f;
        [Range(0, 2)] public int Direction = 1;
    }

    [Serializable]
    public sealed class CharacterMotionRegion
    {
        public string Id;
        public CharacterMotionKind Kind;
        public CharacterMotionSide Side;
        [Tooltip("Exact transform path relative to the source Avatar prefab root.")]
        public string BonePath;
        public HumanBodyBones OwnerRole = HumanBodyBones.Chest;
        public List<CharacterMotionCollider> Colliders = new List<CharacterMotionCollider>();
        [Tooltip("Opt in only after tuning this model, its scale, weights and clothing.")]
        public bool SettingsReviewed;
        public float Mass = 0.08f;
        public float Drag = 1f;
        public float AngularDrag = 1f;
        public float SoftLimit = 0.01f;
        public float HardLimit = 0.04f;
        public float LimitSpring = 100f;
        public float LimitDamper = 10f;
        [Tooltip("Where the dual-limit joints act. ContactCentre suits bones whose pivot is far from the flesh they deform.")]
        public CharacterMotionJointAnchor JointAnchor = CharacterMotionJointAnchor.BodyOrigin;
        [Tooltip("Requires a provider implementing complete native grip ownership; unsupported providers must reject it.")]
        public bool LocalGrip;
    }

    [Serializable]
    public sealed class CharacterHairMotion
    {
        public string RendererPath;
        [Tooltip("Mesh identity guards against applying painted coefficients to changed topology.")]
        public Mesh ExpectedMesh;
        [Tooltip("Content fingerprint recorded when painting constraints. Reordered/reimported topology must be repainted.")]
        public string ExpectedMeshFingerprint;
        [Tooltip("One maximum distance per actual Cloth simulation vertex, including welded vertices. Zero pins a vertex.")]
        public float[] MaxDistances = Array.Empty<float>();
        public string[] CapsuleColliderPaths = Array.Empty<string>();
        [Range(0f, 1f)] public float Damping = 0.18f;
        [Range(0f, 1f)] public float WorldVelocityScale = 0.08f;
        [Range(0f, 1f)] public float WorldAccelerationScale = 0.08f;
        [Range(0f, 1f)] public float StretchingStiffness = 1f;
        [Range(0f, 1f)] public float BendingStiffness = 1f;
        public Vector3 ExternalAcceleration;
        public float SolverFrequency = 90f;
    }

    /// <summary>Editor authoring data only. Generated content must not reference this asset.</summary>
    [CreateAssetMenu(fileName = "CharacterSecondaryMotion", menuName = "Marrow NPC Toolkit/Character Secondary Motion Profile", order = 16)]
    public sealed class CharacterSecondaryMotionProfile : ScriptableObject
    {
        public List<CharacterMotionRegion> Regions = new List<CharacterMotionRegion>();
        public List<CharacterHairMotion> Hair = new List<CharacterHairMotion>();
    }
}
