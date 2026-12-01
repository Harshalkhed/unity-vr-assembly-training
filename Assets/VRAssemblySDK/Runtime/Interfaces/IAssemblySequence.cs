using System.Collections.Generic;

namespace VRAssemblySDK.Interfaces
{
    /// <summary>
    /// Defines the contract for managing ordered or unordered assembly sequences.
    /// Allows the SDK to support both free-form and step-locked training modes.
    /// </summary>
    public interface IAssemblySequence
    {
        string SequenceID { get; }
        bool IsOrdered { get; }
        bool IsComplete { get; }
        int CurrentStepIndex { get; }
        int TotalSteps { get; }

        IReadOnlyList<AssemblyStepData> Steps { get; }

        bool IsStepAvailable(int stepIndex);
        bool TryAdvanceStep(string partID);
        void Reset();
    }
}
