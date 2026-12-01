using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK.Production.Optimization
{
    /// <summary>
    /// Phase 5 — Assembly Object Pool
    ///
    /// Generic, type-safe object pool for MonoBehaviour components.
    /// Used to pool:
    ///   - Ghost mesh roots (Phase 4 — already uses a manual queue; this replaces it)
    ///   - Snap guide root GameObjects
    ///   - VFX instances spawned at snap events
    ///   - Any SDK-spawned temporary GameObjects
    ///
    /// Design:
    ///   - Pool is pre-warmed on Start with an optional initial capacity.
    ///   - Acquired objects have their root activated; returned objects are
    ///     deactivated and re-parented to the pool root (keeps Hierarchy clean).
    ///   - Growth is unbounded — if the pool is exhausted a new instance is created.
    ///   - Provides a high-water mark stat for capacity tuning.
    ///
    /// Usage:
    ///   var pool = AssemblyObjectPool.GetOrCreate(prefab, capacity: 8);
    ///   var go   = pool.Acquire();
    ///   // ... use go ...
    ///   pool.Release(go);
    /// </summary>
    public class AssemblyObjectPool : MonoBehaviour
    {
        // ── Static registry (one pool per prefab) ─────────────────────────

        private static readonly Dictionary<int, AssemblyObjectPool> _registry = new();

        public static AssemblyObjectPool GetOrCreate(GameObject prefab, int initialCapacity = 4)
        {
            int id = prefab.GetInstanceID();
            if (_registry.TryGetValue(id, out var existing))
                return existing;

            var poolGo = new GameObject($"[Pool] {prefab.name}");
            DontDestroyOnLoad(poolGo);

            var pool = poolGo.AddComponent<AssemblyObjectPool>();
            pool._prefab = prefab;
            pool.Prewarm(initialCapacity);

            _registry[id] = pool;
            return pool;
        }

        // ── Instance ──────────────────────────────────────────────────────

        private GameObject _prefab;
        private readonly Queue<GameObject> _available = new(16);
        private int _totalCreated;
        private int _highWaterMark;
        private int _activeCount;

        // ── Public API ────────────────────────────────────────────────────

        public GameObject Acquire()
        {
            GameObject go = _available.Count > 0
                ? _available.Dequeue()
                : CreateInstance();

            go.SetActive(true);
            go.transform.SetParent(null, worldPositionStays: false);

            _activeCount++;
            if (_activeCount > _highWaterMark) _highWaterMark = _activeCount;

            return go;
        }

        public void Release(GameObject go)
        {
            if (go == null) return;

            go.SetActive(false);
            go.transform.SetParent(transform, worldPositionStays: false);
            _available.Enqueue(go);
            _activeCount = Mathf.Max(0, _activeCount - 1);
        }

        public void ReleaseAll()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (Transform child in transform)
            {
                if (child.gameObject.activeSelf)
                    Release(child.gameObject);
            }
        }

        // ── Stats ─────────────────────────────────────────────────────────

        public int TotalCreated   => _totalCreated;
        public int ActiveCount    => _activeCount;
        public int AvailableCount => _available.Count;
        public int HighWaterMark  => _highWaterMark;

        // ── Internal ──────────────────────────────────────────────────────

        private void Prewarm(int count)
        {
            for (int i = 0; i < count; i++)
                _available.Enqueue(CreateInstance());
        }

        private GameObject CreateInstance()
        {
            var go = Instantiate(_prefab, transform);
            go.SetActive(false);
            go.name = $"{_prefab.name}_{_totalCreated++}";
            return go;
        }

        private void OnDestroy()
        {
            if (_prefab != null)
                _registry.Remove(_prefab.GetInstanceID());
        }
    }
}
