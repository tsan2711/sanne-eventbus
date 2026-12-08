using UnityEngine;
using Sanne.EventBus;

namespace Sanne.Samples.Basic
{
    [Event]
    public struct CoinCollectedEvent { public int Amount; }

    public class BasicSample : MonoBehaviour
    {
        void Awake()
        {
            gameObject.AddComponent<CoinSource>();
            gameObject.AddComponent<Wallet>();
        }
    }

    public class CoinSource : MonoBehaviour
    {
        float _next;

        void Update()
        {
            bool clicked = Input.GetMouseButtonDown(0);
            if (!clicked && Time.time < _next) return;
            _next = Time.time + 1f;
            Events.CoinCollected.Publish(new CoinCollectedEvent { Amount = Random.Range(1, 5) });
        }
    }

    public class Wallet : MonoBehaviour, IEventListener<CoinCollectedEvent>
    {
        int _total;
        int _pickups;

        void OnEnable()  => Events.CoinCollected.Subscribe(this);
        void OnDisable() => Events.CoinCollected.Unsubscribe(this);

        public void OnEvent(in CoinCollectedEvent e)
        {
            _total += e.Amount;
            _pickups++;
        }

        void OnGUI()
        {
            GUI.Label(new Rect(10, 10, 400, 24), $"Coins: {_total}  (pickups: {_pickups})");
            GUI.Label(new Rect(10, 34, 400, 24), "Click to collect. One coin/second otherwise.");
        }
    }
}
