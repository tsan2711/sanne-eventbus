#pragma warning disable 618
#pragma warning disable SEB008
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Sanne.EventBus;
using UIs = UnityEngine.TestTools.Constraints.Is;

namespace Sanne.EventBus.Tests
{
    [Event(305)] public struct BackLowEvent  { public int V; }
    [Event(310)] public struct BackHighEvent { public int V; }

    public class HardeningTests
    {
        [Event] public struct BufferedEvent { public int V; }
        [Event] public struct QuietEvent    { public int V; }
        [Event] public struct BurstEvent    { public int V; }
        [Event] public struct FloodEvent    { public int V; }

        [SetUp]
        public void SetUp()
        {
            EventBus<BufferedEvent>.Clear();
            EventBus<QuietEvent>.Clear();
            EventBus<BurstEvent>.Clear();
            EventBus<FloodEvent>.Clear();
        }

        class Echo : IEventListener<BufferedEvent>
        {
            public int Got;
            public void OnEvent(in BufferedEvent e)
            {
                Got++;
                if (Got == 1) EventBus<BufferedEvent>.Publish(new BufferedEvent());
            }
        }

        [Test]
        public void PublishDuringFlush_IsProcessedNextFlush()
        {
            var l = new Echo();
            EventBus<BufferedEvent>.Subscribe(l);

            EventBus<BufferedEvent>.Publish(new BufferedEvent());
            EventBus<BufferedEvent>.Flush();
            Assert.AreEqual(1, l.Got, "event published during flush leaked into the same flush — double buffer broken");

            EventBus<BufferedEvent>.Flush();
            Assert.AreEqual(2, l.Got, "event published during flush was lost");
        }

        [UnityTest]
        public IEnumerator SamePhase_TieBreaksByRegistrationOrder()
        {
            var trace = new List<string>();
            bool recording = false;

            EventBusDriver.RegisterPhase(TickSite.Update, 8123, () => { if (recording) trace.Add("first");  return false; });
            EventBusDriver.RegisterPhase(TickSite.Update, 8123, () => { if (recording) trace.Add("second"); return false; });

            yield return null;
            recording = true;
            yield return null;
            yield return null;
            recording = false;

            Assert.GreaterOrEqual(trace.Count, 2, "phases never ran");
            for (int i = 0; i + 1 < trace.Count; i += 2)
            {
                Assert.AreEqual("first",  trace[i],     "same-phase tie-break lost registration order (unstable sort regression)");
                Assert.AreEqual("second", trace[i + 1], "same-phase tie-break lost registration order (unstable sort regression)");
            }
        }

        class BackHighListener : IEventListener<BackHighEvent>
        {
            public int PublishedFrame = -1;
            public void OnEvent(in BackHighEvent e)
            {
                if (PublishedFrame >= 0) return;
                PublishedFrame = Time.frameCount;
                Events.BackLow.Publish(new BackLowEvent());
            }
        }

        class BackLowListener : IEventListener<BackLowEvent>
        {
            public readonly List<int> Frames = new List<int>();
            public void OnEvent(in BackLowEvent e) => Frames.Add(Time.frameCount);
        }

        [UnityTest]
        public IEnumerator BackwardPhasePublish_IsDeferredOneFrame()
        {
            var high = new BackHighListener();
            var low  = new BackLowListener();
            Events.BackHigh.Subscribe(high);
            Events.BackLow.Subscribe(low);

            Events.BackHigh.Publish(new BackHighEvent());
            yield return null;
            yield return null;
            yield return null;

            Events.BackHigh.Unsubscribe(high);
            Events.BackLow.Unsubscribe(low);

            Assert.AreEqual(1, low.Frames.Count, "backward-phase event lost or duplicated");
            Assert.AreEqual(high.PublishedFrame + 1, low.Frames[0],
                "publish into a lower phase must be deferred exactly one frame (SEB008 semantics)");
        }

        class FixedCounter : MonoBehaviour
        {
            public static int Ticks;
            void FixedUpdate() => Ticks++;
        }

        [UnityTest]
        public IEnumerator FixedUpdatePhase_RunsOncePerPhysicsTick()
        {
            int flushes = 0;
            bool recording = false;
            EventBusDriver.RegisterPhase(TickSite.FixedUpdate, 8127, () => { if (recording) flushes++; return false; });

            var go = new GameObject("fixed-counter");
            go.AddComponent<FixedCounter>();
            yield return null;

            FixedCounter.Ticks = 0;
            flushes = 0;
            recording = true;
            yield return new WaitForSeconds(0.5f);
            recording = false;
            int ticks = FixedCounter.Ticks;
            Object.DestroyImmediate(go);

            Assert.Greater(ticks, 0, "physics never ticked — vacuous test");
            Assert.That(flushes, NUnit.Framework.Is.InRange(ticks - 1, ticks + 1),
                $"FixedUpdate phase flushed {flushes} times for {ticks} physics ticks");
        }

        [Test]
        public void PlayerLoop_Restore_RemovesAllSanneNodes()
        {
            int CountSanneNodes(PlayerLoopSystem s)
            {
                int n = 0;
                if (s.type != null && s.type.FullName != null &&
                    s.type.FullName.StartsWith("Sanne.EventBus.EventBusDriver")) n++;
                if (s.subSystemList != null)
                    foreach (var child in s.subSystemList) n += CountSanneNodes(child);
                return n;
            }

            var root = PlayerLoop.GetCurrentPlayerLoop();
            Assert.Greater(CountSanneNodes(root), 0, "driver not installed — vacuous test");

            var remove = typeof(EventBusDriver).GetMethod("RemoveOurNodes",
                BindingFlags.NonPublic | BindingFlags.Static);
            object[] args = { root };
            remove.Invoke(null, args);
            root = (PlayerLoopSystem)args[0];

            Assert.AreEqual(0, CountSanneNodes(root),
                "RemoveOurNodes left Sanne nodes behind — PlayerLoop would leak after exit play mode");
        }

        class QuietCounter : IEventListener<QuietEvent>
        {
            public int Got;
            public void OnEvent(in QuietEvent e) => Got++;
        }

        [Test]
        public void NoModifier_ZeroOverhead()
        {
            var c = new QuietCounter();
            EventBus<QuietEvent>.Subscribe(c);

            for (int i = 0; i < 64; i++) EventBus<QuietEvent>.Publish(new QuietEvent());
            EventBus<QuietEvent>.Flush();
            EventBus<QuietEvent>.Publish(new QuietEvent());
            EventBus<QuietEvent>.Flush();

            Assert.That(() =>
            {
                EventBus<QuietEvent>.Publish(new QuietEvent());
                EventBus<QuietEvent>.Flush();
            }, UIs.Not.AllocatingGCMemory(), "publish+flush with no modifier allocated after warmup");

            Assert.AreEqual(66, c.Got);
        }

        [Test]
        public void Queue_TrimsAfterSustainedLowUsage()
        {
            for (int i = 0; i < 1000; i++) EventBus<BurstEvent>.Publish(new BurstEvent());
            EventBus<BurstEvent>.Flush();
            Assert.AreEqual(1000, EventBus<BurstEvent>.QueuePeak, "high-water mark not tracked");

            for (int i = 0; i < EventBus<BurstEvent>.TrimStreak; i++) EventBus<BurstEvent>.Flush();

            Assert.Less(EventBus<BurstEvent>.QueuePeak, EventBus<BurstEvent>.TrimPeakFloor,
                "high-water mark never reset — TrimExcess did not run after sustained low usage (P1)");
        }

        class PausedFixedRecorder : IEventListener<FixedLaneEvent>
        {
            public int Got;
            public void OnEvent(in FixedLaneEvent e) => Got++;
        }

        [UnityTest]
        public IEnumerator TimeScaleZero_FixedPhaseEventIsDeferred_NotLost()
        {
            var rec = new PausedFixedRecorder();
            Events.FixedLane.Subscribe(rec);
            Time.timeScale = 0f;
            yield return null;
            yield return null;

            Events.FixedLane.Publish(new FixedLaneEvent { V = 77 });
            for (int i = 0; i < 5; i++) yield return null;
            int during = rec.Got;

            Time.timeScale = 1f;
            float deadline = Time.realtimeSinceStartup + 5f;
            while (rec.Got == 0 && Time.realtimeSinceStartup < deadline) yield return null;

            Events.FixedLane.Unsubscribe(rec);
            Time.timeScale = 1f;

            Assert.AreEqual(0, during, "a FixedUpdate phase flushed while timeScale = 0");
            Assert.AreEqual(1, rec.Got, "event published during timeScale = 0 was lost instead of deferred");
        }

        [Test]
        public void RunawayQueue_LogsErrorOnce()
        {
            LogAssert.Expect(LogType.Error, new Regex("running away"));
            for (int i = 0; i <= EventBus<FloodEvent>.RunawayThreshold + 10; i++)
                EventBus<FloodEvent>.Publish(new FloodEvent());

            EventBus<FloodEvent>.Flush();
            LogAssert.NoUnexpectedReceived();
        }
    }
}
