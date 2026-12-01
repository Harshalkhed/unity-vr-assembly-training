using System.Runtime.CompilerServices;

// Lets the EditMode test assembly reach internal wiring (view fields, subscribe
// hooks) without widening the public API.
[assembly: InternalsVisibleTo("VRAssemblySDK.Tests.Editor")]
