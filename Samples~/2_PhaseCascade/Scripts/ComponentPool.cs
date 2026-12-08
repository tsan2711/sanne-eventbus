using UnityEngine;
using UnityEngine.Pool;

namespace Sample
{

    public sealed class ComponentPool<T> where T : Component
    {
        private readonly ObjectPool<T> _pool;
        private readonly Transform     _root;

        public ComponentPool(T prefab, int defaultCapacity = 16, int maxSize = 128, Transform root = null)
        {
            _root = root;
            _pool = new ObjectPool<T>(
                createFunc:      ()  => Object.Instantiate(prefab, _root),
                actionOnGet:     obj => obj.gameObject.SetActive(true),
                actionOnRelease: obj => obj.gameObject.SetActive(false),
                actionOnDestroy: obj => Object.Destroy(obj.gameObject),
                collectionCheck: false,
                defaultCapacity: defaultCapacity,
                maxSize:         maxSize
            );
        }

        public T     Rent()          => _pool.Get();
        public void  Release(T obj)  => _pool.Release(obj);
        public int   CountActive     => _pool.CountActive;
    }
}
