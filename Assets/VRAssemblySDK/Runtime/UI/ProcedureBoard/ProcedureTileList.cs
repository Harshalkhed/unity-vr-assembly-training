using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Scrollable, data-driven list of <see cref="ProcedureTileView"/>s. Tiles
    /// are pooled clones of a template: adding or reordering authored steps only
    /// changes the bound view-model list — no code or scene edits.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Procedure Tile List")]
    public class ProcedureTileList : MonoBehaviour
    {
        [SerializeField] internal ProcedureTileView _tileTemplate;
        [SerializeField] internal RectTransform     _content;
        [SerializeField] internal ScrollRect        _scroll;
        [SerializeField] internal GameObject        _emptyState;

        private readonly List<ProcedureTileView> _tiles = new(8);

        /// <summary>Raised with the step index when a tile is selected.</summary>
        public event Action<int> TileSelected;

        public int TileCount { get; private set; }
        public ProcedureTileView GetTile(int i) => i >= 0 && i < TileCount ? _tiles[i] : null;

        private bool _adopted;

        // Tiles already parented under the content (e.g. an Editor preview saved in
        // the scene) are reused as the pool, so entering Play never duplicates them.
        private void AdoptExistingTiles()
        {
            if (_adopted) return;
            _adopted = true;
            foreach (Transform child in _content)
            {
                var tile = child.GetComponent<ProcedureTileView>();
                if (tile == null || _tiles.Contains(tile)) continue;
                tile.Clicked += HandleTileClicked;
                _tiles.Add(tile);
            }
        }

        /// <summary>Destroys all generated tiles (Editor preview cleanup).</summary>
        public void ClearTiles()
        {
            AdoptExistingTiles();
            foreach (var t in _tiles)
            {
                if (t == null) continue;
                t.Clicked -= HandleTileClicked;
                if (Application.isPlaying) Destroy(t.gameObject); else DestroyImmediate(t.gameObject);
            }
            _tiles.Clear();
            TileCount = 0;
        }

        public void Bind(IReadOnlyList<ProcedureStepViewModel> steps, ProcedureBoardStyleSettings style,
                         int selectedIndex, BoardStringTable strings = null)
        {
            AdoptExistingTiles();
            int count = steps?.Count ?? 0;
            TileCount = count;

            while (_tiles.Count < count) _tiles.Add(CreateTile());

            int activeRow = -1;
            for (int i = 0; i < _tiles.Count; i++)
            {
                bool used = i < count;
                _tiles[i].gameObject.SetActive(used);
                if (!used) continue;

                _tiles[i].Bind(steps[i], style, steps[i].Index == selectedIndex, strings);
                if (steps[i].IsCurrent) activeRow = i;
            }

            ProcedureUI.SetActiveIfChanged(_emptyState, count == 0);
            if (activeRow >= 0) ScrollTo(activeRow, count);
        }

        private ProcedureTileView CreateTile()
        {
            var tile = Instantiate(_tileTemplate, _content);
            tile.name = "Tile";
            tile.Clicked += HandleTileClicked;
            return tile;
        }

        private void HandleTileClicked(int index) => TileSelected?.Invoke(index);

        // Tiles share one height, so the row position maps linearly to the scroll value.
        private void ScrollTo(int row, int count)
        {
            if (_scroll == null || count <= 1) return;
            _scroll.verticalNormalizedPosition = 1f - row / (float)(count - 1);
        }

        private void OnDestroy()
        {
            foreach (var t in _tiles)
                if (t != null) t.Clicked -= HandleTileClicked;
        }
    }
}
