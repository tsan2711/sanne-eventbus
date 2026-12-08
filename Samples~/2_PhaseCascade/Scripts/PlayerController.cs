using UnityEngine;
using Sanne.EventBus;

namespace Sample
{

    [RequireComponent(typeof(PlayerHealth))]
    public class PlayerController : MonoBehaviour, IEventListener<GameStateChangedEvent>
    {
        [SerializeField] private float      moveSpeed = 5f;
        [SerializeField] private float      fireRate  = 0.2f;
        [SerializeField] private BulletPool bulletPool;

        private Camera _cam;
        private bool   _canInput = true;
        private float  _nextFireTime;

        private void Awake() => _cam = Camera.main;

        private void OnEnable()  => Events.GameStateChanged.Subscribe(this);
        private void OnDisable() => Events.GameStateChanged.Unsubscribe(this);

        private void Update()
        {
            if (!_canInput) return;
            Move();
            Aim();
            TryFire();
        }

        private void Move()
        {
            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");
            transform.position += new Vector3(h, v).normalized * (moveSpeed * Time.deltaTime);
        }

        private void Aim()
        {
            Vector3 mouse = _cam.ScreenToWorldPoint(Input.mousePosition);
            transform.up  = mouse - transform.position;
        }

        private void TryFire()
        {
            if (bulletPool == null) return;
            if (Input.GetButton("Fire1") && Time.time >= _nextFireTime)
            {
                _nextFireTime = Time.time + fireRate;
                bulletPool.Spawn(transform.position + transform.up * 0.6f, transform.rotation);
            }
        }

        public void OnEvent(in GameStateChangedEvent e)
        {
            _canInput = e.State == GameState.Playing;
        }
    }
}
