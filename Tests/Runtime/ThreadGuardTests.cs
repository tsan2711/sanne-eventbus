#pragma warning disable 618
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Sanne.EventBus;

namespace Sanne.EventBus.Tests
{
    public class ThreadGuardTests
    {
        [Event] public struct OffThreadEvent { public int Value; }

        class Counter : IEventListener<OffThreadEvent>
        {
            public int Received;
            public void OnEvent(in OffThreadEvent e) => Received++;
        }

        [SetUp]
        public void SetUp() => EventBus<OffThreadEvent>.Clear();

        private static void OnWorker(System.Action body)
        {
            var t = new Thread(() => body());
            t.Start();
            t.Join();
        }

        [Test]
        public void MainThreadId_IsCaptured()
        {
            Assert.AreNotEqual(0, EventBusDriver.MainThreadId,
                "driver never captured the main thread id — every guard below would be vacuous");
            Assert.AreEqual(Thread.CurrentThread.ManagedThreadId, EventBusDriver.MainThreadId,
                "tests are not running on the thread the driver considers main");
        }

        [Test]
        public void Publish_FromWorkerThread_LogsErrorAndDropsEvent()
        {
            LogAssert.Expect(LogType.Error, new Regex("worker thread"));

            OnWorker(() => EventBus<OffThreadEvent>.Publish(new OffThreadEvent { Value = 7 }));

            Assert.AreEqual(0, EventBus<OffThreadEvent>.QueuedCount,
                "off-thread publish reached the queue — Queue<T> is not thread-safe, this corrupts state silently");
        }

        [Test]
        public void Subscribe_FromWorkerThread_LogsErrorAndIsIgnored()
        {
            LogAssert.Expect(LogType.Error, new Regex("worker thread"));

            var c = new Counter();
            OnWorker(() => EventBus<OffThreadEvent>.Subscribe(c));

            Assert.AreEqual(0, EventBus<OffThreadEvent>.Count, "off-thread subscribe mutated the listener list");
        }

        [Test]
        public void Unsubscribe_FromWorkerThread_LogsErrorAndIsIgnored()
        {
            var c = new Counter();
            EventBus<OffThreadEvent>.Subscribe(c);

            LogAssert.Expect(LogType.Error, new Regex("worker thread"));
            OnWorker(() => EventBus<OffThreadEvent>.Unsubscribe(c));

            Assert.AreEqual(1, EventBus<OffThreadEvent>.Count, "off-thread unsubscribe mutated the listener list");
        }

        [Test]
        public void Flush_FromWorkerThread_LogsErrorAndDoesNotDispatch()
        {
            var c = new Counter();
            EventBus<OffThreadEvent>.Subscribe(c);
            EventBus<OffThreadEvent>.Publish(new OffThreadEvent { Value = 1 });

            LogAssert.Expect(LogType.Error, new Regex("worker thread"));
            OnWorker(() => EventBus<OffThreadEvent>.Flush());

            Assert.AreEqual(0, c.Received, "off-thread flush dispatched to listeners");
            Assert.AreEqual(1, EventBus<OffThreadEvent>.QueuedCount, "the queued event was consumed by the rejected flush");

            EventBus<OffThreadEvent>.Flush();
            Assert.AreEqual(1, c.Received, "the event was lost — main-thread flush should still deliver it");
        }

        [Test]
        public void MainThread_StillWorks()
        {
            var c = new Counter();
            EventBus<OffThreadEvent>.Subscribe(c);
            EventBus<OffThreadEvent>.Publish(new OffThreadEvent { Value = 3 });
            EventBus<OffThreadEvent>.Flush();

            Assert.AreEqual(1, c.Received);
            LogAssert.NoUnexpectedReceived();
        }
    }
}
