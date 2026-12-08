using System;
using UnityEngine;

namespace ProbeNs
{
    public enum EventStorage { Managed = 0, Native = 1 }
    public enum EventPhase { Default = 500 }
    public enum TickSite { EarlyUpdate, FixedUpdate, Update, LateUpdate }

    [AttributeUsage(AttributeTargets.Enum)]
    public sealed class EventPhaseSetAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TickAttribute : Attribute
    {
        public TickAttribute(TickSite site) { }
    }

    [AttributeUsage(AttributeTargets.Struct)]
    public sealed class EventAttribute : Attribute
    {
        public EventAttribute() { }
        public EventAttribute(object phase, EventStorage storage = EventStorage.Managed) { }
        public EventAttribute(int phase, EventStorage storage = EventStorage.Managed) { }
        public EventAttribute(EventPhase phase, EventStorage storage = EventStorage.Managed) { }
    }

    [EventPhaseSet]
    public enum GamePhase
    {
        [Tick(TickSite.EarlyUpdate)] Input  = 0,
        [Tick(TickSite.FixedUpdate)] Combat = 20,
        [Tick(TickSite.LateUpdate)]  Audio  = 50,
    }

    [Event]                                        public struct Tier0Event { public int A; }
    [Event(GamePhase.Combat)]                      public struct EnumEvent { public int A; }
    [Event(GamePhase.Input)]                       public struct ZeroPhaseEvent { public int A; }
    [Event(GamePhase.Combat, EventStorage.Native)] public struct EnumNativeEvent { public int A; }
    [Event(30)]                                    public struct IntEvent { public int A; }
    [Event(EventPhase.Default)]                    public struct BuiltinEvent { public int A; }

    public class ProbeBehaviour : MonoBehaviour
    {
        void Start()
        {

            Debug.Log(new Tier0Event { A = 1 }.A + new EnumEvent { A = 2 }.A +
                      new ZeroPhaseEvent { A = 3 }.A + new EnumNativeEvent { A = 4 }.A +
                      new IntEvent { A = 5 }.A + new BuiltinEvent { A = 6 }.A);
        }
    }
}
