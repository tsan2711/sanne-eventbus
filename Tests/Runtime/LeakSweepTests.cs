#pragma warning disable 618
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Sanne.EventBus;

namespace Sanne.EventBus.Tests
{
    public class LeakSweepTests
    {
        [Event]
        public struct SweepEvent { public int Value; }

        [SetUp]
        public void SetUp()
        {
            EventBus<SweepEvent>.Clear();
            MbListener.Total = 0;
        }

        [TearDown]
        public void TearDown() => EventBus<SweepEvent>.Clear();

        class MbListener : MonoBehaviour, IEventListener<SweepEvent>
        {
            public static int Total;
            public int Received;
            public void OnEvent(in SweepEvent e) { Received++; Total++; }
        }

        class PlainListener : IEventListener<SweepEvent>
        {
            public int Received;
            public void OnEvent(in SweepEvent e) => Received++;
        }

        [EventModifier(0)]
        class MbModifier : MonoBehaviour, IEventModifier<SweepEvent>
        {
            public void Modify(ref SweepEvent e) => e.Value++;
        }

        [Test]
        public void Sweep_DetachesDestroyedListener_AndReportsIt()
        {
            var go = new GameObject("doomed");
            var l = go.AddComponent<MbListener>();
            EventBus<SweepEvent>.Subscribe(l);
            UnityEngine.Object.DestroyImmediate(go);

            var report = new List<string>();
            int removed = EventBus<SweepEvent>.SweepDestroyed(report);

            Assert.AreEqual(1, removed, "sweep did not detach the destroyed listener");
            Assert.AreEqual(0, EventBus<SweepEvent>.Count, "bus still holds the destroyed listener");
            Assert.AreEqual(1, report.Count, "sweep did not report the leak");
            StringAssert.Contains(nameof(MbListener), report[0],
                "the report does not name the leaking type, so it is not actionable");
            StringAssert.Contains(nameof(SweepEvent), report[0],
                "the report does not name the event, so it is not actionable");
        }

        [Test]
        public void Sweep_LeavesLiveListenersAlone()
        {
            var go = new GameObject("alive");
            var live = go.AddComponent<MbListener>();
            var plain = new PlainListener();
            EventBus<SweepEvent>.Subscribe(live);
            EventBus<SweepEvent>.Subscribe(plain);

            try
            {
                Assert.AreEqual(0, EventBus<SweepEvent>.SweepDestroyed(),
                    "sweep detached a listener that is still alive");
                Assert.AreEqual(2, EventBus<SweepEvent>.Count);

                EventBus<SweepEvent>.Publish(new SweepEvent { Value = 1 });
                EventBus<SweepEvent>.Flush();
                Assert.AreEqual(1, live.Received);
                Assert.AreEqual(1, plain.Received);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void Sweep_DetachesDestroyedModifier()
        {
            var go = new GameObject("doomed-modifier");
            var m = go.AddComponent<MbModifier>();
            EventBus<SweepEvent>.AddModifier(m);
            UnityEngine.Object.DestroyImmediate(go);

            Assert.AreEqual(1, EventBus<SweepEvent>.SweepDestroyed(),
                "sweep did not detach the destroyed modifier");
            Assert.AreEqual(0, EventBus<SweepEvent>.ModifierCount);
        }

        [Test]
        public void Sweep_IsSafeDuringDispatch()
        {
            var sweeper = new SweepDuringDispatch();
            EventBus<SweepEvent>.Subscribe(sweeper);

            var doomed = new GameObject("doomed");
            var dead = doomed.AddComponent<MbListener>();
            EventBus<SweepEvent>.Subscribe(dead);
            UnityEngine.Object.DestroyImmediate(doomed);

            EventBus<SweepEvent>.Publish(new SweepEvent { Value = 1 });
            EventBus<SweepEvent>.Flush();

            Assert.AreEqual(1, sweeper.Removed, "sweep found nothing while dispatching");
            Assert.AreEqual(0, MbListener.Total, "the destroyed listener still received the event");
            Assert.AreEqual(1, EventBus<SweepEvent>.Count,
                "only the sweeper should remain after a sweep from inside dispatch");
        }

        class SweepDuringDispatch : IEventListener<SweepEvent>
        {
            public int Removed;
            public void OnEvent(in SweepEvent e) => Removed = EventBus<SweepEvent>.SweepDestroyed();
        }

        [Test]
        public void DriverSweep_LogsOnceNamingEveryLeak()
        {
            var go = new GameObject("doomed");
            var l = go.AddComponent<MbListener>();
            EventBus<SweepEvent>.Subscribe(l);
            UnityEngine.Object.DestroyImmediate(go);

            Action<List<string>> sweep = r => EventBus<SweepEvent>.SweepDestroyed(r);
            EventBusDriver.RegisterSweep(sweep);
            try
            {
                LogAssert.Expect(LogType.Error, new Regex("still subscribed after being destroyed"));
                EventBusDriver.Sweep();
                Assert.AreEqual(0, EventBus<SweepEvent>.Count,
                    "the driver sweep did not detach the destroyed listener");

                EventBusDriver.Sweep();
                LogAssert.NoUnexpectedReceived();
            }
            finally { EventBusDriver.UnregisterSweep(sweep); }
        }

        [Test]
        public void Scope_UnsubscribesEverythingItCollected()
        {
            var a = new PlainListener();
            var b = new PlainListener();

            var scope = new EventScope();
            EventBus<SweepEvent>.Subscribe(a, scope);
            EventBus<SweepEvent>.Subscribe(b, scope);
            Assert.AreEqual(2, EventBus<SweepEvent>.Count);
            Assert.AreEqual(2, scope.Count);

            scope.Dispose();

            Assert.AreEqual(0, EventBus<SweepEvent>.Count, "disposing the scope did not unsubscribe");
            Assert.IsTrue(scope.IsDisposed);

            EventBus<SweepEvent>.Publish(new SweepEvent { Value = 1 });
            EventBus<SweepEvent>.Flush();
            Assert.AreEqual(0, a.Received);
            Assert.AreEqual(0, b.Received);
        }

        [Test]
        public void Scope_DisposeIsIdempotent_AndDoesNotStealLaterSubscription()
        {
            var l = new PlainListener();
            var scope = new EventScope();
            EventBus<SweepEvent>.Subscribe(l, scope);
            scope.Dispose();
            scope.Dispose();

            EventBus<SweepEvent>.Subscribe(l);
            Assert.AreEqual(1, EventBus<SweepEvent>.Count,
                "a disposed scope undid a subscription it never made");
        }

        [Test]
        public void Scope_DoesNotUndoASubscriptionItDidNotMake()
        {
            var l = new PlainListener();
            EventBus<SweepEvent>.Subscribe(l);

            var scope = new EventScope();
            EventBus<SweepEvent>.Subscribe(l, scope);
            Assert.AreEqual(0, scope.Count,
                "the scope took ownership of a subscription that already existed");

            scope.Dispose();
            Assert.AreEqual(1, EventBus<SweepEvent>.Count,
                "disposing the scope removed a subscription owned by someone else");
        }

        [Test]
        public void Scope_CollectsModifiers()
        {
            var scope = new EventScope();
            EventBus<SweepEvent>.AddModifier(new Bump(), scope);
            Assert.AreEqual(1, EventBus<SweepEvent>.ModifierCount);

            scope.Dispose();
            Assert.AreEqual(0, EventBus<SweepEvent>.ModifierCount,
                "disposing the scope did not remove the modifier");
        }

        [EventModifier(0)]
        class Bump : IEventModifier<SweepEvent>
        {
            public void Modify(ref SweepEvent e) => e.Value++;
        }

        [Test]
        public void Scope_SubscribingAfterDispose_Throws()
        {
            var scope = new EventScope();
            scope.Dispose();

            var l = new PlainListener();
            Assert.Throws<ObjectDisposedException>(() => EventBus<SweepEvent>.Subscribe(l, scope));
            Assert.AreEqual(0, EventBus<SweepEvent>.Count,
                "the listener was attached even though the scope could never detach it");
        }

        [Test]
        public void Scope_NullArgument_Throws()
        {
            var l = new PlainListener();
            Assert.Throws<ArgumentNullException>(() => EventBus<SweepEvent>.Subscribe(l, null));
        }
    }
}
