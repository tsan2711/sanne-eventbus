using System.Collections.Generic;
using UnityEngine;
using Sanne.EventBus;

namespace Sanne.Samples.DamagePipeline
{
    [Event]
    public struct DamageEvent
    {
        public int Raw;
        public int Amount;
        public int Absorbed;
        public int Mitigated;
    }

    [EventModifier(0)]
    public class ShieldModifier : IEventModifier<DamageEvent>
    {
        public int Pool = 30;

        public void Modify(ref DamageEvent e)
        {
            int absorbed = Mathf.Min(Pool, e.Amount);
            Pool       -= absorbed;
            e.Amount   -= absorbed;
            e.Absorbed  = absorbed;
        }
    }

    [EventModifier(10)]
    public class ArmorModifier : IEventModifier<DamageEvent>
    {
        public void Modify(ref DamageEvent e)
        {
            int before   = e.Amount;
            e.Amount    /= 2;
            e.Mitigated  = before - e.Amount;
        }
    }

    public class DamagePipelineSample : MonoBehaviour, IEventListener<DamageEvent>
    {
        readonly List<string> _log = new List<string>();
        readonly ShieldModifier _shield = new ShieldModifier();
        readonly ArmorModifier  _armor  = new ArmorModifier();
        int _hp = 100;
        float _next;

        void OnEnable()
        {
            Events.Damage.Subscribe(this);
            Events.Damage.AddModifier(_shield);
            Events.Damage.AddModifier(_armor);
        }

        void OnDisable()
        {
            Events.Damage.Unsubscribe(this);
            Events.Damage.RemoveModifier(_shield);
            Events.Damage.RemoveModifier(_armor);
        }

        void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + 1.5f;
            int raw = Random.Range(10, 25);
            Events.Damage.Publish(new DamageEvent { Raw = raw, Amount = raw });
        }

        public void OnEvent(in DamageEvent e)
        {
            _hp = Mathf.Max(0, _hp - e.Amount);
            _log.Add($"raw {e.Raw} → shield -{e.Absorbed} → armor -{e.Mitigated} → HP takes {e.Amount}");
            if (_log.Count > 10) _log.RemoveAt(0);
        }

        void OnGUI()
        {
            GUI.Label(new Rect(10, 10, 500, 24), $"HP: {_hp}   Shield pool: {_shield.Pool}");
            for (int i = 0; i < _log.Count; i++)
                GUI.Label(new Rect(10, 40 + i * 20, 600, 20), _log[i]);
        }
    }
}
