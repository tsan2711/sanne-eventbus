#pragma warning disable 618
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Sanne.EventBus;

namespace Sanne.EventBus.Tests
{

    [Event] public struct CascadeAlphaEvent { public int PublishedFrame; }
    [Event] public struct CascadeMidEvent { }

    [Event] public struct CycleAEvent { }
    [Event] public struct CycleBEvent { }

    [EventPhaseSet]
    public enum TestPhases
    {
        [Tick(TickSite.FixedUpdate)] FixedLane = 700,
    }

    [Event(TestPhases.FixedLane)]
    public struct FixedLaneEvent { public int V; }

    public class GeneratorRuntimeTests
    {

        class MidListener : IEventListener<CascadeMidEvent>
        {
            public void OnEvent(in CascadeMidEvent e)
                => Events.CascadeAlpha.Publish(new CascadeAlphaEvent { PublishedFrame = Time.frameCount });
        }

        class AlphaListener : IEventListener<CascadeAlphaEvent>
        {
            public readonly List<(int published, int received)> Got = new List<(int, int)>();
            public void OnEvent(in CascadeAlphaEvent e) => Got.Add((e.PublishedFrame, Time.frameCount));
        }

        [UnityTest]
        public IEnumerator SamePhaseCascade_CompletesInOneFrame_RegardlessOfTypeName()
        {
            var mid = new MidListener();
            var alpha = new AlphaListener();
            Events.CascadeMid.Subscribe(mid);
            Events.CascadeAlpha.Subscribe(alpha);

            Events.CascadeMid.Publish(new CascadeMidEvent());
            yield return null;

            Events.CascadeMid.Unsubscribe(mid);
            Events.CascadeAlpha.Unsubscribe(alpha);

            Assert.AreEqual(1, alpha.Got.Count, "cascade event lost or duplicated");
            Assert.AreEqual(alpha.Got[0].published, alpha.Got[0].received,
                "same-phase cascade slipped a frame because of alphabetical flush order — " +
                "the cascade loop (§4.4) is not doing its job");
        }

        class CycleA : IEventListener<CycleAEvent>
        {
            public void OnEvent(in CycleAEvent e) => Events.CycleB.Publish(new CycleBEvent());
        }
        class CycleB : IEventListener<CycleBEvent>
        {
            public void OnEvent(in CycleBEvent e) => Events.CycleA.Publish(new CycleAEvent());
        }

        [UnityTest]
        public IEnumerator CyclicPublish_StopsAfterMaxRounds_AndLogsError()
        {
            var a = new CycleA();
            var b = new CycleB();
            Events.CycleA.Subscribe(a);
            Events.CycleB.Subscribe(b);

            LogAssert.Expect(LogType.Error, new Regex("did not settle"));
            Events.CycleA.Publish(new CycleAEvent());
            yield return null;

            Events.CycleA.Unsubscribe(a);
            Events.CycleB.Unsubscribe(b);
            yield return null;
            yield return null;
        }

        class FacadeRecorder : IEventListener<ManagedProbeEvent>
        {
            public int Got;
            public void OnEvent(in ManagedProbeEvent e) => Got++;
        }

        [UnityTest]
        public IEnumerator Facade_PublishSubscribe_Works()
        {
            var rec = new FacadeRecorder();
            Events.ManagedProbe.Subscribe(rec);
            Events.ManagedProbe.Publish(new ManagedProbeEvent { Value = 9 });
            yield return null;
            Events.ManagedProbe.Unsubscribe(rec);

            Assert.AreEqual(1, rec.Got, "facade path did not deliver");
            Assert.GreaterOrEqual(Events.ManagedProbe.ListenerCount, 0);
        }

        [UnityTest]
        public IEnumerator Facade_CrossAssembly_ReachesOtherAssembliesEvents()
        {

            var got = 0;
            var rec = new CrossAsmRecorder(() => got++);
            Sanne.EventBus.TestsB.Events.ProbeFirst.Subscribe(rec);
            Sanne.EventBus.TestsB.Events.ProbeFirst.Publish(new Sanne.EventBus.TestsB.ProbeFirstEvent { V = 1 });
            yield return null;
            Sanne.EventBus.TestsB.Events.ProbeFirst.Unsubscribe(rec);

            Assert.AreEqual(1, got, "facade for another assembly's event is unreachable");
        }

        class CrossAsmRecorder : IEventListener<Sanne.EventBus.TestsB.ProbeFirstEvent>
        {
            private readonly Action _hit;
            public CrossAsmRecorder(Action hit) { _hit = hit; }
            public void OnEvent(in Sanne.EventBus.TestsB.ProbeFirstEvent e) => _hit();
        }

        class FixedLaneRecorder : IEventListener<FixedLaneEvent>
        {
            public int Got;
            public void OnEvent(in FixedLaneEvent e) => Got++;
        }

        [Test]
        public void PhaseSet_TickReachesManifest()
        {
            var entry = EventBusDriver.Manifests
                .SelectMany(kv => kv.Value)
                .FirstOrDefault(e => e.EventTypeName.EndsWith("FixedLaneEvent"));

            Assert.IsNotNull(entry.EventTypeName, "FixedLaneEvent missing from the pipeline manifest");
            Assert.AreEqual(TickSite.FixedUpdate, entry.Tick,
                "[EventPhaseSet]'s [Tick(FixedUpdate)] did not reach the generated pipeline");
            Assert.AreEqual(700, entry.Phase);
            StringAssert.Contains("GeneratorRuntimeTests.cs", entry.SourceFile, "manifest lost the source location");
        }

        [UnityTest]
        public IEnumerator PhaseSet_FixedLaneEvent_IsDeliveredAtFixedUpdate()
        {
            var rec = new FixedLaneRecorder();
            Events.FixedLane.Subscribe(rec);
            Events.FixedLane.Publish(new FixedLaneEvent { V = 1 });

            float deadline = Time.realtimeSinceStartup + 5f;
            while (rec.Got == 0 && Time.realtimeSinceStartup < deadline) yield return null;

            Events.FixedLane.Unsubscribe(rec);
            Assert.AreEqual(1, rec.Got, "event on a FixedUpdate phase was never delivered");
        }
    }
}
