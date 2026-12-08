using UnityEngine;

namespace Sample
{

    public class BulletPool : MonoBehaviour
    {
        [SerializeField] private Bullet bulletPrefab;
        [SerializeField] private int    defaultCapacity = 20;
        [SerializeField] private int    maxSize         = 60;

        private ComponentPool<Bullet> _pool;

        private void Awake()
        {
            _pool = new ComponentPool<Bullet>(bulletPrefab, defaultCapacity, maxSize, transform);
        }

        public void Spawn(Vector3 position, Quaternion rotation)
        {
            var bullet = _pool.Rent();
            bullet.transform.SetPositionAndRotation(position, rotation);
            bullet.Initialize(() => _pool.Release(bullet));
        }
    }
}
