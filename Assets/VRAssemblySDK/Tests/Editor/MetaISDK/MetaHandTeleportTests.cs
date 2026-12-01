using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Oculus.Interaction.Input;
using Oculus.Interaction.Locomotion;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using VRAssemblySDK.Editor.MetaISDK;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The "Meta Hand Teleport on XRI Floors" menu: every XRI TeleportationArea floor gets a Meta teleport target bound
    /// to its own collider, a re-run doesn't duplicate, and it refuses to run without the rig (which would make
    /// Meta's wizard create a stray locomotor). Runs Meta's real teleport Quick Action.
    /// </summary>
    public class MetaHandTeleportTests
    {
        private HashSet<GameObject> _rootsBefore;

        [SetUp]
        public void SetUp() => _rootsBefore = new HashSet<GameObject>(SceneManager.GetActiveScene().GetRootGameObjects());

        // Destroy EVERYTHING the test or Meta's wizard added at the root, and drop its Undo history first — otherwise
        // the Test Framework's post-run undo replays it against a gone test scene ("targetScene != nullptr").
        [TearDown]
        public void TearDown()
        {
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects().Where(r => !_rootsBefore.Contains(r)))
            {
                foreach (var c in root.GetComponentsInChildren<Component>(includeInactive: true))
                {
                    Undo.ClearUndo(c);
                    Undo.ClearUndo(c.gameObject);
                }
                Object.DestroyImmediate(root);
            }
        }

        // Stand-in for the rig: what the menu and Meta's wizard look for (OVRCameraRigRef, a locomotor to reuse).
        private static void Rig()
        {
            var rig = new GameObject("Rig");
            rig.AddComponent<OVRCameraRigRef>();
            new GameObject("PlayerController").AddComponent<FirstPersonLocomotor>().transform.SetParent(rig.transform);
        }

        private static GameObject XriFloor(string name = "Floor")
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);   // comes with a solid MeshCollider
            floor.name = name;
            floor.AddComponent<TeleportationArea>();
            return floor;
        }

        private static List<TeleportInteractable> MetaTargets(GameObject go) =>
            go.transform.Cast<Transform>().Select(c => c.GetComponent<TeleportInteractable>()).Where(t => t != null).ToList();

        private static Collider SurfaceColliderOf(TeleportInteractable target)
        {
            var surface = new SerializedObject(target).FindProperty("_surface").objectReferenceValue;
            return surface == null ? null : new SerializedObject(surface).FindProperty("_collider").objectReferenceValue as Collider;
        }

        [Test]
        public void WithoutTheRig_RefusesAndChangesNothing()
        {
            var floor = XriFloor();

            var report = MetaHandTeleport.MirrorXriTeleportAreas();

            StringAssert.Contains("Meta Hands Rig", report[0]);
            Assert.IsEmpty(MetaTargets(floor));
        }

        [Test]
        public void XriFloor_GetsAMetaTarget_BoundToItsOwnCollider()
        {
            Rig();
            var floor = XriFloor();

            MetaHandTeleport.MirrorXriTeleportAreas();

            var targets = MetaTargets(floor);
            Assert.AreEqual(1, targets.Count);
            Assert.AreSame(floor.GetComponent<Collider>(), SurfaceColliderOf(targets[0]),
                           "lands on THIS floor's collider — not an infinite plane");
            Assert.IsNotNull(floor.GetComponent<TeleportationArea>(), "the XRI area stays, for builds without Meta");
        }

        [Test]
        public void RunTwice_DoesNotDuplicate()
        {
            Rig();
            var floor = XriFloor();

            MetaHandTeleport.MirrorXriTeleportAreas();
            var report = MetaHandTeleport.MirrorXriTeleportAreas();

            Assert.AreEqual(1, MetaTargets(floor).Count);
            StringAssert.Contains("0 Meta target(s) added, 1 already present", report[0]);
        }

        [Test]
        public void TriggerColliders_AreNotMadeTeleportable()
        {
            Rig();
            var floor = XriFloor();
            var volume = new GameObject("TriggerVolume");
            volume.transform.SetParent(floor.transform);
            volume.AddComponent<BoxCollider>().isTrigger = true;

            MetaHandTeleport.MirrorXriTeleportAreas();

            Assert.IsEmpty(MetaTargets(volume));
            Assert.AreEqual(1, MetaTargets(floor).Count);
        }
    }
}
