#pragma warning disable 618
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.TestTools;
using Sanne.EventBus;
using Sanne.EventBus.TestsB;

namespace Sanne.EventBus.Tests
{
    public class DriverTests
    {

        [Test]
        public void PlayerLoop_HasExactlyOneNodePerTickSite()
        {
            var counts = new Dictionary<string, int>();
            void Walk(PlayerLoopSystem s)
            {
                if (s.type != null && s.type.FullName != null &&
                    s.type.FullName.StartsWith("Sanne.EventBus.EventBusDriver"))
                {
                    counts.TryGetValue(s.type.Name, out int c);
                    counts[s.type.Name] = c + 1;
                }
                if (s.subSystemList != null)
                    foreach (var child in s.subSystemList) Walk(child);
            }
            Walk(PlayerLoop.GetCurrentPlayerLoop());

            Assert.AreEqual(4, counts.Count, "expected 4 distinct Sanne nodes, got: " + string.Join(",", counts.Keys));
            foreach (var kv in counts)
                Assert.AreEqual(1, kv.Value, "node " + kv.Key + " installed " + kv.Value + " times");
        }

        class GlobalOrderListener :
            IEventListener<ProbeFirstEvent>,
            IEventListener<BatchedProbeEvent>,
            IEventListener<ManagedProbeEvent>,
            IEventListener<ProbeLastEvent>
        {
            public readonly List<string> Order = new List<string>();
            public void OnEvent(in ProbeFirstEvent e)   => Order.Add("B:0");
            public void OnEvent(in BatchedProbeEvent e) => Order.Add("A:10");
            public void OnEvent(in ManagedProbeEvent e) => Order.Add("A:20");
            public void OnEvent(in ProbeLastEvent e)    => Order.Add("B:30");
        }

        [UnityTest]
        public IEnumerator MultiAssembly_PhaseOrderIsGlobal()
        {
            var l = new GlobalOrderListener();
            EventBus<ProbeFirstEvent>.Subscribe(l);
            EventBus<BatchedProbeEvent>.Subscribe(l);
            EventBus<ManagedProbeEvent>.Subscribe(l);
            EventBus<ProbeLastEvent>.Subscribe(l);

            EventBus<ProbeLastEvent>.Publish(new ProbeLastEvent());
            EventBus<ManagedProbeEvent>.Publish(new ManagedProbeEvent());
            EventBus<BatchedProbeEvent>.Publish(new BatchedProbeEvent());
            EventBus<ProbeFirstEvent>.Publish(new ProbeFirstEvent());

            yield return null;

            EventBus<ProbeFirstEvent>.Unsubscribe(l);
            EventBus<BatchedProbeEvent>.Unsubscribe(l);
            EventBus<ManagedProbeEvent>.Unsubscribe(l);
            EventBus<ProbeLastEvent>.Unsubscribe(l);

            CollectionAssert.AreEqual(new[] { "B:0", "A:10", "A:20", "B:30" }, l.Order,
                "global phase order across assemblies is broken (v1's Register-overwrite bug shape)");
        }

        class LatePublisher : MonoBehaviour
        {
            public int PublishedFrame = -1;
            void LateUpdate()
            {
                if (PublishedFrame >= 0) return;
                PublishedFrame = Time.frameCount;
                EventBus<ManagedProbeEvent>.Publish(new ManagedProbeEvent { Value = 42 });
            }
        }

        class FrameRecorder : IEventListener<ManagedProbeEvent>
        {
            public readonly List<int> Frames = new List<int>();
            public void OnEvent(in ManagedProbeEvent e) => Frames.Add(Time.frameCount);
        }

        [UnityTest]
        public IEnumerator PublishFromLateUpdate_IsFlushedSameFrame()
        {
            var rec = new FrameRecorder();
            EventBus<ManagedProbeEvent>.Subscribe(rec);
            var go = new GameObject("late-publisher");
            var pub = go.AddComponent<LatePublisher>();

            yield return null;
            yield return null;

            EventBus<ManagedProbeEvent>.Unsubscribe(rec);
            UnityEngine.Object.DestroyImmediate(go);

            Assert.AreEqual(1, rec.Frames.Count, "event lost or duplicated");
            Assert.AreEqual(pub.PublishedFrame, rec.Frames[0],
                "publish from user LateUpdate was deferred one frame — the v1 driver bug");
        }

        [UnityTest]
        public IEnumerator TickSites_RunInEnumOrder_WithinOneFrame()
        {
            var trace = new List<TickSite>();
            bool recording = false;

            EventBusDriver.RegisterPhase(TickSite.EarlyUpdate, 9990, () => { if (recording) trace.Add(TickSite.EarlyUpdate); return false; });
            EventBusDriver.RegisterPhase(TickSite.FixedUpdate, 9991, () => { if (recording) trace.Add(TickSite.FixedUpdate); return false; });
            EventBusDriver.RegisterPhase(TickSite.Update,      9992, () => { if (recording) trace.Add(TickSite.Update);      return false; });
            EventBusDriver.RegisterPhase(TickSite.LateUpdate,  9993, () => { if (recording) trace.Add(TickSite.LateUpdate);  return false; });

            yield return null;
            recording = true;

            float until = Time.realtimeSinceStartup + 0.6f;
            while (Time.realtimeSinceStartup < until) yield return null;
            recording = false;

            var frames = new List<List<TickSite>>();
            foreach (var site in trace)
            {
                if (site == TickSite.EarlyUpdate || frames.Count == 0) frames.Add(new List<TickSite>());
                frames[frames.Count - 1].Add(site);
            }

            int fixedTotal = 0, complete = 0;
            for (int f = 1; f < frames.Count - 1; f++)
            {
                var fr = frames[f];

                Assert.AreEqual(TickSite.EarlyUpdate, fr[0], "frame " + f + " does not start with Early");
                Assert.AreEqual(TickSite.LateUpdate, fr[fr.Count - 1], "frame " + f + " does not end with Late");
                Assert.AreEqual(TickSite.Update, fr[fr.Count - 2], "frame " + f + ": Update not right before Late");
                for (int i = 1; i < fr.Count - 2; i++)
                {
                    Assert.AreEqual(TickSite.FixedUpdate, fr[i],
                        "frame " + f + ": unexpected " + fr[i] + " in the fixed segment");
                    fixedTotal++;
                }
                complete++;
            }

            Assert.Greater(complete, 10, "not enough complete frames captured");
            Assert.Greater(fixedTotal, 0, "physics never ticked during the window — vacuous test");
        }

        class DestroyedMbListener : MonoBehaviour, IEventListener<ListenerTests.TestEvent>
        {
            public static int Received;
            public void OnEvent(in ListenerTests.TestEvent e) => Received++;
        }

        [Test]
        public void DestroyedListener_IsAutoRemoved_WithError()
        {
            EventBus<ListenerTests.TestEvent>.Clear();
            DestroyedMbListener.Received = 0;

            var go = new GameObject("doomed");
            var l = go.AddComponent<DestroyedMbListener>();
            EventBus<ListenerTests.TestEvent>.Subscribe(l);
            UnityEngine.Object.DestroyImmediate(go);

            EventBus<ListenerTests.TestEvent>.Publish(new ListenerTests.TestEvent { Value = 1 });
            LogAssert.Expect(LogType.Error, new Regex("was destroyed without unsubscribing"));
            EventBus<ListenerTests.TestEvent>.Flush();
            Assert.AreEqual(0, DestroyedMbListener.Received, "a destroyed listener still received the event");

            EventBus<ListenerTests.TestEvent>.Publish(new ListenerTests.TestEvent { Value = 2 });
            EventBus<ListenerTests.TestEvent>.Flush();
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void RegisterPipeline_ConflictingTick_ThrowsNamingBothAssemblies()
        {
            var a = new[] { new EventPipelineEntry("Fake.X", "Fake.X", "X", 8997, TickSite.FixedUpdate, EventStorage.Managed, "a.cs", 1) };
            var b = new[] { new EventPipelineEntry("Fake.Y", "Fake.Y", "Y", 8997, TickSite.LateUpdate, EventStorage.Managed, "b.cs", 1) };

            try
            {
                EventBusDriver.RegisterPipeline("FakeAssemblyA", a);
                var ex = Assert.Throws<InvalidOperationException>(
                    () => EventBusDriver.RegisterPipeline("FakeAssemblyB", b));

                StringAssert.Contains("FakeAssemblyA", ex.Message);
                StringAssert.Contains("FakeAssemblyB", ex.Message);
            }
            finally
            {
                // Registration is permanent for the domain. These two manifests name types that do not
                // exist, so leaving them behind makes AssertNoListeners throw for every test that runs
                // after this one — it refuses to report a pass it could not verify.
                EventBusDriver.UnregisterPipeline("FakeAssemblyA");
                EventBusDriver.UnregisterPipeline("FakeAssemblyB");
            }
        }
    }
}
