using UnityEngine;
using Sanne.EventBus;

namespace Sample
{

    public class Enemy : MonoBehaviour
    {
        [SerializeField] private int   maxHp         = 30;
        [SerializeField] private int   contactDamage = 15;
        [SerializeField] private int   scoreValue    = 100;
        [SerializeField] private float speed         = 2.5f;

        public int Id { get; private set; }

        private static int       _idCounter;
        private static Transform _playerTransform;

        private int            _hp;
        private bool           _isDead;
        private System.Action<Enemy> _releaseToPool;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _idCounter       = 0;
            _playerTransform = null;
        }

        public void Initialize(System.Action<Enemy> releaseToPool)
        {
            Id             = ++_idCounter;
            _hp            = maxHp;
            _isDead        = false;
            _releaseToPool = releaseToPool;
            if (_playerTransform == null)
            {
                var p = GameObject.FindWithTag("Player");
                if (p != null) _playerTransform = p.transform;
            }

            EnemyRegistry.Instance.Register(this);
        }

        private void OnDisable()
        {
            EnemyRegistry.Instance?.Unregister(Id);
        }

        private void Update()
        {
            if (_isDead || _playerTransform == null) return;
            transform.position = Vector3.MoveTowards(
                transform.position, _playerTransform.position, speed * Time.deltaTime);
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (_isDead) return;
            if (other.CompareTag("Player"))
            {
                other.GetComponent<IDamageable>()?.TakeDamage(contactDamage);
                Die();
            }
        }

        public void TakeDamage(int damage)
        {
            if (_isDead) return;
            _hp -= damage;
            Events.EnemyDamaged.Publish(new EnemyDamagedEvent
            {
                EnemyId = Id,
                Damage  = damage
            });

            if (_hp <= 0) Die();
        }

        public void ForceRelease()
        {
            _isDead = true;
            _releaseToPool?.Invoke(this);
        }

        private void Die()
        {
            if (_isDead) return;
            _isDead = true;

            Events.EnemyDied.Publish(new EnemyDiedEvent
            {
                EnemyId    = Id,
                ScoreValue = scoreValue
            });

            _releaseToPool?.Invoke(this);
        }
    }
}
