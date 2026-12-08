#pragma warning disable 618
using System.Collections.Generic;
using NUnit.Framework;
using Sanne.EventBus;
using Sanne.EventBus.TestSupport;

namespace Sanne.EventBus.Tests
{

    [EventPhaseSet]
    public enum SupportPhases
    {
        Combat  = 620,
        Scoring = 640,
        State   = 660,
    }

    public static class SupportOuter
    {
        [Event(SupportPhases.Combat)] public struct SupportNestedEvent { public int V; }
    }

    [Event(SupportPhases.Combat)]  public struct SupportCombatEvent  { public int V; }
    [Event(SupportPhases.Scoring)] public struct SupportScoringEvent { public int V; }
    [Event(SupportPhases.State)]   public struct SupportStateEvent   { public int V; }

    public class TestSupportTests
    {
        class OrderTrace :
            IEventListener<SupportCombatEvent>,
            IEventListener<SupportScoringEvent>,
            IEventListener<SupportStateEvent>
        {
            public readonly List<string> Order = new List<string>();
            public void OnEvent(in SupportCombatEvent e)  => Order.Add("combat");
            public void OnEvent(in SupportScoringEvent e) => Order.Add("scoring");
            public void OnEvent(in SupportStateEvent e)   => Order.Add("state");
        }

        class Cascader : IEventListener<SupportCombatEvent>
        {
            public void OnEvent(in SupportCombatEvent e)
                => Events.SupportScoring.Publish(new SupportScoringEvent { V = e.V });
        }

        [SetUp]
        public void SetUp() => SanneTest.ResetAll();

        [TearDown]
        public void TearDown() => SanneTest.ResetAll();

        [Test]
        public void EnsureBootstrapped_IsIdempotent()
        {
            SanneTest.EnsureBootstrapped();
            SanneTest.EnsureBootstrapped();

            var trace = new OrderTrace();
            Events.SupportCombat.Subscribe(trace);
            Events.SupportCombat.Publish(new SupportCombatEvent { V = 1 });
            SanneTest.FlushFrame();

            Assert.AreEqual(1, trace.Order.Count,
                "bootstrap ran twice — the phase was registered twice and flushed twice per frame");
        }

        [Test]
        public void FlushFrame_DeliversInPhaseOrder_RegardlessOfPublishOrder()
        {
            var trace = new OrderTrace();
            Events.SupportCombat.Subscribe(trace);
            Events.SupportScoring.Subscribe(trace);
            Events.SupportState.Subscribe(trace);

            Events.SupportState.Publish(new SupportStateEvent());
            Events.SupportScoring.Publish(new SupportScoringEvent());
            Events.SupportCombat.Publish(new SupportCombatEvent());

            SanneTest.FlushFrame();

            CollectionAssert.AreEqual(new[] { "combat", "scoring", "state" }, trace.Order,
                "phase ordering is the product's headline guarantee and it did not hold");
        }

        [Test]
        public void FlushFrame_CompletesCascadeWithinOneFrame()
        {
            var trace = new OrderTrace();
            Events.SupportCombat.Subscribe(new Cascader());
            Events.SupportScoring.Subscribe(trace);

            Events.SupportCombat.Publish(new SupportCombatEvent { V = 5 });
            SanneTest.FlushFrame();

            CollectionAssert.AreEqual(new[] { "scoring" }, trace.Order,
                "an event published from an earlier phase did not reach its later phase in the same frame");
        }

        [Test]
        public void FlushPhase_RunsOnlyThatPhase()
        {
            var trace = new OrderTrace();
            Events.SupportCombat.Subscribe(trace);
            Events.SupportScoring.Subscribe(trace);

            Events.SupportCombat.Publish(new SupportCombatEvent());
            Events.SupportScoring.Publish(new SupportScoringEvent());

            SanneTest.FlushPhase(SupportPhases.Combat);
            CollectionAssert.AreEqual(new[] { "combat" }, trace.Order);

            SanneTest.FlushPhase(SupportPhases.Scoring);
            CollectionAssert.AreEqual(new[] { "combat", "scoring" }, trace.Order);
        }

        [Test]
        public void AssertNoListeners_PassesOnACleanBus()
        {
            SanneTest.ResetAll();
            Assert.DoesNotThrow(SanneTest.AssertNoListeners);
        }

        [Test]
        public void AssertNoListeners_CatchesAPocoThatNeverUnsubscribed()
        {
            var trace = new OrderTrace();
            Events.SupportCombat.Subscribe(trace);

            var ex = Assert.Throws<SanneListenerLeakException>(SanneTest.AssertNoListeners);
            StringAssert.Contains("SupportCombatEvent", ex.Message,
                "the leak report must name the event type, otherwise it is not actionable");

            Events.SupportCombat.Unsubscribe(trace);
            Assert.DoesNotThrow(SanneTest.AssertNoListeners);
        }

        class NestedListener : IEventListener<SupportOuter.SupportNestedEvent>
        {
            public int Received;
            public void OnEvent(in SupportOuter.SupportNestedEvent e) => Received++;
        }

        [Test]
        public void AssertNoListeners_SeesEventStructsNestedInAType()
        {
            var l = new NestedListener();
            Events.SupportNested.Subscribe(l);

            var ex = Assert.Throws<SanneListenerLeakException>(SanneTest.AssertNoListeners);
            StringAssert.Contains("SupportNestedEvent", ex.Message,
                "a nested event type resolved to zero listeners — the assert would pass while leaking");

            Events.SupportNested.Unsubscribe(l);
            Assert.DoesNotThrow(SanneTest.AssertNoListeners);
        }

        [Test]
        public void NestedEvent_StillFlushesInItsPhase()
        {
            var l = new NestedListener();
            Events.SupportNested.Subscribe(l);
            Events.SupportNested.Publish(new SupportOuter.SupportNestedEvent { V = 1 });

            SanneTest.FlushFrame();

            Assert.AreEqual(1, l.Received);
            Events.SupportNested.Unsubscribe(l);
        }

        [Test]
        public void ResetAll_DropsListenersAndQueues()
        {
            var trace = new OrderTrace();
            Events.SupportCombat.Subscribe(trace);
            Events.SupportCombat.Publish(new SupportCombatEvent());

            SanneTest.ResetAll();
            SanneTest.FlushFrame();

            Assert.AreEqual(0, trace.Order.Count, "state survived ResetAll — tests will contaminate each other");
            Assert.AreEqual(0, Events.SupportCombat.ListenerCount);
        }
    }
}
