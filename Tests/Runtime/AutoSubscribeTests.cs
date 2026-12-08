#pragma warning disable 618
using NUnit.Framework;
using UnityEngine;
using Sanne.EventBus;

namespace Sanne.EventBus.Tests
{

    [Event] public struct AutoPingEvent { public int V; }
    [Event] public struct AutoPongEvent { public int V; }

    [AutoSubscribe]
    public partial class AutoView : MonoBehaviour, IEventListener<AutoPingEvent>, IEventListener<AutoPongEvent>
    {
        public int Pings;
        public int Pongs;
        public void OnEvent(in AutoPingEvent e) => Pings++;
        public void OnEvent(in AutoPongEvent e) => Pongs++;
    }

    [AutoSubscribe]
    public partial class AutoService : IEventListener<AutoPingEvent>
    {
        public int Pings;
        public void OnEvent(in AutoPingEvent e) => Pings++;
        public void Start()   => SubscribeEvents();
        public void Dispose() => UnsubscribeEvents();
    }

    [AutoSubscribe]
    public partial class AutoManualView : MonoBehaviour, IEventListener<AutoPingEvent>
    {
        public int Pings;
        public bool EnableRan;
        public void OnEvent(in AutoPingEvent e) => Pings++;

        void OnEnable()
        {
            EnableRan = true;
            SubscribeEvents();
        }

        void OnDisable() => UnsubscribeEvents();
    }

    public class AutoSubscribeTests
    {
        [SetUp]
        public void SetUp()
        {
            EventBus<AutoPingEvent>.Clear();
            EventBus<AutoPongEvent>.Clear();
        }

        private static void PublishPing()
        {
            Events.AutoPing.Publish(new AutoPingEvent { V = 1 });
            EventBus<AutoPingEvent>.Flush();
        }

        [Test]
        public void MonoBehaviour_SubscribesOnEnable_ForEveryListenerInterface()
        {
            var go = new GameObject("auto-view");
            var view = go.AddComponent<AutoView>();

            Assert.AreEqual(1, Events.AutoPing.ListenerCount, "generated OnEnable did not subscribe AutoPingEvent");
            Assert.AreEqual(1, Events.AutoPong.ListenerCount, "generated OnEnable did not subscribe AutoPongEvent");

            PublishPing();
            Events.AutoPong.Publish(new AutoPongEvent());
            EventBus<AutoPongEvent>.Flush();

            Assert.AreEqual(1, view.Pings);
            Assert.AreEqual(1, view.Pongs);

            Object.DestroyImmediate(go);
        }

        [Test]
        public void MonoBehaviour_UnsubscribesOnDisable()
        {
            var go = new GameObject("auto-view");
            var view = go.AddComponent<AutoView>();

            go.SetActive(false);
            Assert.AreEqual(0, Events.AutoPing.ListenerCount, "generated OnDisable did not unsubscribe");

            PublishPing();
            Assert.AreEqual(0, view.Pings, "a disabled component still received events");

            go.SetActive(true);
            PublishPing();
            Assert.AreEqual(1, view.Pings, "re-enabling did not re-subscribe");

            Object.DestroyImmediate(go);
        }

        [Test]
        public void Poco_UsesGeneratedPair_WithItsOwnLifecycle()
        {
            var service = new AutoService();

            service.Start();
            Assert.AreEqual(1, Events.AutoPing.ListenerCount);

            PublishPing();
            Assert.AreEqual(1, service.Pings);

            service.Dispose();
            Assert.AreEqual(0, Events.AutoPing.ListenerCount);

            PublishPing();
            Assert.AreEqual(1, service.Pings, "the service kept receiving events after Dispose");
        }

        [Test]
        public void MonoBehaviour_WithOwnOnEnable_KeepsUserLogicAndStillSubscribes()
        {
            var go = new GameObject("auto-manual");
            var view = go.AddComponent<AutoManualView>();

            Assert.IsTrue(view.EnableRan, "the generator overwrote the user's OnEnable");
            Assert.AreEqual(1, Events.AutoPing.ListenerCount);

            PublishPing();
            Assert.AreEqual(1, view.Pings);

            Object.DestroyImmediate(go);
        }

        [Test]
        public void SubscribeEvents_IsIdempotent()
        {
            var service = new AutoService();
            service.Start();
            service.Start();

            Assert.AreEqual(1, Events.AutoPing.ListenerCount, "double subscribe produced a duplicate listener");

            PublishPing();
            Assert.AreEqual(1, service.Pings, "the listener ran twice for one event");

            service.Dispose();
        }
    }
}
