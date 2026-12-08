using UnityEngine;

namespace Sample
{

    public class Bullet : MonoBehaviour
    {
        [SerializeField] private float speed    = 14f;
        [SerializeField] private int   damage   = 20;
        [SerializeField] private float lifetime = 3f;

        private System.Action _release;
        private float         _expireTime;

        public void Initialize(System.Action release)
        {
            _release    = release;
            _expireTime = Time.time + lifetime;
        }

        private void Update()
        {
            transform.position += transform.up * speed * Time.deltaTime;

            if (Time.time >= _expireTime) ReturnToPool();
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (!other.CompareTag("Enemy")) return;
            other.GetComponent<Enemy>()?.TakeDamage(damage);
            ReturnToPool();
        }

        private void ReturnToPool()
        {
            _release?.Invoke();
            _release = null;
        }
    }
}
