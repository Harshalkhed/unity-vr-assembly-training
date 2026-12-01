using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using System;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Stage 6 of the setup pipeline.
    ///
    /// Wires all runtime components onto parts and socket GOs.
    ///
    /// Interaction components follow SetupSettings.InteractionBackend:
    /// Meta Hands (default when the Meta SDK is installed) or XRI.
    ///
    /// PART SETUP
    /// ──────────
    ///   • Rigidbody (mass, interpolation, ContinuousDynamic)
    ///   • Meta Hands: Grabbable + hand grab (Meta Quick Action), SnapInteractor at the
    ///     AttachPoint, ISDKPartBackend — see VRAssemblySDK.Editor.MetaISDK.MetaHandsSetup
    ///   • XRI: XRGrabInteractable (static attach at AttachPoint, kinematic, no throw)
    ///   • AssemblablePart (SDK state machine)
    ///   • Unity tag = "Part_{PartID}" (created if missing) — SocketTagFilter uses this
    ///
    /// SOCKET SETUP
    /// ────────────
    ///   • SnapTransform + XRIAttach children (pose authority + alignment target, all backends)
    ///   • Meta Hands: kinematic Rigidbody + ISDKSocketBackend (+ SnapInteractable)
    ///   • XRI: XRSocketInteractor (hover meshes) + SocketTagFilter (tag filtering)
    ///   • AssemblySocket (SDK session tracking, SnapTransform wiring; filters by
    ///     acceptsPartID on every backend)
    ///   • SocketEvents is NOT wired (legacy; removed if present)
    ///
    /// TAG APPROACH (from VRAssemblyFactory)
    /// ──────────────────────────────────────
    ///   Each part gets a unique tag "Part_{PartID}". The socket's SocketTagFilter
    ///   is told to accept that tag. This is the correct XRI way to filter snapping
    ///   without touching interaction layer masks.
    /// </summary>
    public static class AssemblyDefinitionBuilder
    {
        // Materials shipped with VRAssemblyFactory — loaded from the project if present
        private const string HoverMatPath    = "Assets/VRAssemblyFactory/Materials/HoverMat.mat";
        private const string CantHoverMatPath = "Assets/VRAssemblyFactory/Materials/CantHoverMat.mat";

        public static void Build(SetupContext context)
        {
            // Refuse up front rather than half-wiring a scene: Meta wiring lives in an assembly that only exists
            // when the Meta SDK is installed.
            if (context.Settings.AddXRComponents &&
                context.Settings.InteractionBackend == InteractionBackendKind.MetaHands &&
                !InteractionSetup.MetaHandsAvailable)
            {
                context.AddError("Interaction backend is Meta Hands, but the Meta Interaction SDK " +
                                 "(com.meta.xr.sdk.interaction.ovr) is not installed. Install it or choose XRI.");
                return;
            }

            string assemblyID  = context.Settings.AssemblyID;
            string baseFolder  = EnsureFolder(context.Settings.OutputFolderPath, assemblyID);
            string partsFolder = EnsureFolder(baseFolder, "Parts");
            string sockFolder  = EnsureFolder(baseFolder, "Sockets");

            var definition = ScriptableObject.CreateInstance<AssemblyDefinition>();
            definition.assemblyID         = assemblyID;
            definition.displayName        = context.Settings.DisplayName;
            definition.mode               = context.Settings.AssemblyMode;
            definition.globalSnapDistance = context.Settings.SnapDistance;

            foreach (var part in context.Parts)
            {
                var partData   = BuildPartDataAsset(part, context.Settings, partsFolder);
                var socketData = BuildSelfSocketDataAsset(part, context.Settings, sockFolder);

                definition.parts.Add(partData);
                definition.sockets.Add(socketData);

                // Assign unique tag to the part BEFORE wiring socket filter
                string partTag = EnsurePartTag(part);

                WirePartComponents(part, partData, context.Settings);
                WireSelfSocket(part, socketData, context.Settings, partTag);
            }

            // Step generation
            if (context.Settings.AssemblyMode == AssemblyMode.Ordered)
            {
                if (context.Settings.GenerateMaintenanceProcedure)
                {
                    // Maintenance procedure: session starts FULLY ASSEMBLED, the
                    // trainee disassembles in REVERSE part order (last part first
                    // — the "bolt before cover before filter" pattern), then
                    // reinstalls in forward order. E.g. air-filter change:
                    //   Remove bolt → Remove cover → Remove filter →
                    //   Install filter → Install cover → Install bolt
                    definition.startAssembled = true;

                    int idx = 0;
                    for (int i = context.Parts.Count - 1; i >= 0; i--)
                    {
                        definition.steps.Add(new AssemblyStepData
                        {
                            stepIndex       = idx++,
                            action          = StepAction.Remove,
                            instruction     = $"Remove {context.Parts[i].DisplayName}",
                            requiredPartIDs = new List<string> { context.Parts[i].PartID }
                        });
                    }
                    for (int i = 0; i < context.Parts.Count; i++)
                    {
                        definition.steps.Add(new AssemblyStepData
                        {
                            stepIndex       = idx++,
                            action          = StepAction.Install,
                            instruction     = $"Install {context.Parts[i].DisplayName}",
                            requiredPartIDs = new List<string> { context.Parts[i].PartID }
                        });
                    }
                }
                else
                {
                    // Default ordered assembly — one Install step per part.
                    for (int i = 0; i < context.Parts.Count; i++)
                    {
                        definition.steps.Add(new AssemblyStepData
                        {
                            stepIndex       = i,
                            instruction     = $"Place {context.Parts[i].DisplayName}",
                            requiredPartIDs = new List<string> { context.Parts[i].PartID }
                        });
                    }
                }
            }

            string defPath = $"{baseFolder}/{assemblyID}.asset";
            WriteOrUpdateAsset(definition, defPath);
            context.CreatedDefinition = AssetDatabase.LoadAssetAtPath<AssemblyDefinition>(defPath);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            WireSessionManager(context.CreatedDefinition, context);

            context.AddLog(
                $"AssemblyDefinitionBuilder: '{assemblyID}' written to '{baseFolder}'. " +
                $"{context.Parts.Count} parts, {context.Parts.Count} self-sockets.");

            // Also to the Console (the wizard's own log only shows in its window): which backend got wired is the
            // first thing to check when grab doesn't behave as expected.
            UnityEngine.Debug.Log($"[VRAssemblySDK] Setup wizard: '{assemblyID}' — {context.Parts.Count} part(s) + socket(s) wired for " +
                                  (context.Settings.AddXRComponents ? context.Settings.InteractionBackend.ToString() : "no interaction backend (Add XR Components off)") + ".");
        }

        /// <summary>
        /// Ensures the scene has an AssemblySessionManager with the freshly built
        /// definition assigned. Finds an existing one first (only assigning when
        /// its definition slot is empty, to respect manual setups); creates a
        /// "VRAssembly Session Manager" GameObject when none exists. This removes
        /// the most common first-run failure: running the wizard and pressing
        /// Play with no session manager wired ("no AssemblyDefinition assigned").
        /// </summary>
        private static void WireSessionManager(AssemblyDefinition definition, SetupContext context)
        {
            if (definition == null) return;

            var manager = UnityEngine.Object.FindAnyObjectByType<AssemblySessionManager>(
                FindObjectsInactive.Include);

            if (manager == null)
            {
                var go = new GameObject("VRAssembly Session Manager");
                Undo.RegisterCreatedObjectUndo(go, "Create AssemblySessionManager");
                manager = Undo.AddComponent<AssemblySessionManager>(go);

                // Fresh setup → wire the step-guidance stack too, so a first-run
                // scene shows "grab this, place it here" ghosts with zero manual
                // wiring. Existing session managers are left untouched — their
                // owner may have a deliberate setup.
                Undo.AddComponent<Visuals.Ghost.GhostPreviewSystem>(go);
                Undo.AddComponent<Sequence.AssemblyStepGuide>(go);
                Undo.AddComponent<Visuals.Labels.PartLabelSystem>(go);

                context.AddLog("AssemblyDefinitionBuilder: created 'VRAssembly Session Manager' " +
                               "with GhostPreviewSystem + AssemblyStepGuide + PartLabelSystem.");
            }

            var so = new SerializedObject(manager);
            var defProp = so.FindProperty("_definition");
            if (defProp != null && defProp.objectReferenceValue == null)
            {
                defProp.objectReferenceValue = definition;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(manager);
                context.AddLog($"AssemblyDefinitionBuilder: assigned '{definition.assemblyID}' " +
                               "to the scene AssemblySessionManager.");
            }
        }

        // ── Tag management (VRAssemblyFactory pattern) ────────────────────────

        /// <summary>
        /// Ensures a unique "Part_{PartID}" tag exists in TagManager and applies it
        /// to the part root. Returns the tag string.
        /// </summary>
        private static string EnsurePartTag(ParsedPartInfo part)
        {
            string tag = $"Part_{part.PartID}";

            // Add to TagManager if missing
            var tagManager = new SerializedObject(
                AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var tagsProp = tagManager.FindProperty("tags");

            bool found = false;
            for (int i = 0; i < tagsProp.arraySize; i++)
            {
                if (tagsProp.GetArrayElementAtIndex(i).stringValue == tag)
                { found = true; break; }
            }

            if (!found)
            {
                tagsProp.InsertArrayElementAtIndex(tagsProp.arraySize);
                tagsProp.GetArrayElementAtIndex(tagsProp.arraySize - 1).stringValue = tag;
                tagManager.ApplyModifiedProperties();
            }

            // Apply tag to the part root
            part.Root.gameObject.tag = tag;
            EditorUtility.SetDirty(part.Root.gameObject);

            return tag;
        }

        // ── Asset builders ────────────────────────────────────────────────────

        private static AssemblyPartData BuildPartDataAsset(
            ParsedPartInfo part, SetupSettings settings, string folder)
        {
            var data             = ScriptableObject.CreateInstance<AssemblyPartData>();
            data.partID          = part.PartID;
            data.displayName     = part.DisplayName;
            data.lockOnSnap      = settings.LockOnSnap;
            data.snapDistanceOverride = settings.SnapDistance;

            string path = $"{folder}/{part.PartID}.asset";
            WriteOrUpdateAsset(data, path);
            return AssetDatabase.LoadAssetAtPath<AssemblyPartData>(path);
        }

        private static AssemblySocketData BuildSelfSocketDataAsset(
            ParsedPartInfo part, SetupSettings settings, string folder)
        {
            string socketID      = $"Socket_{part.PartID}";
            var    data          = ScriptableObject.CreateInstance<AssemblySocketData>();
            data.socketID        = socketID;
            data.acceptsPartID   = part.PartID;
            data.snapDistance    = settings.SnapDistance;

            string path = $"{folder}/{socketID}.asset";
            WriteOrUpdateAsset(data, path);
            return AssetDatabase.LoadAssetAtPath<AssemblySocketData>(path);
        }

        // ── Scene wiring: part ────────────────────────────────────────────────

        private static void WirePartComponents(
            ParsedPartInfo part, AssemblyPartData partData, SetupSettings settings)
        {
            GameObject go = part.Root.gameObject;

            // ── Rigidbody ────────────────────────────────────────────────────
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = Undo.AddComponent<Rigidbody>(go);

            float mass = VRAssemblySDKSettings.Instance != null
                       ? VRAssemblySDKSettings.Instance.rigidbodyDefaultMass : 1f;

            rb.mass                   = mass;
            rb.linearDamping          = 1f;    // from VRAssemblyFactory AttachablePart prefab
            rb.angularDamping         = 10f;   // reduces wobble on grab
            rb.interpolation          = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.isKinematic            = settings.StartKinematic;
            rb.useGravity             = false; // assembly parts hold position when released;
                                               // AssemblablePart restores this authored value
                                               // (not a hardcoded 'true') on unlock
            EditorUtility.SetDirty(rb);

            // ── Meta hands ───────────────────────────────────────────────────
            // XRI components a previous XRI run added are left in place: the Meta backend takes precedence over
            // them at runtime, and a build without the Meta SDK (desktop/WebXR) falls back to them automatically.
            if (settings.AddXRComponents && settings.InteractionBackend == InteractionBackendKind.MetaHands)
            {
                InteractionSetup.MetaHands.WirePart(go, EnsureAttachPoint(part));
            }

            // ── XRGrabInteractable ───────────────────────────────────────────
            if (settings.AddXRComponents && settings.InteractionBackend == InteractionBackendKind.XRI)
            {
                // A non-XRI backend already on the part (e.g. from a Meta run) wins at runtime — say so rather
                // than leave the author wondering why XRI grab "does nothing".
                var other = go.GetComponent<VRAssemblySDK.Interaction.Backend.IPartInteractor>();
                if (other != null)
                    UnityEngine.Debug.LogWarning($"[VRAssemblySDK] Part '{part.PartID}' already has the " +
                        $"{other.GetType().Name} backend, which takes precedence over the XRI grab being added. " +
                        "Remove it to use XRI.", go);

                var grab = go.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
                if (grab == null)
                    grab = Undo.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>(go);

                // ── Grab configuration: DETERMINISTIC attach ─────────────────
                // useDynamicAttach = false is deliberate. With dynamic attach,
                // XRI creates the attach transform at the point where the hand
                // grabbed — and the XRSocketInteractor hover ghost aligns THAT
                // to the socket's XRIAttach, drawing the preview offset by
                // (grab point − mesh centre), different on every grab. With a
                // static AttachPoint (mesh-bounds centre) the chain is exact:
                //     hand grip pose = ghost pose = ease-in pose = final pose.
                //
                // movementType = Kinematic (not VelocityTracking): assembly parts
                // are authored gravity-off and start kinematic; velocity tracking
                // cannot move a kinematic body and fights the snap lock, while
                // kinematic movement (MovePosition) drives it precisely.
                grab.useDynamicAttach     = false;
                grab.matchAttachPosition  = true;
                grab.matchAttachRotation  = true;
                grab.attachEaseInTime     = 0.15f; // brief ease avoids grab "teleport" feel
                grab.throwOnDetach        = false; // parts shouldn't fly
                grab.movementType = UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType.Kinematic;

                // AttachPoint at bounds centre (for non-dynamic fallback)
                Transform attachPt = EnsureAttachPoint(part);
                grab.attachTransform = attachPt;

                EditorUtility.SetDirty(grab);
            }

            // ── AssemblablePart ──────────────────────────────────────────────
            var assembler = go.GetComponent<AssemblablePart>();
            if (assembler == null) assembler = Undo.AddComponent<AssemblablePart>(go);

            var soAssembler = new SerializedObject(assembler);
            soAssembler.FindProperty("_partData").objectReferenceValue = partData;
            soAssembler.ApplyModifiedProperties();
            EditorUtility.SetDirty(assembler);
        }

        // ── Scene wiring: self-socket ─────────────────────────────────────────

        private static void WireSelfSocket(
            ParsedPartInfo part, AssemblySocketData socketData,
            SetupSettings settings, string partTag)
        {
            GameObject socketGO = part.SocketGameObject;
            if (socketGO == null)
            {
                UnityEngine.Debug.LogError(
                    $"[VRAssemblySDK] No SocketGameObject for '{part.Root.name}'. " +
                    "ColliderGenerator must run first.");
                return;
            }

            // ── SnapTransform ────────────────────────────────────────────────
            Transform snapT = socketGO.transform.Find("SnapTransform");
            if (snapT == null)
            {
                var snapGO = new GameObject("SnapTransform");
                Undo.RegisterCreatedObjectUndo(snapGO, "Create SnapTransform");
                snapGO.transform.SetParent(socketGO.transform, worldPositionStays: false);
                snapGO.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                snapT = snapGO.transform;
            }

            // ── Attach target (hover ghost + ease-in alignment) ──────────────
            // Named "XRIAttach" for history; AssemblySocket hands it to whichever backend is in use (the Meta
            // socket backend uses it as the snap pose), so it is needed on every backend.
            // XRI aligns the interactable's attachTransform to the socket's
            // attachTransform. The part's attachTransform is its AttachPoint
            // (mesh-bounds centre), but SnapTransform is the authored PIVOT pose.
            // FBX pivots are frequently far from the mesh centre, so pointing the
            // socket's XRI attach at SnapTransform draws the hover ghost (and eases
            // the part in) offset by exactly (pivot − centre) — the "socket doesn't
            // match the model origin" symptom.
            //
            // Fix: a dedicated "XRIAttach" child placed at the part's AttachPoint
            // pose AS AUTHORED. Aligning centre→centre lands the part precisely on
            // its authored pose. AssemblySocket.AcceptPart still finalises the pose
            // from SnapTransform (pivot), and both targets now agree.
            Transform xriAttach = socketGO.transform.Find("XRIAttach");
            if (xriAttach == null)
            {
                var xriGO = new GameObject("XRIAttach");
                Undo.RegisterCreatedObjectUndo(xriGO, "Create XRIAttach");
                xriGO.transform.SetParent(socketGO.transform, worldPositionStays: false);
                xriAttach = xriGO.transform;
            }

            Transform partAttachPt = part.Root.Find("AttachPoint");
            if (partAttachPt != null)
                xriAttach.SetPositionAndRotation(partAttachPt.position, partAttachPt.rotation);
            else
                // Fallback: mesh-bounds centre with the part's authored rotation
                xriAttach.SetPositionAndRotation(part.WorldBounds.center, part.Root.rotation);

            if (settings.InteractionBackend == InteractionBackendKind.XRI)
                WireXriSocket(socketGO, xriAttach, partTag);

            // ── SocketEvents intentionally NOT wired ─────────────────────────
            // The legacy VRAssemblyFactory joint-locking path (SocketEvents +
            // ConfigurableJoint) duplicates AssemblySocket.AcceptPart, which
            // already parents the part to SnapTransform and locks it. Running
            // both double-locks the part and demands a Rigidbody on the assembly
            // root ("parent has no Rigidbody" warning). Factory-paradigm users
            // can still add SocketEvents manually; the SDK pipeline uses the
            // AssemblySocket path exclusively.
            var legacyEvents = socketGO.GetComponent<SocketEvents>();
            if (legacyEvents != null)
                Undo.DestroyObjectImmediate(legacyEvents); // clean up prior runs

            // ── AssemblySocket (SDK session tracking) ────────────────────────
            var socket = socketGO.GetComponent<AssemblySocket>();
            if (socket == null) socket = Undo.AddComponent<AssemblySocket>(socketGO);

            var so = new SerializedObject(socket);
            so.FindProperty("_socketData").objectReferenceValue    = socketData;
            so.FindProperty("_snapTransform").objectReferenceValue = snapT;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(socket);

            // Part-ID filtering on Meta comes from socketData.acceptsPartID via AssemblySocket.CanAccept — the XRI
            // SocketTagFilter (WireXriSocket) is never consulted by Meta's snap.
            if (settings.AddXRComponents && settings.InteractionBackend == InteractionBackendKind.MetaHands)
                InteractionSetup.MetaHands.WireSocket(socketGO);

            EditorUtility.SetDirty(socketGO);
        }

        private static void WireXriSocket(GameObject socketGO, Transform xriAttach, string partTag)
        {
            var socketInteractor = socketGO.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>();
            if (socketInteractor == null)
                socketInteractor = Undo.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>(socketGO);

            socketInteractor.attachTransform = xriAttach;
            socketInteractor.socketActive    = true;
            socketInteractor.recycleDelayTime = 1f;

            // Socket must NEVER rescale the attached part — position/rotation
            // alignment only. Set via serialized property (enum index 0 = None)
            // so this compiles across XRI versions regardless of enum namespace.
            var soScale = new SerializedObject(socketInteractor);
            var scaleModeProp = soScale.FindProperty("m_SocketScaleMode");
            if (scaleModeProp != null)
            {
                scaleModeProp.enumValueIndex = 0; // SocketScaleMode.None
                soScale.ApplyModifiedProperties();
            }

            // Hover mesh materials from VRAssemblyFactory if available
            socketInteractor.showInteractableHoverMeshes = true;
            var hoverMat    = AssetDatabase.LoadAssetAtPath<Material>(HoverMatPath);
            var cantHoverMat = AssetDatabase.LoadAssetAtPath<Material>(CantHoverMatPath);
            if (hoverMat != null)    socketInteractor.interactableHoverMeshMaterial    = hoverMat;
            if (cantHoverMat != null) socketInteractor.interactableCantHoverMeshMaterial = cantHoverMat;

            // Wire SocketTagFilter as both select and hover filter
            var tagFilter = socketGO.GetComponent<SocketTagFilter>();
            if (tagFilter == null) tagFilter = Undo.AddComponent<SocketTagFilter>(socketGO);

            tagFilter.targetTags.Clear();
            tagFilter.targetTags.Add(partTag);

            // Register as XRI filters (survives prefab/scene reload)
            var soInteractor = new SerializedObject(socketInteractor);
            SetFilterList(soInteractor, "m_StartingHoverFilters",   tagFilter);
            SetFilterList(soInteractor, "m_StartingSelectFilters",  tagFilter);
            soInteractor.ApplyModifiedProperties();
            EditorUtility.SetDirty(socketInteractor);
        }

        // Wires a MonoBehaviour as a serialized XRI filter reference
        private static void SetFilterList(SerializedObject so, string propName, MonoBehaviour filter)
        {
            var prop = so.FindProperty(propName);
            if (prop == null) return;
            prop.ClearArray();
            prop.InsertArrayElementAtIndex(0);
            prop.GetArrayElementAtIndex(0).objectReferenceValue = filter;
        }

        // ── AttachPoint helper ────────────────────────────────────────────────

        private static Transform EnsureAttachPoint(ParsedPartInfo part)
        {
            const string AttachPointName = "AttachPoint";
            Transform existing = part.Root.Find(AttachPointName);
            if (existing != null)
            {
                // Refresh on re-runs: an AttachPoint created before a bounds fix
                // (or after mesh edits) carries a stale centre — and the socket's
                // XRIAttach + hover ghost inherit whatever is here.
                existing.SetLocalPositionAndRotation(part.LocalBounds.center, Quaternion.identity);
                return existing;
            }

            var go = new GameObject(AttachPointName);
            Undo.RegisterCreatedObjectUndo(go, $"Create AttachPoint [{part.PartID}]");

            Transform t = go.transform;
            t.SetParent(part.Root, worldPositionStays: false);
            t.SetLocalPositionAndRotation(part.LocalBounds.center, Quaternion.identity);
            t.localScale = Vector3.one;
            return t;
        }

        // ── AssetDatabase helpers ─────────────────────────────────────────────

        private static string EnsureFolder(string parent, string child)
        {
            string full = $"{parent}/{child}";
            if (!AssetDatabase.IsValidFolder(full))
                AssetDatabase.CreateFolder(parent, child);
            return full;
        }

        private static void WriteOrUpdateAsset(ScriptableObject obj, string assetPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(obj, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(obj);
            }
            else
            {
                AssetDatabase.CreateAsset(obj, assetPath);
            }
        }
    }
}
