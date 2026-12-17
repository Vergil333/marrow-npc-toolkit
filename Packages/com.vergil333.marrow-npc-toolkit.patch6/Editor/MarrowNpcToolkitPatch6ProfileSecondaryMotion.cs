using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Vergil333.MarrowNpcToolkit.Authoring;
using Vergil333.MarrowNpcToolkit.Editor.SecondaryMotion;

namespace Vergil333.MarrowNpcToolkit.ProjectCompatibility
{
    internal sealed partial class MarrowNpcToolkitPatch6CompatibilityProbe
    {
        const string ClothCollisionPrefix = "__MARROW_CLOTH_COLLISION__";

        static Transform ProfileAvatarRoot(Transform animationRoot)
        {
            if (animationRoot == null || animationRoot.childCount != 1)
                throw new InvalidOperationException("Explicit secondary motion needs the one nested source Avatar root.");
            return animationRoot.GetChild(0);
        }

        static SecondaryMotionShell ConfigureProfileSecondaryMotion(
            GameObject outputRoot, Transform animationRoot, Transform physicsRoot,
            IReadOnlyDictionary<HumanBodyBones, NativeRole> roles,
            RendererBridgeShell rendererBridge, CharacterSecondaryMotionProfile profile,
            bool reload)
        {
            Transform sourceRoot = ProfileAvatarRoot(animationRoot);
            CharacterSecondaryMotionUtility.Validate(profile, sourceRoot.gameObject);
            CoreTypes types = CoreTypes.Resolve();
            Component entity = RequireOnlyComponent(outputRoot, types.MarrowEntity, "MarrowEntity");
            var bindings = new List<SecondaryMotionBinding>();
            foreach (CharacterMotionRegion region in profile.Regions)
            {
                Transform source = CharacterSecondaryMotionUtility.Resolve(sourceRoot, region.BonePath);
                if (!rendererBridge.Bridges.TryGetValue(source, out Transform bridge)
                    || !rendererBridge.OwnerRoles.TryGetValue(source, out HumanBodyBones actualOwner)
                    || actualOwner != region.OwnerRole || !roles.TryGetValue(actualOwner, out NativeRole owner)
                    || bridge == owner.Body || bridge.parent != owner.Body)
                    throw new InvalidOperationException(region.Id + ": weighted bone must have a separate renderer bridge under its declared canonical owner. Check skeleton hierarchy and OwnerRole.");
                var binding = new SecondaryMotionBinding(region.Id, source, bridge, actualOwner, owner.Rigidbody) { Region = region };
                if (!reload)
                {
                    if (bridge.GetComponents<Component>().Length != 1) throw new InvalidOperationException(region.Id + ": renderer bridge is not clean.");
                    binding.Body = bridge.gameObject.AddComponent<Rigidbody>();
                    binding.ProfileColliders = CharacterSecondaryMotionUtility.ConfigureColliders(region, bridge.gameObject);
                    binding.ProfileJoints = CharacterSecondaryMotionUtility.ConfigureJoints(region, binding.Body, owner.Rigidbody);
                    binding.MarrowBody = AddNative(bridge.gameObject, types.MarrowBody, region.Id + " MarrowBody");
                    var nativeRole = ProfileNativeRole(binding, binding.ProfileJoints[0]);
                    ConfigureMarrowBody(binding.MarrowBody, entity, nativeRole, outputRoot.transform);
                    var serialized = new SerializedObject(binding.MarrowBody);
                    SetObjectArray(serialized, "_colliders", binding.ProfileColliders.Cast<UnityEngine.Object>().ToArray());
                    Bounds bounds = ColliderBoundsInFrame(binding.ProfileColliders[0], bridge);
                    foreach (Collider collider in binding.ProfileColliders.Skip(1)) bounds.Encapsulate(ColliderBoundsInFrame(collider, bridge));
                    Require(serialized, "_bounds").boundsValue = bounds;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    binding.MarrowJoints = new Component[2];
                    Component ownerMarrow = RequireOnlyComponent(owner.Body.gameObject, types.MarrowBody, "owner MarrowBody");
                    for (int i = 0; i < 2; i++)
                    {
                        binding.MarrowJoints[i] = AddNative(bridge.gameObject, types.MarrowJoint, region.Id + " MarrowJoint " + i);
                        ConfigureMarrowJoint(binding.MarrowJoints[i], entity, ProfileNativeRole(binding, binding.ProfileJoints[i]), binding.MarrowBody, ownerMarrow);
                    }
                }
                else
                {
                    binding.Body = RequireOnlySecondaryMotionComponent<Rigidbody>(bridge, region.Id + " Rigidbody");
                    binding.ProfileColliders = bridge.GetComponents<Collider>();
                    binding.ProfileJoints = bridge.GetComponents<ConfigurableJoint>();
                    binding.MarrowBody = RequireOnlyComponent(bridge.gameObject, types.MarrowBody, region.Id + " MarrowBody");
                    binding.MarrowJoints = bridge.GetComponents(types.MarrowJoint);
                }
                if (region.LocalGrip) ConfigureProfileLocalGrip(outputRoot, entity, binding, reload);
                bindings.Add(binding);
            }
            var shell = new SecondaryMotionShell(bindings) { Profile = profile };
            if (!reload)
            {
                var serialized = new SerializedObject(entity);
                AppendObjectReferences(Require(serialized, "_bodies"), bindings.Select(b => b.MarrowBody));
                AppendObjectReferences(Require(serialized, "_joints"), bindings.SelectMany(b => b.MarrowJoints));
                AppendObjectReferences(Require(serialized, "_behaviours"), bindings.Where(b => b.Region.LocalGrip).Select(b => b.ProfileHost));
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Component hostManager = RequireOnlyComponent(outputRoot, ResolvePatch6ComponentType("SLZ.Marrow.InteractableHostManager", "SLZ.Marrow"), "InteractableHostManager");
                var hostManagerData = new SerializedObject(hostManager);
                AppendObjectReferences(Require(hostManagerData, "hosts"), bindings.Where(b => b.Region.LocalGrip).Select(b => b.ProfileHost));
                hostManagerData.ApplyModifiedPropertiesWithoutUndo();
                Component agentLink = RequireOnlyComponent(outputRoot, ResolvePatch6ComponentType("SLZ.Bonelab.AgentLinkControl", "Assembly-CSharp"), "AgentLinkControl");
                var agentData = new SerializedObject(agentLink);
                AppendObjectReferences(Require(agentData, "allRBs"), bindings.Select(b => (Component)b.Body));
                agentData.ApplyModifiedPropertiesWithoutUndo();
            }
            BindProfileHairToPhysics(sourceRoot, physicsRoot, rendererBridge, profile, reload);
            ValidateProfileSecondaryMotion(outputRoot, animationRoot, physicsRoot, roles, rendererBridge, shell);
            return shell;
        }

        static NativeRole ProfileNativeRole(SecondaryMotionBinding binding, ConfigurableJoint joint)
            => new NativeRole(binding.OwnerRole, binding.Bridge, binding.Source, binding.Source,
                binding.Body, joint, binding.ProfileColliders[0], null, true, binding.OwnerRole);

        static void AppendObjectReferences(SerializedProperty array, IEnumerable<Component> values)
        {
            foreach (Component component in values)
            {
                int index = array.arraySize;
                array.arraySize++;
                array.GetArrayElementAtIndex(index).objectReferenceValue = component;
            }
        }

        static bool IsProfileSecondaryBridgeComponentSet(Component[] components)
        {
            CoreTypes types = CoreTypes.Resolve();
            Type hostType = ResolvePatch6ComponentType("SLZ.Marrow.InteractableHost", "SLZ.Marrow");
            Type gripType = GripTypes.Resolve().GenericGrip;
            int hosts = components.Count(c => c != null && c.GetType() == hostType);
            int grips = components.Count(c => c != null && c.GetType() == gripType);
            return hosts == grips && hosts <= 1 && components.Count(c => c is Transform) == 1
                && components.Count(c => c is Rigidbody) == 1
                && components.Count(c => c is Collider) >= 1
                && components.Count(c => c is ConfigurableJoint) == 2
                && components.Count(c => c != null && c.GetType() == types.MarrowBody) == 1
                && components.Count(c => c != null && c.GetType() == types.MarrowJoint) == 2
                && components.All(c => c is Transform || c is Rigidbody || c is SphereCollider || c is CapsuleCollider || c is BoxCollider || c is ConfigurableJoint || c != null && (c.GetType() == types.MarrowBody || c.GetType() == types.MarrowJoint || c.GetType() == hostType || c.GetType() == gripType));
        }

        static void ValidateProfileSecondaryMotion(GameObject outputRoot, Transform animationRoot,
            Transform physicsRoot, IReadOnlyDictionary<HumanBodyBones, NativeRole> roles,
            RendererBridgeShell rendererBridge, SecondaryMotionShell shell)
        {
            CharacterSecondaryMotionProfile profile = shell.Profile;
            if (profile == null || shell.Bindings.Count != profile.Regions.Count) throw new InvalidOperationException("Profile secondary region count changed.");
            CoreTypes types = CoreTypes.Resolve();
            Component entity = RequireOnlyComponent(outputRoot, types.MarrowEntity, "MarrowEntity");
            var entityObject = new SerializedObject(entity);
            SerializedProperty bodies = Require(entityObject, "_bodies");
            SerializedProperty joints = Require(entityObject, "_joints");
            int canonicalCount = roles.Count;
            int localGripCount = shell.Bindings.Count(b => b.Region.LocalGrip);
            Component hostManager = RequireOnlyComponent(outputRoot, ResolvePatch6ComponentType("SLZ.Marrow.InteractableHostManager", "SLZ.Marrow"), "InteractableHostManager");
            var managerData = new SerializedObject(hostManager);
            SerializedProperty hosts = Require(managerData, "hosts");
            SerializedProperty behaviours = Require(entityObject, "_behaviours");
            Component agentLink = RequireOnlyComponent(outputRoot, ResolvePatch6ComponentType("SLZ.Bonelab.AgentLinkControl", "Assembly-CSharp"), "AgentLinkControl");
            SerializedProperty allBodies = Require(new SerializedObject(agentLink), "allRBs");
            if (hosts.arraySize != canonicalCount + localGripCount || behaviours.arraySize != canonicalCount + localGripCount + 1 || allBodies.arraySize != canonicalCount + shell.Bindings.Count) throw new InvalidOperationException("Secondary interaction/AgentLink registries are incomplete.");
            int localGripIndex = 0;
            if (bodies.arraySize != canonicalCount + shell.Bindings.Count || joints.arraySize != canonicalCount + 2 * shell.Bindings.Count) throw new InvalidOperationException("Secondary bodies/joints are absent from the native entity/pool registries.");
            var canonical = new HashSet<Transform>(roles.Values.Select(r => r.Body));
            Rigidbody[] extraBodies = physicsRoot.GetComponentsInChildren<Rigidbody>(true).Where(b => !canonical.Contains(b.transform)).ToArray();
            if (extraBodies.Length != shell.Bindings.Count || extraBodies.Any(b => !shell.Bridges.Contains(b.transform))) throw new InvalidOperationException("Unexpected secondary rigidbody outside the profile.");
            int expectedJointCount = roles.Count + 2 * shell.Bindings.Count;
            if (physicsRoot.GetComponentsInChildren<ConfigurableJoint>(true).Length != expectedJointCount) throw new InvalidOperationException("Unexpected secondary joint count.");
            for (int index = 0; index < shell.Bindings.Count; index++)
            {
                SecondaryMotionBinding binding = shell.Bindings[index];
                CharacterMotionRegion region = binding.Region;
                if (allBodies.GetArrayElementAtIndex(canonicalCount + index).objectReferenceValue != binding.Body) throw new InvalidOperationException(region.Id + ": AgentLink passive-body order changed.");
                if (region.LocalGrip)
                {
                    ValidateProfileLocalGrip(outputRoot, entity, binding);
                    if (hosts.GetArrayElementAtIndex(canonicalCount + localGripIndex).objectReferenceValue != binding.ProfileHost || behaviours.GetArrayElementAtIndex(canonicalCount + localGripIndex + 1).objectReferenceValue != binding.ProfileHost) throw new InvalidOperationException(region.Id + ": localized host registry order changed.");
                    localGripIndex++;
                }
                else if (binding.Bridge.GetComponents(ResolvePatch6ComponentType("SLZ.Marrow.InteractableHost", "SLZ.Marrow")).Length != 0 || binding.Bridge.GetComponents(GripTypes.Resolve().GenericGrip).Length != 0 || Require(new SerializedObject(binding.MarrowBody), "_trackers").arraySize != 0)
                    throw new InvalidOperationException(region.Id + ": unrequested localized grip/host/tracker.");
                if (!IsProfileSecondaryBridgeComponentSet(binding.Bridge.GetComponents<Component>()) || binding.ProfileColliders.Length != region.Colliders.Count || binding.ProfileJoints.Length != 2 || binding.MarrowJoints.Length != 2) throw new InvalidOperationException(region.Id + ": secondary component graph changed.");
                if (!NearSecondaryMotion(binding.Body.mass, region.Mass) || !NearSecondaryMotion(binding.Body.drag, region.Drag) || !NearSecondaryMotion(binding.Body.angularDrag, region.AngularDrag) || binding.Body.isKinematic || !binding.Body.useGravity || !binding.Body.detectCollisions
                    || binding.Body.constraints != RigidbodyConstraints.None || binding.Body.collisionDetectionMode != CollisionDetectionMode.Discrete || binding.Body.interpolation != RigidbodyInterpolation.Interpolate) throw new InvalidOperationException(region.Id + ": secondary body settings changed.");
                if (bodies.GetArrayElementAtIndex(canonicalCount + index).objectReferenceValue != binding.MarrowBody) throw new InvalidOperationException(region.Id + ": native body registry order changed.");
                var marrowBody = new SerializedObject(binding.MarrowBody);
                if (Require(marrowBody, "<Entity>k__BackingField").objectReferenceValue != entity || Require(marrowBody, "_rigidbody").objectReferenceValue != binding.Body) throw new InvalidOperationException(region.Id + ": native body ownership changed.");
                SerializedProperty ownedColliders = Require(marrowBody, "_colliders");
                if (ownedColliders.arraySize != binding.ProfileColliders.Length) throw new InvalidOperationException(region.Id + ": native collider registry changed.");
                for (int i = 0; i < binding.ProfileColliders.Length; i++)
                {
                    ValidateProfileCollider(region.Colliders[i], binding.ProfileColliders[i], region.Id);
                    if (ownedColliders.GetArrayElementAtIndex(i).objectReferenceValue != binding.ProfileColliders[i]) throw new InvalidOperationException(region.Id + ": reordered native collider registry.");
                }
                SerializedProperty bodyCache = Require(marrowBody, "_defaultRigidbodyInfo");
                if (!NearSecondaryMotion(RequireRelative(bodyCache, "mass").floatValue, region.Mass) || !NearSecondaryMotion(RequireRelative(bodyCache, "drag").floatValue, region.Drag) || !NearSecondaryMotion(RequireRelative(bodyCache, "angularDrag").floatValue, region.AngularDrag)) throw new InvalidOperationException(region.Id + ": stale native body pool cache.");
                SerializedProperty initial = Require(marrowBody, "<InitInEntityTransform>k__BackingField");
                if (!NearSecondaryMotion(RequireRelative(initial, "position").vector3Value, outputRoot.transform.InverseTransformPoint(binding.Bridge.position))) throw new InvalidOperationException(region.Id + ": stale native body spawn pose.");
                Vector3 anchor = CharacterSecondaryMotionUtility.JointAnchor(region);
                for (int i = 0; i < 2; i++)
                {
                    ConfigurableJoint joint = binding.ProfileJoints[i];
                    if (joint.connectedBody != binding.OwnerBody || joint.autoConfigureConnectedAnchor || !NearSecondaryMotion(joint.anchor, anchor) || !NearSecondaryMotion(joint.connectedAnchor, binding.OwnerBody.transform.InverseTransformPoint(binding.Bridge.TransformPoint(anchor))) || joint.xMotion != ConfigurableJointMotion.Limited || joint.yMotion != ConfigurableJointMotion.Limited || joint.zMotion != ConfigurableJointMotion.Limited || joint.angularXMotion != ConfigurableJointMotion.Locked || joint.angularYMotion != ConfigurableJointMotion.Locked || joint.angularZMotion != ConfigurableJointMotion.Locked || !NearSecondaryMotion(joint.linearLimit.limit, i == 0 ? region.SoftLimit : region.HardLimit) || !NearSecondaryMotion(joint.linearLimitSpring.spring, i == 0 ? region.LimitSpring : 0f) || !NearSecondaryMotion(joint.linearLimitSpring.damper, i == 0 ? region.LimitDamper : 0f) || joint.xDrive.positionSpring != 0f || joint.yDrive.positionSpring != 0f || joint.zDrive.positionSpring != 0f || joint.enableCollision || joint.projectionMode != JointProjectionMode.None) throw new InvalidOperationException(region.Id + ": dual-limit joint contract changed.");
                    var nativeJoint = new SerializedObject(binding.MarrowJoints[i]);
                    if (joints.GetArrayElementAtIndex(canonicalCount + index * 2 + i).objectReferenceValue != binding.MarrowJoints[i] || Require(nativeJoint, "_entity").objectReferenceValue != entity || Require(nativeJoint, "_bodyA").objectReferenceValue != binding.MarrowBody || Require(nativeJoint, "_bodyB").objectReferenceValue != binding.OwnerBody.GetComponent(types.MarrowBody) || Require(nativeJoint, "_configurableJoint").objectReferenceValue != joint) throw new InvalidOperationException(region.Id + ": native joint ownership/registry changed.");
                    SerializedProperty cache = Require(nativeJoint, "_defaultConfigJointInfo");
                    if (!NearSecondaryMotion(RequireRelative(RequireRelative(cache, "linearLimitExt"), "limit").floatValue, joint.linearLimit.limit) || !NearSecondaryMotion(RequireRelative(RequireRelative(cache, "linearLimitSpringExt"), "spring").floatValue, joint.linearLimitSpring.spring) || !NearSecondaryMotion(RequireRelative(RequireRelative(cache, "linearLimitSpringExt"), "damper").floatValue, joint.linearLimitSpring.damper)) throw new InvalidOperationException(region.Id + ": stale native joint pool cache.");
                }
            }
            BindProfileHairToPhysics(ProfileAvatarRoot(animationRoot), physicsRoot, rendererBridge, profile, true);
        }

        static void ValidateProfileCollider(CharacterMotionCollider expected, Collider collider, string id)
        {
            bool valid = collider.enabled && !collider.isTrigger;
            if (expected.Kind == CharacterMotionColliderKind.Sphere && collider is SphereCollider s) valid &= NearSecondaryMotion(s.center, expected.Center) && NearSecondaryMotion(s.radius, expected.Radius);
            else if (expected.Kind == CharacterMotionColliderKind.Capsule && collider is CapsuleCollider c) valid &= NearSecondaryMotion(c.center, expected.Center) && NearSecondaryMotion(c.radius, expected.Radius) && NearSecondaryMotion(c.height, expected.Height) && c.direction == expected.Direction;
            else if (expected.Kind == CharacterMotionColliderKind.Box && collider is BoxCollider b) valid &= NearSecondaryMotion(b.center, expected.Center) && NearSecondaryMotion(b.size, expected.Size);
            else valid = false;
            if (!valid) throw new InvalidOperationException(id + ": authored contact collider changed.");
        }

        static void BindProfileHairToPhysics(Transform sourceRoot, Transform physicsRoot,
            RendererBridgeShell rendererBridge, CharacterSecondaryMotionProfile profile, bool reload)
        {
            foreach (CharacterHairMotion hair in profile.Hair)
            {
                Transform target = CharacterSecondaryMotionUtility.Resolve(sourceRoot, hair.RendererPath);
                Cloth[] components = target.GetComponents<Cloth>();
                if (components.Length != 1) throw new InvalidOperationException(hair.RendererPath + ": source Avatar must already contain its one authored hair Cloth.");
                Cloth cloth = components[0];
                ClothSkinningCoefficient[] coefficients = cloth.coefficients;
                if (coefficients.Length != hair.MaxDistances.Length || coefficients.Where((v, i) => !NearSecondaryMotion(v.maxDistance, hair.MaxDistances[i])).Any()) throw new InvalidOperationException(hair.RendererPath + ": painted hair constraints changed.");
                var physicalColliders = new List<CapsuleCollider>();
                foreach (string path in hair.CapsuleColliderPaths)
                {
                    CapsuleCollider original = CharacterSecondaryMotionUtility.Resolve(sourceRoot, path).GetComponent<CapsuleCollider>();
                    string name = ClothCollisionPrefix + Hash128.Compute(path).ToString();
                    Transform[] matches = physicsRoot.GetComponentsInChildren<Transform>(true).Where(t => t.name == name).ToArray();
                    CapsuleCollider physical;
                    if (!reload && matches.Length == 0)
                    {
                        Transform cursor = original.transform;
                        while (cursor != null && !rendererBridge.Bridges.ContainsKey(cursor)) cursor = cursor.parent;
                        if (cursor == null) throw new InvalidOperationException(path + ": hair collision needs a mapped skinned ancestor.");
                        Transform owner = rendererBridge.Bridges[cursor];
                        var helper = new GameObject(name) { layer = owner.gameObject.layer };
                        helper.transform.SetParent(owner, false);
                        ApplyRendererBridgeLocalMatrix(helper.transform, owner.worldToLocalMatrix * original.transform.localToWorldMatrix, path + " hair collision");
                        physical = helper.AddComponent<CapsuleCollider>();
                        physical.center = original.center; physical.radius = original.radius; physical.height = original.height; physical.direction = original.direction;
                        // A trigger is available to Cloth but does not create an additional solid body contact.
                        physical.isTrigger = true;
                        original.enabled = false;
                    }
                    else
                    {
                        if (matches.Length != 1 || matches[0].GetComponents<CapsuleCollider>().Length != 1) throw new InvalidOperationException(path + ": physical hair collision helper is missing or duplicated.");
                        physical = matches[0].GetComponent<CapsuleCollider>();
                    }
                    if (!physical.enabled || !physical.isTrigger || original.enabled || !NearSecondaryMotion(physical.center, original.center) || !NearSecondaryMotion(physical.radius, original.radius) || !NearSecondaryMotion(physical.height, original.height) || physical.direction != original.direction) throw new InvalidOperationException(path + ": physical hair collision geometry changed.");
                    EnsureRendererBridgeWorldMatrix(original.transform.localToWorldMatrix, physical.transform.localToWorldMatrix, path + " hair collision rest pose");
                    physicalColliders.Add(physical);
                }
                if (!reload) cloth.capsuleColliders = physicalColliders.ToArray();
                if (!cloth.capsuleColliders.SequenceEqual(physicalColliders) || cloth.sphereColliders.Length != 0) throw new InvalidOperationException(hair.RendererPath + ": hair no longer references its explicit physical collision helpers.");
                ValidateProfileHairSettings(hair, cloth);
            }
        }

        static void ValidateProfileHairSettings(CharacterHairMotion hair, Cloth cloth)
        {
            var details = new List<string>();
            bool changed = false;
            Action<string, float, float> check = (name, actual, expected) => {
                bool matches = NearSecondaryMotion(actual, expected);
                changed |= !matches;
                details.Add(name + "=" + F(actual) + " expected=" + F(expected) + (matches ? "" : " MISMATCH"));
            };
            Action<string, bool> required = (name, actual) => {
                changed |= !actual;
                details.Add(name + "=" + actual + " expected=True" + (actual ? "" : " MISMATCH"));
            };
            check("damping", cloth.damping, hair.Damping);
            check("worldVelocityScale", cloth.worldVelocityScale, hair.WorldVelocityScale);
            check("worldAccelerationScale", cloth.worldAccelerationScale, hair.WorldAccelerationScale);
            check("externalAcceleration.x", cloth.externalAcceleration.x, hair.ExternalAcceleration.x);
            check("externalAcceleration.y", cloth.externalAcceleration.y, hair.ExternalAcceleration.y);
            check("externalAcceleration.z", cloth.externalAcceleration.z, hair.ExternalAcceleration.z);
            check("solverFrequency", cloth.clothSolverFrequency, hair.SolverFrequency);
            check("stretchingStiffness", cloth.stretchingStiffness, hair.StretchingStiffness);
            check("bendingStiffness", cloth.bendingStiffness, hair.BendingStiffness);
            check("useVirtualParticles", cloth.useVirtualParticles, 1f);
            required("useGravity", cloth.useGravity);
            required("useTethers", cloth.useTethers);
            required("enableContinuousCollision", cloth.enableContinuousCollision);
            if (changed) throw new InvalidOperationException(hair.RendererPath + ": authored hair simulation settings changed: " + string.Join("; ", details));
        }

        static void AppendProfileSecondaryMotionFingerprint(StringBuilder text, GameObject root,
            Transform animationRoot, SecondaryMotionShell shell)
        {
            text.Append("profile-secondary-v1:").Append(CharacterSecondaryMotionUtility.Fingerprint(shell.Profile)).Append('|');
            foreach (SecondaryMotionBinding binding in shell.Bindings)
            {
                text.Append(binding.PropertyName).Append(':').Append(RelativePath(root.transform, binding.Bridge)).Append(':').Append(binding.OwnerRole).Append(':');
                AppendVector(text, binding.Bridge.localPosition); AppendQuaternion(text, binding.Bridge.localRotation); AppendVector(text, binding.Bridge.localScale);
                text.Append(F(binding.Body.mass)).Append(',').Append(F(binding.Body.drag)).Append(',').Append(F(binding.Body.angularDrag)).Append('|');
                if (binding.Region.LocalGrip)
                {
                    text.Append("localGrip:").Append(RelativePath(root.transform, binding.ProfileHost.transform)).Append(':').Append(RelativePath(root.transform, binding.ProfileTracker.transform)).Append(':');
                    AppendGripCommonFingerprint(text, new SerializedObject(binding.ProfileGrip), root);
                    AppendVector(text, binding.ProfileTrackerBox.center); AppendVector(text, binding.ProfileTrackerBox.size);
                }
                foreach (ConfigurableJoint joint in binding.ProfileJoints)
                {
                    AppendVector(text, joint.anchor); AppendVector(text, joint.connectedAnchor);
                    text.Append(F(joint.linearLimit.limit)).Append(',').Append(F(joint.linearLimitSpring.spring)).Append(',').Append(F(joint.linearLimitSpring.damper)).Append('|');
                }
            }
            foreach (CharacterHairMotion hair in shell.Profile.Hair)
            {
                Cloth cloth = CharacterSecondaryMotionUtility.Resolve(ProfileAvatarRoot(animationRoot), hair.RendererPath).GetComponent<Cloth>();
                text.Append("hair:").Append(hair.RendererPath).Append(':').Append(cloth.coefficients.Length).Append(':');
                foreach (CapsuleCollider collider in cloth.capsuleColliders) text.Append(RelativePath(root.transform, collider.transform)).Append('|');
            }
        }
    }
}
