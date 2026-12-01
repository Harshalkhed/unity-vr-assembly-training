using System;
using UnityEngine;
using UnityEngine.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// One row of the procedure list. Pure presentation: binds a
    /// <see cref="ProcedureStepViewModel"/> and reports clicks. State is shown
    /// with colour AND a text badge AND a frame highlight for the current step.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Procedure Tile View")]
    public class ProcedureTileView : MonoBehaviour
    {
        [SerializeField] internal Image  _frame;
        [SerializeField] internal Image  _background;
        [SerializeField] internal Image  _accentBar;
        [SerializeField] internal Image  _icon;
        [SerializeField] internal Text   _number;
        [SerializeField] internal Text   _title;
        [SerializeField] internal Text   _preview;
        [SerializeField] internal Image  _badgeBackground;
        [SerializeField] internal Text   _badge;
        [SerializeField] internal Button _button;

        /// <summary>Raised with the step index when the tile is selected.</summary>
        public event Action<int> Clicked;

        public int  StepIndex { get; private set; } = -1;
        public ProcedureStepState State { get; private set; }
        public string Title => _title != null ? _title.text : string.Empty;
        public string BadgeText => _badge != null ? _badge.text : string.Empty;

        private bool _wired;

        private void OnDestroy() { if (_button != null) _button.onClick.RemoveListener(HandleClick); }

        private void HandleClick() { if (StepIndex >= 0) Clicked?.Invoke(StepIndex); }

        public void Bind(ProcedureStepViewModel vm, ProcedureBoardStyleSettings style, bool selected, BoardStringTable strings = null)
        {
            // Wired here (not Awake) so it is idempotent and works for pooled/cloned tiles.
            if (!_wired && _button != null) { _button.onClick.AddListener(HandleClick); _wired = true; }

            style = ProcedureBoardStyleSettings.Resolve(style);
            StepIndex = vm.Index;
            State     = vm.State;

            Color accent = style.Accent(vm.State);
            bool  dim    = vm.State == ProcedureStepState.Unavailable;
            Color text   = dim ? style.TextSecondary : style.textPrimary;

            _number.text  = vm.Number.ToString("00");
            _title.text   = vm.Title;
            _preview.text = vm.Preview;
            _badge.text   = ProcedureText.Badge(vm.State, strings);

            _number.color  = vm.IsCurrent ? accent : style.TextSecondary;
            _title.color   = text;
            _preview.color = style.TextSecondary;
            _badge.color   = vm.IsLocked ? style.TextSecondary : style.Panel;
            _badgeBackground.color = vm.IsLocked ? style.PanelRaised : accent;

            _accentBar.color  = accent;
            _background.color = vm.IsCurrent ? style.PanelRaised : style.Panel;
            // Frame: bright for the current step, subtle border for the rest, extra
            // emphasis when the learner has manually focused this tile.
            _frame.color = vm.IsCurrent ? accent
                         : selected     ? style.focusCyan
                                        : style.Border;

            bool hasIcon = vm.Icon != null;
            _icon.sprite  = vm.Icon;
            _icon.enabled = hasIcon;
        }
    }
}
