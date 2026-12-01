# VRAssemblySDKSettings Asset

After importing this package, create the settings asset:

1. In the Unity menu bar: **Assets → Create → VR Assembly SDK → SDK Settings**
2. Name it exactly `VRAssemblySDKSettings` (no spaces)
3. Save it to: `Assets/VRAssemblySDK/Resources/VRAssemblySDKSettings.asset`

This asset is loaded at runtime via `Resources.Load<VRAssemblySDKSettings>("VRAssemblySDKSettings")`.
Without it, the SDK will function but gizmos and debug logging will be inactive.
