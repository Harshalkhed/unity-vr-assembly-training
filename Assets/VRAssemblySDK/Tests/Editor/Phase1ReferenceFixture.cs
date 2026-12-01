using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Builds the Phase 1 reference scenario data in memory (no scene, no
    /// AssetDatabase writes): Part_A → Socket_A, Part_B → Socket_B, per the
    /// "Reference objects" table in PHASE1_VALIDATION_SLICE.md.
    ///
    /// This is the minimal reference fixture called for by the Phase 1
    /// implementation order (step 2). It covers the data layer only — the
    /// GameObject/scene wiring (colliders + the interaction backend: XRI or Meta hands)
    /// needed to exercise AssemblablePart/AssemblySocket end-to-end is a Unity
    /// Editor/Play Mode concern left for Cursor's scene-level integration pass
    /// (see PHASE1_VALIDATION_SLICE.md's closing note on Play Mode coverage).
    /// </summary>
    internal static class Phase1ReferenceFixture
    {
        public const string AssemblyID = "phase1.reference.assembly";
        public const string SessionID  = "phase1.reference.session";
        public const string PartA_ID   = "part.a";
        public const string PartB_ID   = "part.b";
        public const string SocketA_ID = "socket.a";
        public const string SocketB_ID = "socket.b";

        public static AssemblyPartData CreatePartA() => CreatePart(PartA_ID, "Part A");
        public static AssemblyPartData CreatePartB() => CreatePart(PartB_ID, "Part B");

        private static AssemblyPartData CreatePart(string id, string displayName)
        {
            var data = ScriptableObject.CreateInstance<AssemblyPartData>();
            data.partID      = id;
            data.displayName = displayName;
            data.lockOnSnap  = true;
            return data;
        }

        public static AssemblySocketData CreateSocketA() => CreateSocket(SocketA_ID, "Socket A", PartA_ID);
        public static AssemblySocketData CreateSocketB() => CreateSocket(SocketB_ID, "Socket B", PartB_ID);

        private static AssemblySocketData CreateSocket(string id, string displayName, string acceptsPartID)
        {
            var data = ScriptableObject.CreateInstance<AssemblySocketData>();
            data.socketID      = id;
            data.displayName   = displayName;
            data.acceptsPartID = acceptsPartID;
            return data;
        }

        /// <summary>Ordered mode: Install Part_A into Socket_A, then Part_B into Socket_B.</summary>
        public static AssemblyDefinition CreateOrdered()
        {
            var def = CreateBase();
            def.mode  = AssemblyMode.Ordered;
            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData
                {
                    stepIndex       = 0,
                    action          = StepAction.Install,
                    instruction     = "Install Part A into Socket A.",
                    requiredPartIDs = new List<string> { PartA_ID }
                },
                new AssemblyStepData
                {
                    stepIndex       = 1,
                    action          = StepAction.Install,
                    instruction     = "Install Part B into Socket B.",
                    requiredPartIDs = new List<string> { PartB_ID }
                }
            };
            return def;
        }

        /// <summary>Free-form mode: either part may be installed first.</summary>
        public static AssemblyDefinition CreateFreeForm()
        {
            var def = CreateBase();
            def.mode = AssemblyMode.Free;
            return def;
        }

        private static AssemblyDefinition CreateBase()
        {
            var def = ScriptableObject.CreateInstance<AssemblyDefinition>();
            def.assemblyID  = AssemblyID;
            def.displayName = "Phase 1 Reference Assembly";
            def.parts   = new List<AssemblyPartData>   { CreatePartA(), CreatePartB() };
            def.sockets = new List<AssemblySocketData> { CreateSocketA(), CreateSocketB() };
            return def;
        }
    }
}
