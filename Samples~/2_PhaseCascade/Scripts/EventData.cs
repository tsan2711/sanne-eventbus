using Sanne.EventBus;

namespace Sample
{
    public enum GameState { Playing, Paused, GameOver }

    [Event(GamePhase.Combat)]
    public struct PlayerDamagedEvent
    {
        public int Damage;
        public int CurrentHp;
        public int MaxHp;
    }

    [Event(GamePhase.Combat)]
    public struct PlayerDiedEvent { }

    [Event(GamePhase.Combat)]
    public struct EnemyDamagedEvent
    {
        public int EnemyId;
        public int Damage;
    }

    [Event(GamePhase.Combat)]
    public struct EnemyDiedEvent
    {
        public int EnemyId;
        public int ScoreValue;
    }

    [Event(GamePhase.State)]
    public struct ScoreChangedEvent
    {
        public int Score;
        public int Delta;
    }

    [Event(GamePhase.State)]
    public struct WaveChangedEvent
    {
        public int Wave;
        public int EnemyCount;
    }

    [Event(GamePhase.State)]
    public struct GameStateChangedEvent
    {
        public GameState State;
    }
}
