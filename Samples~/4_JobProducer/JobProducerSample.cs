using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using Sanne.EventBus;

namespace Sanne.Samples.JobProducer
{
    [Event(EventPhase.Default, EventStorage.Native)]
    public struct ProximityAlertEvent
    {
        public int   AgentId;
        public float Distance;
    }

    struct ProximityScanJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<Vector3> Positions;
        public Vector3 Player;
        public float   Radius;
        [WriteOnly] public NativeQueue<ProximityAlertEvent>.ParallelWriter Alerts;

        public void Execute(int i)
        {
            float d = Vector3.Distance(Positions[i], Player);
            if (d < Radius)
                Alerts.Enqueue(new ProximityAlertEvent { AgentId = i, Distance = d });
        }
    }

    public class JobProducerSample : MonoBehaviour, IEventListener<ProximityAlertEvent>
    {
        const int AgentCount = 10000;

        NativeArray<Vector3> _positions;
        Vector3 _player;
        int _alertsThisSecond;
        int _alertsShown;
        float _window;

        void OnEnable()
        {
            _positions = new NativeArray<Vector3>(AgentCount, Allocator.Persistent);
            Random.InitState(1234);
            for (int i = 0; i < AgentCount; i++)
                _positions[i] = new Vector3(Random.Range(-100f, 100f), 0f, Random.Range(-100f, 100f));
            Events.ProximityAlert.Subscribe(this);
        }

        void OnDisable()
        {
            Events.ProximityAlert.Unsubscribe(this);
            if (_positions.IsCreated) _positions.Dispose();
        }

        void Update()
        {
            float t = Time.time * 0.3f;
            _player = new Vector3(Mathf.Sin(t) * 80f, 0f, Mathf.Cos(t) * 80f);

            var job = new ProximityScanJob
            {
                Positions = _positions,
                Player    = _player,
                Radius    = 15f,
                Alerts    = Events.ProximityAlert.AsParallelWriter(),
            };
            Events.ProximityAlert.ScheduleProducer(job, AgentCount, 64);

            if (Time.time - _window >= 1f)
            {
                _window          = Time.time;
                _alertsShown     = _alertsThisSecond;
                _alertsThisSecond = 0;
            }
        }

        public void OnEvent(in ProximityAlertEvent e) => _alertsThisSecond++;

        void OnGUI()
        {
            GUI.Label(new Rect(10, 10, 600, 24),
                $"{AgentCount} agents scanned in an IJobParallelFor every frame");
            GUI.Label(new Rect(10, 34, 600, 24),
                $"Proximity alerts last second: {_alertsShown}");
        }
    }
}
