using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Alignment;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Debug
{
    /// <summary>
    /// On-screen debug HUD that displays live alignment scores for parts
    /// currently in HoveringSocket or Snapping state.
    ///
    /// Rendered via Unity's legacy OnGUI (no UGUI dependency). Designed for
    /// development/QA use only — strip from production builds via:
    ///   #if DEVELOPMENT_BUILD || UNITY_EDITOR
    ///
    /// The HUD shows:
    ///   - Part ID
    ///   - Raw position score (0–1)
    ///   - Raw rotation score (0–1)
    ///   - Combined weighted score (0–1) with colour (red → yellow → green)
    ///   - Snap threshold indicator
    /// </summary>
    public class SnapScoreHUD : MonoBehaviour
    {
#if DEVELOPMENT_BUILD || UNITY_EDITOR

        // ── Inspector ──────────────────────────────────────────────────────

        [Header("References")]
        [SerializeField] private RuntimeAlignmentSolver _solver;

        [Header("Display")]
        public KeyCode toggleKey    = KeyCode.F11;
        public Rect    hudRect      = new Rect(10, 10, 280, 300);
        public int     fontSize     = 14;

        // ── Internal ───────────────────────────────────────────────────────

        private bool _visible = true;

        private struct ScoreRecord
        {
            public string  PartID;
            public float   PosScore;
            public float   RotScore;
            public float   Combined;
            public Vector3 SocketPos;
        }

        private readonly List<ScoreRecord> _records = new(4);

        // Populated from state-change events
        private readonly Dictionary<string, (AssemblablePart part, AssemblySocket socket)>
            _hoveringPairs = new(4);

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void OnEnable()
        {
            AssemblablePart.OnAnyStateChanged += HandleStateChanged;
        }

        private void OnDisable()
        {
            AssemblablePart.OnAnyStateChanged -= HandleStateChanged;
            _hoveringPairs.Clear();
        }

        private void Update()
        {
            if (Input.GetKeyDown(toggleKey))
                _visible = !_visible;

            if (!_visible) return;

            _records.Clear();
            foreach (var kv in _hoveringPairs)
            {
                var (part, socket) = kv.Value;
                if (part == null || socket == null) continue;

                float pos = -1f, rot = -1f, combined = -1f;
                if (_solver != null)
                {
                    var snapData = socket.SocketData;
                    float snapDist = snapData != null ? snapData.snapDistance      : 0.05f;
                    float angleTol = snapData != null ? snapData.snapAngleTolerance : 30f;
                    var score = RuntimeAlignmentSolver.ScorePoints(
                        part.transform.position, part.transform.rotation,
                        socket.SnapTransform.position, socket.SnapTransform.rotation,
                        snapDist, angleTol);
                    pos      = score.PositionScore;
                    rot      = score.RotationScore;
                    combined = score.Combined;
                }

                _records.Add(new ScoreRecord
                {
                    PartID    = part.PartID,
                    PosScore  = pos,
                    RotScore  = rot,
                    Combined  = combined,
                    SocketPos = socket.SnapTransform.position
                });
            }
        }

        private void OnGUI()
        {
            if (!_visible) return;

            var style = new GUIStyle(GUI.skin.box)
            {
                fontSize  = fontSize,
                alignment = TextAnchor.UpperLeft
            };

            GUILayout.BeginArea(hudRect, "Snap Scores", style);

            if (_records.Count == 0)
            {
                GUILayout.Label("(No parts in socket range)");
            }
            else
            {
                foreach (var r in _records)
                {
                    Color col = r.Combined < 0f ? Color.gray
                              : r.Combined < 0.4f ? Color.red
                              : r.Combined < 0.7f ? Color.yellow
                              : Color.green;

                    var prevColor = GUI.color;
                    GUI.color = col;
                    GUILayout.Label($"Part: {r.PartID}");
                    GUI.color = prevColor;

                    if (r.PosScore >= 0)
                    {
                        GUILayout.Label($"  Position: {r.PosScore:F3}");
                        GUILayout.Label($"  Rotation: {r.RotScore:F3}");
                        GUILayout.Label($"  Combined: {r.Combined:F3}");
                    }
                    else
                    {
                        GUILayout.Label("  (no solver assigned)");
                    }

                    GUILayout.Space(4);
                }
            }

            GUILayout.Label($"Toggle: {toggleKey}");
            GUILayout.EndArea();
        }

        // ── Internal helpers ───────────────────────────────────────────────

        private void HandleStateChanged(
            AssemblablePart part,
            AssemblyPartState previous,
            AssemblyPartState next)
        {
            if (next == AssemblyPartState.HoveringSocket || next == AssemblyPartState.Snapping)
            {
                var bridge = part.GetComponent<Visuals.PartInteractionBridge>();
                if (bridge?.PendingSocket != null)
                    _hoveringPairs[part.PartID] = (part, bridge.PendingSocket);
            }
            else
            {
                _hoveringPairs.Remove(part.PartID);
            }
        }
#endif
    }
}
