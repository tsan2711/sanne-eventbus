#pragma warning disable 618
using System.Collections.Generic;
using NUnit.Framework;
using Sanne.EventBus;

namespace Sanne.EventBus.Tests
{

    [Event] public struct OrderProbeEvent { public int V; }

    public class ListenerOrderTests
    {
        static readonly List<string> Trace = new List<string>();

        class Plain : IEventListener<OrderProbeEvent>
        {
            readonly string _name;
            public Plain(string name) { _name = name; }
            public void OnEvent(in OrderProbeEvent e) => Trace.Add(_name);
        }

        [ListenerOrder(-10)]
        class Early : IEventListener<OrderProbeEvent>
        {
            public void OnEvent(in OrderProbeEvent e) => Trace.Add("early");
        }

        [ListenerOrder(10)]
        class Late : IEventListener<OrderProbeEvent>
        {
            public void OnEvent(in OrderProbeEvent e) => Trace.Add("late");
        }

        [ListenerOrder(10)]
        class AlsoLate : IEventListener<OrderProbeEvent>
        {
            public void OnEvent(in OrderProbeEvent e) => Trace.Add("also-late");
        }

        [SetUp]
        public void SetUp()
        {
            EventBus<OrderProbeEvent>.Clear();
            Trace.Clear();
        }

        private static void Fire()
        {
            EventBus<OrderProbeEvent>.Publish(new OrderProbeEvent { V = 1 });
            EventBus<OrderProbeEvent>.Flush();
        }

        [Test]
        public void WithoutTheAttribute_OrderIsRegistrationOrder()
        {
            Events.OrderProbe.Subscribe(new Plain("a"));
            Events.OrderProbe.Subscribe(new Plain("b"));
            Events.OrderProbe.Subscribe(new Plain("c"));

            Fire();

            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, Trace,
                "the default path must stay exactly as it was before [ListenerOrder] existed");
        }

        [Test]
        public void OrderedListeners_RunLowToHigh_RegardlessOfSubscribeOrder()
        {
            Events.OrderProbe.Subscribe(new Late());
            Events.OrderProbe.Subscribe(new Early());

            Fire();

            CollectionAssert.AreEqual(new[] { "early", "late" }, Trace);
        }

        [Test]
        public void UnorderedListenersCountAsZero()
        {
            Events.OrderProbe.Subscribe(new Plain("plain"));
            Events.OrderProbe.Subscribe(new Late());
            Events.OrderProbe.Subscribe(new Early());

            Fire();

            CollectionAssert.AreEqual(new[] { "early", "plain", "late" }, Trace,
                "a listener with no attribute must sort as order 0, like [EventModifier] does");
        }

        [Test]
        public void EqualOrder_KeepsRegistrationOrder()
        {
            Events.OrderProbe.Subscribe(new Late());
            Events.OrderProbe.Subscribe(new AlsoLate());

            Fire();

            CollectionAssert.AreEqual(new[] { "late", "also-late" }, Trace,
                "equal order must be stable, same rule as modifiers");
        }

        [Test]
        public void OrderSurvivesSubscribeDuringDispatch()
        {
            Events.OrderProbe.Subscribe(new Joiner());
            Events.OrderProbe.Subscribe(new Plain("plain"));

            Fire();
            Trace.Clear();
            Fire();

            CollectionAssert.AreEqual(new[] { "early", "joiner", "plain" }, Trace,
                "a listener added mid-dispatch was appended instead of being sorted in");
        }

        class Joiner : IEventListener<OrderProbeEvent>
        {
            bool _done;
            public void OnEvent(in OrderProbeEvent e)
            {
                Trace.Add("joiner");
                if (_done) return;
                _done = true;
                Events.OrderProbe.Subscribe(new Early());
            }
        }

        [Test]
        public void UnsubscribeStillWorksWithOrderedListeners()
        {
            var early = new Early();
            Events.OrderProbe.Subscribe(early);
            Events.OrderProbe.Subscribe(new Plain("plain"));

            Events.OrderProbe.Unsubscribe(early);
            Fire();

            CollectionAssert.AreEqual(new[] { "plain" }, Trace);
        }
    }
}
