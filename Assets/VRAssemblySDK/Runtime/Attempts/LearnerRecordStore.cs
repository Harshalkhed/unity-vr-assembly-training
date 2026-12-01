using System.IO;

namespace VRAssemblySDK.Attempts
{
    /// <summary>
    /// Minimal file-based persistence for an <see cref="InstructorSignOff"/> — a sign-off is host/LMS-identity
    /// data (who signed, when), so this is deliberately NOT a full learner-record database: it is the local
    /// fallback an adapter-less project can use, same posture as <see cref="AttemptRecord"/>'s JSON Lines files.
    /// A real LMS integration should replace this with its own identity-backed store behind an adapter
    /// (CLAUDE.md: "keep vendor-specific identity... code behind adapters").
    /// </summary>
    public static class LearnerRecordStore
    {
        /// <summary>Stable file name for one learner/assembly pair's sign-off, safe for any filesystem.</summary>
        public static string SignOffFileName(string learnerRef, string assemblyID) =>
            $"{Sanitize(learnerRef)}__{Sanitize(assemblyID)}.signoff.json";

        public static void SaveSignOff(string directory, string learnerRef, string assemblyID, InstructorSignOff signOff)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, SignOffFileName(learnerRef, assemblyID));
            File.WriteAllText(path, UnityEngine.JsonUtility.ToJson(signOff, true));
        }

        /// <summary>Null when no sign-off file exists or it could not be read.</summary>
        public static InstructorSignOff LoadSignOff(string directory, string learnerRef, string assemblyID)
        {
            string path = Path.Combine(directory, SignOffFileName(learnerRef, assemblyID));
            if (!File.Exists(path)) return null;
            try { return UnityEngine.JsonUtility.FromJson<InstructorSignOff>(File.ReadAllText(path)); }
            catch (System.Exception) { return null; }
        }

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "_";
            var chars = s.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (System.Array.IndexOf(Path.GetInvalidFileNameChars(), chars[i]) >= 0) chars[i] = '_';
            return new string(chars);
        }
    }
}
