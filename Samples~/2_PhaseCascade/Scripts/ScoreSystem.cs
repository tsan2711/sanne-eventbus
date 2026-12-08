using UnityEngine;
using Sanne.EventBus;

namespace Sample
{

    public class ScoreSystem : MonoBehaviour, IEventListener<EnemyDiedEvent>
    {
        private int _score;

        private void OnEnable()  => Events.EnemyDied.Subscribe(this);
        private void OnDisable() => Events.EnemyDied.Unsubscribe(this);

        public void OnEvent(in EnemyDiedEvent e)
        {
            _score += e.ScoreValue;
            Events.ScoreChanged.Publish(new ScoreChangedEvent
            {
                Score = _score,
                Delta = e.ScoreValue
            });
        }

        public void ResetScore()
        {
            _score = 0;
            Events.ScoreChanged.Publish(new ScoreChangedEvent { Score = 0, Delta = 0 });
        }
    }
}
