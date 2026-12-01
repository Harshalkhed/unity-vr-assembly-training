namespace VRAssemblySDK.Interfaces
{
    /// <summary>
    /// Abstracts save/load so implementations can target file system,
    /// cloud, or a training LMS without changing runtime logic.
    /// </summary>
    public interface IAssemblySaveLoad
    {
        bool SaveSession(AssemblySessionData sessionID);
        AssemblySessionData LoadSession(string sessionID);
        bool DeleteSession(string sessionID);
        bool HasSave(string sessionID);
    }
}
