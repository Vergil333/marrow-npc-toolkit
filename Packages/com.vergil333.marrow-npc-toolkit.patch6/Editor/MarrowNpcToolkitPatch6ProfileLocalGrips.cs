using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Vergil333.MarrowNpcToolkit.ProjectCompatibility
{
    internal sealed partial class MarrowNpcToolkitPatch6CompatibilityProbe
    {
        static string ProfileTrackerName(SecondaryMotionBinding binding)
            => "Tracker[Secondary" + Hash128.Compute(binding.PropertyName) + "] Entity";

        static Bounds ProfileContactBounds(SecondaryMotionBinding binding)
        {
            Bounds bounds = ColliderBoundsInFrame(binding.ProfileColliders[0], binding.Bridge);
            foreach (Collider collider in binding.ProfileColliders.Skip(1)) bounds.Encapsulate(ColliderBoundsInFrame(collider, binding.Bridge));
            return bounds;
        }

        static void ConfigureProfileLocalGrip(GameObject outputRoot, Component entity,
            SecondaryMotionBinding binding, bool reload)
        {
            Type hostType = ResolvePatch6ComponentType("SLZ.Marrow.InteractableHost", "SLZ.Marrow");
            Type trackerType = ResolvePatch6ComponentType("SLZ.Marrow.Interaction.Tracker", "SLZ.Marrow");
            GripTypes gripTypes = GripTypes.Resolve();
            var settings = RequireGripSettings(gripTypes);
            Bounds bounds = ProfileContactBounds(binding);
            if (!reload)
            {
                binding.Bridge.gameObject.layer = NativeBodyLayer;
                binding.ProfileHost = AddNative(binding.Bridge.gameObject, hostType, binding.PropertyName + " InteractableHost");
                ConfigureInteractableHost(binding.ProfileHost, entity);
                var center = new GameObject("SecondaryGripCenter") { layer = NativeBodyLayer };
                center.transform.SetParent(binding.Bridge, false);
                center.transform.localPosition = bounds.center;
                binding.ProfileGrip = AddNative(binding.Bridge.gameObject, gripTypes.GenericGrip, binding.PropertyName + " GenericGrip");
                ConfigureGripCommon(binding.ProfileGrip, settings.GenericGripPose, center.transform, Vector3.zero, Vector3.zero,
                    Mathf.Min(bounds.extents.x, Mathf.Min(bounds.extents.y, bounds.extents.z)));
                var gripData = new SerializedObject(binding.ProfileGrip);
                SetObjectArray(gripData, "gripColliders", binding.ProfileColliders.Cast<UnityEngine.Object>().ToArray());
                gripData.ApplyModifiedPropertiesWithoutUndo();
                var trackerObject = new GameObject(ProfileTrackerName(binding)) { layer = NativeTrackerLayer };
                trackerObject.transform.SetParent(binding.Bridge, false);
                binding.ProfileTrackerBox = trackerObject.AddComponent<BoxCollider>();
                binding.ProfileTrackerBox.center = bounds.center;
                binding.ProfileTrackerBox.size = bounds.size;
                binding.ProfileTrackerBox.isTrigger = false;
                binding.ProfileTracker = AddNative(trackerObject, trackerType, binding.PropertyName + " Tracker");
                var trackerData = new SerializedObject(binding.ProfileTracker);
                SetObject(trackerData, "_entity", entity);
                SetObject(trackerData, "_body", binding.MarrowBody);
                SetObject(trackerData, "_collider", binding.ProfileColliders[0]);
                trackerData.ApplyModifiedPropertiesWithoutUndo();
                var bodyData = new SerializedObject(binding.MarrowBody);
                SetObjectArray(bodyData, "_trackers", new UnityEngine.Object[] { binding.ProfileTracker });
                bodyData.ApplyModifiedPropertiesWithoutUndo();
            }
            else
            {
                binding.ProfileHost = RequireOnlyComponent(binding.Bridge.gameObject, hostType, binding.PropertyName + " InteractableHost");
                binding.ProfileGrip = RequireOnlyComponent(binding.Bridge.gameObject, gripTypes.GenericGrip, binding.PropertyName + " GenericGrip");
                Transform tracker = RequireDirectChild(binding.Bridge, ProfileTrackerName(binding));
                binding.ProfileTracker = RequireOnlyComponent(tracker.gameObject, trackerType, binding.PropertyName + " Tracker");
                binding.ProfileTrackerBox = RequireOnlySecondaryMotionComponent<BoxCollider>(tracker, binding.PropertyName + " tracker box");
            }
            ValidateProfileLocalGrip(outputRoot, entity, binding);
        }

        static void ValidateProfileLocalGrip(GameObject outputRoot, Component entity, SecondaryMotionBinding binding)
        {
            Bounds bounds = ProfileContactBounds(binding);
            GripTypes gripTypes = GripTypes.Resolve();
            var settings = RequireGripSettings(gripTypes);
            Transform center = RequireDirectChild(binding.Bridge, "SecondaryGripCenter");
            ValidateTargetTransform(center, bounds.center, Quaternion.identity, binding.PropertyName + " secondary grip center");
            ValidateGripCommon(binding.ProfileGrip, settings.GenericGripPose, center, Vector3.zero, Vector3.zero,
                Mathf.Min(bounds.extents.x, Mathf.Min(bounds.extents.y, bounds.extents.z)), binding.ProfileColliders);
            var host = new SerializedObject(binding.ProfileHost);
            SerializedProperty controller = Require(host, "<VirtualController>k__BackingField");
            SerializedProperty defaults = RequireRelative(controller, "defaultSettings");
            SerializedProperty overridePose = RequireRelative(controller, "overrideVCTransform");
            if (binding.ProfileHost.transform != binding.Bridge || !(binding.ProfileHost is Behaviour behaviour) || !behaviour.enabled
                || Require(host, "marrowEntity").objectReferenceValue != entity || Require(host, "manager").objectReferenceValue != null
                || Require(host, "ignoreBodyOnGrab").intValue != 0 || Require(host, "<IsStatic>k__BackingField").intValue != 0
                || !NearSecondaryMotion(RequireRelative(defaults, "lookRotationWeight").floatValue, 1f)
                || !NearSecondaryMotion(RequireRelative(defaults, "handTwistWeight").floatValue, 0.5f)
                || !NearSecondaryMotion(RequireRelative(defaults, "handSwingWeight").floatValue, 1f)
                || !NearSecondaryMotion(RequireRelative(defaults, "positionWeight").floatValue, 0.5f)
                || !NearSecondaryMotion(RequireRelative(defaults, "jointSwingLimit").floatValue, 90f)
                || !NearSecondaryMotion(RequireRelative(defaults, "jointTwistLimit").floatValue, 90f)
                || !NearSecondaryMotion(RequireRelative(overridePose, "position").vector3Value, Vector3.zero)
                || Quaternion.Angle(RequireRelative(overridePose, "rotation").quaternionValue, Quaternion.identity) > 0.001f
                || RequireRelative(defaults, "autoTargetUpdatePrimary").boolValue || RequireRelative(defaults, "dynamicHandDistanceWeights").boolValue)
                throw new InvalidOperationException(binding.PropertyName + ": localized interactable host settings/ownership changed.");
            var tracker = new SerializedObject(binding.ProfileTracker);
            var body = new SerializedObject(binding.MarrowBody);
            SerializedProperty bodyTrackers = Require(body, "_trackers");
            if (binding.Bridge.gameObject.layer != NativeBodyLayer || binding.ProfileTracker.gameObject.layer != NativeTrackerLayer
                || binding.ProfileTracker.transform.parent != binding.Bridge || binding.ProfileTracker.transform.name != ProfileTrackerName(binding)
                || !NearSecondaryMotion(binding.ProfileTracker.transform.localPosition, Vector3.zero)
                || Quaternion.Angle(binding.ProfileTracker.transform.localRotation, Quaternion.identity) > 0.001f
                || !NearSecondaryMotion(binding.ProfileTracker.transform.localScale, Vector3.one)
                || !binding.ProfileTrackerBox.enabled || binding.ProfileTrackerBox.isTrigger
                || !NearSecondaryMotion(binding.ProfileTrackerBox.center, bounds.center) || !NearSecondaryMotion(binding.ProfileTrackerBox.size, bounds.size)
                || Require(tracker, "_entity").objectReferenceValue != entity || Require(tracker, "_body").objectReferenceValue != binding.MarrowBody
                || Require(tracker, "_collider").objectReferenceValue != binding.ProfileColliders[0]
                || bodyTrackers.arraySize != 1 || bodyTrackers.GetArrayElementAtIndex(0).objectReferenceValue != binding.ProfileTracker)
                throw new InvalidOperationException(binding.PropertyName + ": localized Entity tracker/body/contact binding changed.");
        }
    }
}
