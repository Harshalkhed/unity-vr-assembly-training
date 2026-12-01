using UnityEngine;

namespace VRAssemblySDK.Interaction.Constraints
{
    // ─────────────────────────────────────────────────────────────────────
    // Constraint type enum
    // ─────────────────────────────────────────────────────────────────────

    public enum ConstraintType
    {
        Free,               // No constraint — full 6-DOF grab
        AxisConstrained,    // Translation locked to one world/local axis
        RotationalOnly,     // Position fixed; rotation free around pivot
        LinearSlide,        // Part slides along a defined axis; no rotation
        Hinge,              // Rotation around a single axis within angle limits
        Screw,              // Coupled rotation + translation (bolt/nut)
        TwoHanded           // Requires two controllers; handled by TwoHandedGrabHandler
    }
}
