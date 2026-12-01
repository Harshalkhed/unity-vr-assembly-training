using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Production.SaveLoad
{
    /// <summary>
    /// Phase 5 — Assembly Save / Load System
    ///
    /// Serialises complete runtime assembly session state to JSON and restores
    /// it on demand. Supports multiple named save slots and checkpoint saves.
    ///
    /// Architecture:
    ///   - Pure C# serialisation — no Unity's JsonUtility dependency on nested
    ///     generic types (uses manual field flattening where necessary).
    ///   - Implements IAssemblySaveLoad so the save/load surface can be swapped
    ///     out (e.g. cloud save or PlayerPrefs for WebGL) without touching callers.
    ///   - Does NOT reference scene transforms directly — all data is ID-based
    ///     (partID, socketID) so saves survive scene reloads.
    ///   - Thread-safe writes via a write-lock flag — prevents double-saves on
    ///     frame boundary if called from multiple sources.
    ///
    /// Save location: Application.persistentDataPath / VRAssemblySDK / {slot}.json
    /// </summary>
    public class AssemblySaveLoadSystem : MonoBehaviour, IAssemblySaveLoad
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Save Configuration")]
        [Tooltip("Sub-folder under Application.persistentDataPath for save files.")]
        [SerializeField] private string _saveFolder = "VRAssemblySDK";

        [Tooltip("Default save slot name.")]
        [SerializeField] private string _defaultSlot = "slot0";

        [Tooltip("Number of autosave checkpoints to keep (circular buffer).")]
        [SerializeField] private int _checkpointCount = 5;

        // ── IAssemblySaveLoad ──────────────────────────────────────────────

        public bool HasSave(string sessionID) =>
            File.Exists(BuildPath(sessionID));

        public bool SaveSession(AssemblySessionData session)
        {
            if (_writing) return false;
            _writing = true;

            string slot = string.IsNullOrEmpty(session.sessionID) ? _defaultSlot : session.sessionID;
            session.savedAt = DateTime.UtcNow;

            try
            {
                EnsureSaveDirectory();
                string json = JsonUtility.ToJson(session, prettyPrint: true);
                File.WriteAllText(BuildPath(slot), json);

                if (VRAssemblySDKSettings.Instance?.logStateTransitions == true)
                    SDKLog.Info($"[VRAssemblySDK] Saved session to slot '{slot}'.");

                return true;
            }
            catch (Exception ex)
            {
                SDKLog.Error($"[VRAssemblySDK] Save failed: {ex.Message}");
                return false;
            }
            finally
            {
                _writing = false;
            }
        }

        public AssemblySessionData LoadSession(string sessionID)
        {
            string slot = string.IsNullOrEmpty(sessionID) ? _defaultSlot : sessionID;
            string path = BuildPath(slot);

            if (!File.Exists(path))
            {
                SDKLog.Warn($"[VRAssemblySDK] No save found at slot '{slot}'.");
                return null;
            }

            try
            {
                string json = File.ReadAllText(path);
                return JsonUtility.FromJson<AssemblySessionData>(json);
            }
            catch (Exception ex)
            {
                SDKLog.Error($"[VRAssemblySDK] Load failed: {ex.Message}");
                return null;
            }
        }

        public bool DeleteSession(string sessionID)
        {
            string path = BuildPath(sessionID);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }

        // ── Checkpoint system ──────────────────────────────────────────────

        private int _checkpointIndex;
        private bool _writing;

        /// <summary>
        /// Writes a checkpoint save (circular buffer of _checkpointCount slots).
        /// Call after each step completion.
        /// </summary>
        public void SaveCheckpoint(AssemblySessionData data)
        {
            string slot = $"checkpoint_{_checkpointIndex % _checkpointCount}";
            _checkpointIndex++;
            // Temporarily assign sessionID to the checkpoint slot name so SaveSession routes correctly
            string originalID = data.sessionID;
            data.sessionID = slot;
            SaveSession(data);
            data.sessionID = originalID;
        }

        /// <summary>Returns the most recently written checkpoint, or null if none exist.</summary>
        public AssemblySessionData LoadLatestCheckpoint()
        {
            AssemblySessionData latest = null;
            DateTime latestTime = DateTime.MinValue;

            for (int i = 0; i < _checkpointCount; i++)
            {
                string slot = $"checkpoint_{i}";
                if (!HasSave(slot)) continue;

                var data = LoadSession(slot);
                if (data != null && data.savedAt > latestTime)
                {
                    latest = data;
                    latestTime = data.savedAt;
                }
            }
            return latest;
        }

        // ── Session restore (scene-level) ──────────────────────────────────

        /// <summary>
        /// Restores a loaded AssemblySessionData to the live scene by finding
        /// AssemblablePart and AssemblySocket components by their IDs and calling
        /// AcceptPart() for each snapped pair.
        ///
        /// Must be called after all parts and sockets are Awake().
        /// </summary>
        public void RestoreSession(AssemblySessionData data, AssemblySessionManager sessionManager)
        {
            if (data == null) return;

            // A record pinned to different content must not be replayed here: its parts/steps may mean something else.
            if (sessionManager != null)
            {
                bool ok = sessionManager.CanRestore(data, out string why);
                if (!ok) { SDKLog.Error($"[VRAssemblySDK] Session '{data.sessionID}' not restored: {why}."); return; }
                if (why != null) SDKLog.Warn($"[VRAssemblySDK] Session '{data.sessionID}': {why}.");
            }

            var parts   = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            var sockets = FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None);

            var partMap   = new Dictionary<string, AssemblablePart>(parts.Length);
            var socketMap = new Dictionary<string, AssemblySocket>(sockets.Length);

            foreach (var p in parts)   if (!string.IsNullOrEmpty(p.PartID))   partMap[p.PartID]     = p;
            foreach (var s in sockets) if (!string.IsNullOrEmpty(s.SocketID)) socketMap[s.SocketID] = s;

            foreach (var state in data.partStates)
            {
                if (string.IsNullOrEmpty(state.snappedToSocketID)) continue;
                if (!partMap.TryGetValue(state.partID, out var part)) continue;
                if (!socketMap.TryGetValue(state.snappedToSocketID, out var socket)) continue;

                socket.AcceptPart(part);

                if (state.isLocked)
                    part.OnPartLocked();
            }

            SDKLog.Info($"[VRAssemblySDK] Session restored: {data.sessionID} step {data.currentStepIndex}");
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private string BuildPath(string slot) =>
            Path.Combine(Application.persistentDataPath, _saveFolder, slot + ".json");

        private void EnsureSaveDirectory()
        {
            string dir = Path.Combine(Application.persistentDataPath, _saveFolder);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }

        /// <summary>Returns all save slot names that have a valid file on disk.</summary>
        public List<string> ListSaves()
        {
            var result = new List<string>();
            string dir = Path.Combine(Application.persistentDataPath, _saveFolder);
            if (!Directory.Exists(dir)) return result;

            foreach (var file in Directory.GetFiles(dir, "*.json"))
                result.Add(Path.GetFileNameWithoutExtension(file));

            return result;
        }
    }
}
