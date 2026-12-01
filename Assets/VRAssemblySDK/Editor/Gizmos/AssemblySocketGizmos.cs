using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor.Gizmos
{
    /// <summary>
    /// Draws enhanced Scene view gizmos for all AssemblySocket components.
    ///
    /// Phase 4 additions over the basic OnDrawGizmos in AssemblySocket:
    ///   - Coloured disc on the snap plane (shows accepted face orientation)
    ///   - Arrow gizmo pointing along the socket's forward axis (insertion direction)
    ///   - Dashed sphere showing the configured snap distance radius
    ///   - SocketID label rendered near the socket
    ///   - Colour coding: unoccupied cyan → occupied green → disabled grey
    ///
    /// Uses DrawGizmo attribute to run from a separate Editor class so that
    /// gizmo drawing logic never enters a player build.
    /// </summary>
    public static class AssemblySocketGizmos
    {
        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected | GizmoType.Pickable)]
        private static void DrawSocketGizmo(AssemblySocket socket, GizmoType type)
        {
            if (socket == null) return;

            // Respect global gizmo toggle
            if (VRAssemblySDKSettings.Instance != null
                && !VRAssemblySDKSettings.Instance.showDebugGizmos)
                return;

            var settings = VRAssemblySDKSettings.Instance;
            float snapDist = settings != null ? settings.defaultSnapDistance : 0.05f;

            Transform snapT = socket.SnapTransform != null
                ? socket.SnapTransform
                : socket.transform;

            bool selected = (type & GizmoType.Selected) != 0;

            // ── Colour ────────────────────────────────────────────────────
            Color col = socket.IsOccupied  ? new Color(0.1f, 0.9f, 0.2f)
                      : socket.IsEnabled   ? new Color(0.2f, 0.8f, 1.0f)
                      : new Color(0.5f, 0.5f, 0.5f);

            // ── Snap disc (face orientation) ───────────────────────────────
            UnityEditor.Handles.color = new Color(col.r, col.g, col.b, selected ? 0.35f : 0.15f);
            UnityEditor.Handles.DrawSolidDisc(
                snapT.position,
                snapT.forward,
                snapDist * 0.6f);

            // ── Snap distance ring ─────────────────────────────────────────
            UnityEditor.Handles.color = new Color(col.r, col.g, col.b, selected ? 0.8f : 0.4f);
            UnityEditor.Handles.DrawWireDisc(snapT.position, snapT.forward, snapDist);

            // ── Insertion arrow ────────────────────────────────────────────
            float arrowLen = snapDist * 1.6f;
            UnityEditor.Handles.DrawLine(
                snapT.position,
                snapT.position + snapT.forward * arrowLen,
                selected ? 2f : 1f);

            // Arrowhead
            Vector3 tip = snapT.position + snapT.forward * arrowLen;
            float headSize = arrowLen * 0.25f;
            UnityEditor.Handles.ConeHandleCap(
                0, tip, Quaternion.LookRotation(snapT.forward),
                headSize,
                EventType.Repaint);

            // ── Wire box (central marker) ──────────────────────────────────
            UnityEditor.Handles.color = col;
            var cubeSize = Vector3.one * 0.018f;
            UnityEditor.Handles.DrawWireCube(snapT.position, cubeSize);

            // ── Socket ID label (only when selected or nearby camera) ──────
            if (selected)
            {
                GUIStyle labelStyle = new GUIStyle
                {
                    fontSize  = 11,
                    fontStyle = FontStyle.Bold,
                    normal    = { textColor = col }
                };
                UnityEditor.Handles.Label(
                    snapT.position + Vector3.up * 0.04f,
                    socket.SocketID,
                    labelStyle);

                // Show accepts label
                if (!string.IsNullOrEmpty(socket.AcceptsPartID))
                {
                    GUIStyle subStyle = new GUIStyle
                    {
                        fontSize = 10,
                        normal   = { textColor = new Color(col.r, col.g, col.b, 0.7f) }
                    };
                    UnityEditor.Handles.Label(
                        snapT.position + Vector3.up * 0.065f,
                        $"accepts: {socket.AcceptsPartID}",
                        subStyle);
                }
            }
        }
    }
}
