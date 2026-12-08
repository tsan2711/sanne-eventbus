#pragma warning disable 618
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Sanne.EventBus;

namespace Sanne.EventBus.Tests
{

    [Event(20)]
    public struct ManagedProbeEvent { public int Value; }

    [Event(10, EventStorage.Native)]
    public struct BatchedProbeEvent { public int Value; }

    public class ListenerTests
    {
        [SetUp]
        public void SetUp() => EventBus<TestEvent>.Clear();

        [Event]
        public struct TestEvent { public int Value; }

        class Recorder : IEventListener<TestEvent>
        {
            public readonly List<int> Got = new List<int>();
            public string Name;
            public Recorder(string name = null) { Name = name; }
            public void OnEvent(in TestEvent e) { Got.Add(e.Value); }
        }

        class Rebinder : IEventListener<TestEvent>
        {
            public int Received;
            public void OnEvent(in TestEvent e)
            {
                Received++;
                if (Received == 1)
                {
                    EventBus<TestEvent>.Unsubscribe(this);
                    EventBus<TestEvent>.Subscribe(this);
                }
            }
        }

        [Test]
        public void ReSubscribe_DuringDispatch_StaysSubscribed()
        {
            var r = new Rebinder();
            EventBus<TestEvent>.Subscribe(r);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            EventBus<TestEvent>.Publish(new TestEvent { Value = 2 });
            EventBus<TestEvent>.Flush();
            EventBus<TestEvent>.Publish(new TestEvent { Value = 3 });
            EventBus<TestEvent>.Flush();

            Assert.AreEqual(3, r.Received, "re-subscribe during dispatch was swallowed (bug 1.2)");
        }

        [Test]
        public void Unsubscribe_DuringDispatch_StopsReceivingImmediately()
        {
            var self = new SelfRemover();
            var late = new Recorder("late");
            EventBus<TestEvent>.Subscribe(self);
            EventBus<TestEvent>.Subscribe(late);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            EventBus<TestEvent>.Publish(new TestEvent { Value = 2 });
            EventBus<TestEvent>.Publish(new TestEvent { Value = 3 });
            EventBus<TestEvent>.Flush();

            Assert.AreEqual(1, self.Got.Count,
                "unsubscribe did not take effect until the whole queue drained");
            Assert.AreEqual(3, late.Got.Count, "unrelated listener lost events");
        }

        class SelfRemover : IEventListener<TestEvent>
        {
            public readonly List<int> Got = new List<int>();
            public void OnEvent(in TestEvent e)
            {
                Got.Add(e.Value);
                EventBus<TestEvent>.Unsubscribe(this);
            }
        }

        [Test]
        public void SubscribeThenUnsubscribe_DuringDispatch_IsNotAdded()
        {
            var newcomer = new Recorder("newcomer");
            var trigger = new Lambda(() =>
            {
                EventBus<TestEvent>.Subscribe(newcomer);
                EventBus<TestEvent>.Unsubscribe(newcomer);
            });
            EventBus<TestEvent>.Subscribe(trigger);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            EventBus<TestEvent>.Flush();
            EventBus<TestEvent>.Publish(new TestEvent { Value = 2 });
            EventBus<TestEvent>.Flush();

            Assert.AreEqual(0, newcomer.Got.Count, "listener added then removed mid-dispatch still got events");
        }

        [Test]
        public void ToggleMultipleTimes_DuringDispatch_EndsInLastState()
        {
            var toggled = new Recorder("toggled");
            var trigger = new Lambda(() =>
            {
                EventBus<TestEvent>.Subscribe(toggled);
                EventBus<TestEvent>.Unsubscribe(toggled);
                EventBus<TestEvent>.Subscribe(toggled);
            });
            EventBus<TestEvent>.Subscribe(trigger);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            EventBus<TestEvent>.Flush();
            EventBus<TestEvent>.Publish(new TestEvent { Value = 2 });
            EventBus<TestEvent>.Flush();

            Assert.AreEqual(1, toggled.Got.Count, "toggle sequence did not end in the last requested state");
            Assert.AreEqual(2, toggled.Got[0]);
        }

        class Lambda : IEventListener<TestEvent>
        {
            private readonly Action _a;
            private bool _done;
            public Lambda(Action a) { _a = a; }
            public void OnEvent(in TestEvent e) { if (!_done) { _done = true; _a(); } }
        }

        class NamedTracer : IEventListener<TestEvent>
        {
            private readonly List<string> _sink;
            private readonly string _name;
            public NamedTracer(List<string> sink, string name) { _sink = sink; _name = name; }
            public void OnEvent(in TestEvent e) => _sink.Add(_name);
        }

        [Test]
        public void Order_IsRegistrationOrder_AfterRemovals()
        {
            var order = new List<string>();
            var a = new NamedTracer(order, "a");
            var b = new NamedTracer(order, "b");
            var c = new NamedTracer(order, "c");
            var d = new NamedTracer(order, "d");

            EventBus<TestEvent>.Subscribe(a);
            EventBus<TestEvent>.Subscribe(b);
            EventBus<TestEvent>.Subscribe(c);
            EventBus<TestEvent>.Subscribe(d);

            EventBus<TestEvent>.Unsubscribe(b);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            EventBus<TestEvent>.Flush();

            CollectionAssert.AreEqual(new[] { "a", "c", "d" }, order,
                "registration order was not preserved across a removal (swap-remove regression)");
        }

        [Test]
        public void Order_IsRegistrationOrder_AfterMidDispatchRemoval()
        {
            var order = new List<string>();
            var a = new NamedTracer(order, "a");
            var c = new NamedTracer(order, "c");
            var d = new NamedTracer(order, "d");
            NamedTracer b = null;
            var remover = new Lambda(() => EventBus<TestEvent>.Unsubscribe(b));

            EventBus<TestEvent>.Subscribe(a);
            EventBus<TestEvent>.Subscribe(remover);
            b = new NamedTracer(order, "b");
            EventBus<TestEvent>.Subscribe(b);
            EventBus<TestEvent>.Subscribe(c);
            EventBus<TestEvent>.Subscribe(d);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            EventBus<TestEvent>.Flush();
            order.Clear();

            EventBus<TestEvent>.Publish(new TestEvent { Value = 2 });
            EventBus<TestEvent>.Flush();

            CollectionAssert.AreEqual(new[] { "a", "c", "d" }, order,
                "Compact() did not preserve order after a null-hole");
        }

        [Test]
        public void DoubleSubscribe_IsIdempotent()
        {
            var r = new Recorder();
            EventBus<TestEvent>.Subscribe(r);
            EventBus<TestEvent>.Subscribe(r);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 7 });
            EventBus<TestEvent>.Flush();

            Assert.AreEqual(1, r.Got.Count, "double subscribe delivered twice");
        }

        [Test]
        public void NestedFlush_IsRejected_AndBusSurvives()
        {
            var nester = new Lambda(() => EventBus<TestEvent>.Flush());
            var after = new Recorder("after");
            EventBus<TestEvent>.Subscribe(nester);
            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });

            LogAssert.Expect(LogType.Exception, new Regex("Nested flush detected"));
            EventBus<TestEvent>.Flush();

            EventBus<TestEvent>.Subscribe(after);
            EventBus<TestEvent>.Publish(new TestEvent { Value = 2 });
            EventBus<TestEvent>.Flush();
            Assert.AreEqual(1, after.Got.Count, "bus state corrupted by rejected nested flush");
        }

        [Test]
        public void ListenerThrows_DoesNotWedgeBus()
        {
            var bomb = new Bomb();
            var after = new Recorder("after");
            EventBus<TestEvent>.Subscribe(bomb);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            LogAssert.Expect(LogType.Exception, new Regex("boom"));
            EventBus<TestEvent>.Flush();

            EventBus<TestEvent>.Unsubscribe(bomb);
            EventBus<TestEvent>.Subscribe(after);
            EventBus<TestEvent>.Publish(new TestEvent { Value = 2 });
            EventBus<TestEvent>.Flush();

            Assert.AreEqual(1, after.Got.Count, "bus stayed wedged after a listener threw");
        }

        [Test]
        public void ListenerThrows_OtherListenersStillRun()
        {
            var bomb = new Bomb();
            var survivor = new Recorder("survivor");
            EventBus<TestEvent>.Subscribe(bomb);
            EventBus<TestEvent>.Subscribe(survivor);

            EventBus<TestEvent>.Publish(new TestEvent { Value = 1 });
            LogAssert.Expect(LogType.Exception, new Regex("boom"));
            EventBus<TestEvent>.Flush();

            Assert.AreEqual(1, survivor.Got.Count,
                "a throwing listener killed the listeners after it");
        }

        class Bomb : IEventListener<TestEvent>
        {
            public void OnEvent(in TestEvent e) => throw new InvalidOperationException("boom");
        }

        class ManagedProbe : IEventListener<ManagedProbeEvent>
        {
            public int Got;
            public void OnEvent(in ManagedProbeEvent e) => Got++;
        }

        class BatchedProbe : IEventListener<BatchedProbeEvent>
        {
            public int Got;
            public void OnEvent(in BatchedProbeEvent e) => Got++;
        }

        [UnityTest]
        public IEnumerator EveryDeclaredEvent_IsRegisteredForFlush()
        {
            var m = new ManagedProbe();
            var b = new BatchedProbe();
            EventBus<ManagedProbeEvent>.Subscribe(m);
            EventBus<BatchedProbeEvent>.Subscribe(b);

            EventBus<ManagedProbeEvent>.Publish(new ManagedProbeEvent { Value = 1 });
            EventBus<BatchedProbeEvent>.Publish(new BatchedProbeEvent { Value = 1 });

            yield return null;
            yield return null;

            EventBus<ManagedProbeEvent>.Unsubscribe(m);
            EventBus<BatchedProbeEvent>.Unsubscribe(b);

            Assert.AreEqual(1, m.Got, "managed event was never flushed by the driver (bug 1.1 shape)");
            Assert.AreEqual(1, b.Got, "batched event was never flushed by the driver");
        }
    }
}
