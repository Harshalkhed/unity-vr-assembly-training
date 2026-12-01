using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK.Interfaces
{
    /// <summary>
    /// Validates assembly configurations at editor-time and runtime.
    /// Separating validation into an interface allows swapping strategies
    /// (strict training vs. free exploration mode).
    /// </summary>
    public interface IAssemblyValidator
    {
        ValidationResult Validate(GameObject root);
        ValidationResult ValidatePart(IAssemblable part);
        ValidationResult ValidateSocket(ISocket socket);
        IReadOnlyList<ValidationIssue> GetAllIssues();
    }

    public enum ValidationSeverity { Info, Warning, Error }

    public struct ValidationResult
    {
        public bool IsValid;
        public List<ValidationIssue> Issues;

        public static ValidationResult Success() =>
            new ValidationResult { IsValid = true, Issues = new List<ValidationIssue>() };
    }

    public struct ValidationIssue
    {
        public ValidationSeverity Severity;
        public string Message;
        public Object Context; // The Unity Object the issue relates to
    }
}
