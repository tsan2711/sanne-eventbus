using System.Collections.Generic;
using UnityEngine;

namespace Sample
{

    public class EnemyRegistry : MonoBehaviour
    {
        public static EnemyRegistry Instance { get; private set; }

        private readonly Dictionary<int, Enemy> _active = new(64);

        private void Awake() => Instance = this;

        public void Register(Enemy enemy)  => _active[enemy.Id] = enemy;
        public void Unregister(int id)     => _active.Remove(id);
        public int  ActiveCount            => _active.Count;

        public void ReleaseAll()
        {
            var snapshot = new Enemy[_active.Count];
            _active.Values.CopyTo(snapshot, 0);
            _active.Clear();

            foreach (var e in snapshot)
                e.ForceRelease();
        }
    }
}
