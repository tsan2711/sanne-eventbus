using UnityEngine;
using Sanne.EventBus;

namespace Sample
{

    public class GameManager : MonoBehaviour,
        IEventListener<PlayerDiedEvent>,
        IEventListener<EnemyDiedEvent>
    {
        [SerializeField] private int           baseEnemyCount = 5;
        [SerializeField] private int           enemyIncrement = 3;
        [SerializeField] private ScoreSystem   scoreSystem;
        [SerializeField] private EnemyRegistry enemyRegistry;

        private int  _currentWave;
        private int  _enemiesRemaining;
        private bool _gameOver;

        private void Start() => StartWave(1);

        private void OnEnable()
        {
            Events.PlayerDied.Subscribe(this);
            Events.EnemyDied.Subscribe(this);
        }

        private void OnDisable()
        {
            Events.PlayerDied.Unsubscribe(this);
            Events.EnemyDied.Unsubscribe(this);
        }

        public void OnEvent(in PlayerDiedEvent e)
        {
            if (_gameOver) return;
            _gameOver = true;
            Events.GameStateChanged.Publish(
                new GameStateChangedEvent { State = GameState.GameOver });
        }

        public void OnEvent(in EnemyDiedEvent e)
        {
            if (_gameOver) return;
            if (--_enemiesRemaining <= 0)
                StartWave(_currentWave + 1);
        }

        private void StartWave(int wave)
        {
            _currentWave      = wave;
            _enemiesRemaining = baseEnemyCount + (wave - 1) * enemyIncrement;

            Events.GameStateChanged.Publish(
                new GameStateChangedEvent { State = GameState.Playing });

            Events.WaveChanged.Publish(new WaveChangedEvent
            {
                Wave       = _currentWave,
                EnemyCount = _enemiesRemaining
            });
        }

        public void RestartGame()
        {
            _gameOver = false;
            scoreSystem?.ResetScore();
            enemyRegistry?.ReleaseAll();
            StartWave(1);
        }
    }
}
