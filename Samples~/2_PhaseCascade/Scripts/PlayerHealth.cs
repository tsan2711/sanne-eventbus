using UnityEngine;
using Sanne.EventBus;

namespace Sample
{

    public class PlayerHealth : MonoBehaviour, IDamageable
    {
        [SerializeField] private int maxHp = 100;

        private int _hp;

        private void Awake() => _hp = maxHp;

        public void TakeDamage(int damage)
        {
            if (_hp <= 0) return;

            _hp = Mathf.Max(0, _hp - damage);

            Events.PlayerDamaged.Publish(new PlayerDamagedEvent
            {
                Damage    = damage,
                CurrentHp = _hp,
                MaxHp     = maxHp
            });

            if (_hp == 0)
                Events.PlayerDied.Publish(new PlayerDiedEvent());
        }
    }
}
