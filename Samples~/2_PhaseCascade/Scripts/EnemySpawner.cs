using System.Collections;
using UnityEngine;
using Sanne.EventBus;

namespace Sample
{

    public class EnemySpawner : MonoBehaviour,
        IEventListener<WaveChangedEvent>,
        IEventListener<GameStateChangedEvent>
    {
        [SerializeField] private Enemy enemyPrefab;
        [SerializeField] private float spawnRadius = 11f;
        [SerializeField] private float spawnInterval = 0.7f;
        [SerializeField] private int   poolCapacity  = 20;
        [SerializeField] private int   poolMaxSize   = 100;

        private ComponentPool<Enemy> _pool;
        private WaitForSeconds       _spawnWait;
        private bool                 _isPlaying;

        private void Awake()
        {
            _pool      = new ComponentPool<Enemy>(enemyPrefab, poolCapacity, poolMaxSize, transform);
            _spawnWait = new WaitForSeconds(spawnInterval);
        }

        private void OnEnable()
        {
            Events.WaveChanged.Subscribe(this);
            Events.GameStateChanged.Subscribe(this);
        }

        private void OnDisable()
        {
            Events.WaveChanged.Unsubscribe(this);
            Events.GameStateChanged.Unsubscribe(this);
        }

        public void OnEvent(in WaveChangedEvent e)
        {
            if (!_isPlaying) return;
            StopAllCoroutines();
            StartCoroutine(SpawnWave(e.EnemyCount));
        }

        public void OnEvent(in GameStateChangedEvent e)
        {
            _isPlaying = e.State == GameState.Playing;
            if (!_isPlaying) StopAllCoroutines();
        }

        private IEnumerator SpawnWave(int count)
        {
            for (int i = 0; i < count; i++)
            {
                SpawnOne();
                yield return _spawnWait;
            }
        }

        private void SpawnOne()
        {
            float angle = Random.Range(0f, 360f) * Mathf.Deg2Rad;
            var pos     = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * spawnRadius;

            var enemy = _pool.Rent();
            enemy.transform.position = pos;
            enemy.Initialize(e => _pool.Release(e));
        }
    }
}
