#pragma warning disable 618
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Sanne.EventBus;
using Sanne.EventBus.TestSupport;

namespace Sanne.EventBus.Tests
{

    [EventPhaseSet]
    public enum ContainmentPhases
    {
        First  = 630,
        Second = 650,
    }

    [Event(ContainmentPhases.First)]  public struct ContainFirstEvent  { public int V; }
    [Event(ContainmentPhases.Second)] public struct ContainSecondEvent { public int V; }

    public class ExceptionContainmentTests
    {
        class Thrower : IEventListener<ContainFirstEvent>
        {
            public int Calls;
            public void OnEvent(in ContainFirstEvent e)
            {
                Calls++;
                throw new InvalidOperationException("listener blew up");
            }
        }

        class Recorder : IEventListener<ContainFirstEvent>, IEventListener<ContainSecondEvent>
        {
            public readonly List<int> First  = new List<int>();
            public readonly List<int> Second = new List<int>();
            public void OnEvent(in ContainFirstEvent e)  => First.Add(e.V);
            public void OnEvent(in ContainSecondEvent e) => Second.Add(e.V);
        }

        [EventModifier(0)]
        class ThrowingModifier : IEventModifier<ContainFirstEvent>
        {
            public void Modify(ref ContainFirstEvent e) => throw new InvalidOperationException("modifier blew up");
        }

        [EventModifier(10)]
        class CountingModifier : IEventModifier<ContainFirstEvent>
        {
            public int Calls;
            public void Modify(ref ContainFirstEvent e) { Calls++; e.V += 100; }
        }

        [SetUp]
        public void SetUp() => SanneTest.ResetAll();

        [TearDown]
        public void TearDown() => SanneTest.ResetAll();

        // Asserts the report a human reads, not just that something was logged: LogAssert matches the
        // log's message line, so a pattern spanning context AND cause only passes while the culprit's
        // name, the event's name and the original exception all reach that first line. Naming the
        // listener in an inner exception would push it into the stack trace and fail here.
        private static void ExpectListenerThrew(int times)
        {
            for (int i = 0; i < times; i++)
                LogAssert.Expect(LogType.Exception,
                    new Regex("Listener Thrower threw while handling ContainFirstEvent .* listener blew up"));
        }

        [Test]
        public void ListenerException_DoesNotStopTheOtherListeners()
        {
            var thrower  = new Thrower();
            var recorder = new Recorder();
            Events.ContainFirst.Subscribe(thrower);
            Events.ContainFirst.Subscribe(recorder);

            Events.ContainFirst.Publish(new ContainFirstEvent { V = 1 });
            ExpectListenerThrew(1);
            SanneTest.FlushFrame();

            Assert.AreEqual(1, thrower.Calls);
            CollectionAssert.AreEqual(new[] { 1 }, recorder.First,
                "a listener that threw took the listeners after it down with it");
        }

        [Test]
        public void ListenerException_DoesNotDropTheRestOfTheQueue()
        {
            var thrower  = new Thrower();
            var recorder = new Recorder();
            Events.ContainFirst.Subscribe(thrower);
            Events.ContainFirst.Subscribe(recorder);

            Events.ContainFirst.Publish(new ContainFirstEvent { V = 1 });
            Events.ContainFirst.Publish(new ContainFirstEvent { V = 2 });
            Events.ContainFirst.Publish(new ContainFirstEvent { V = 3 });
            ExpectListenerThrew(3);
            SanneTest.FlushFrame();

            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, recorder.First,
                "events queued behind the failing one were dropped for the frame");
        }

        [Test]
        public void ListenerException_DoesNotSkipTheRemainingPhases()
        {
            var thrower  = new Thrower();
            var recorder = new Recorder();
            Events.ContainFirst.Subscribe(thrower);
            Events.ContainSecond.Subscribe(recorder);

            Events.ContainFirst.Publish(new ContainFirstEvent { V = 1 });
            Events.ContainSecond.Publish(new ContainSecondEvent { V = 9 });
            ExpectListenerThrew(1);
            SanneTest.FlushFrame();

            CollectionAssert.AreEqual(new[] { 9 }, recorder.Second,
                "an exception in an earlier phase cancelled every later phase in the frame");
        }

        [Test]
        public void ModifierException_DoesNotStopLaterModifiersOrListeners()
        {
            var counting = new CountingModifier();
            var recorder = new Recorder();
            Events.ContainFirst.AddModifier(new ThrowingModifier());
            Events.ContainFirst.AddModifier(counting);
            Events.ContainFirst.Subscribe(recorder);

            Events.ContainFirst.Publish(new ContainFirstEvent { V = 1 });
            LogAssert.Expect(LogType.Exception,
                new Regex("Modifier ThrowingModifier threw while handling ContainFirstEvent .* modifier blew up"));
            SanneTest.FlushFrame();

            Assert.AreEqual(1, counting.Calls, "the modifier after the failing one never ran");
            CollectionAssert.AreEqual(new[] { 101 }, recorder.First,
                "listeners never saw the event because a modifier threw");
        }

        [Test]
        public void ContainmentIsNotConditionalOnBuildConfiguration()
        {
            bool devDefinesOn = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            devDefinesOn = true;
#endif
            var thrower  = new Thrower();
            var recorder = new Recorder();
            Events.ContainFirst.Subscribe(thrower);
            Events.ContainFirst.Subscribe(recorder);

            Events.ContainFirst.Publish(new ContainFirstEvent { V = 1 });
            ExpectListenerThrew(1);

            Assert.DoesNotThrow(() => SanneTest.FlushFrame(),
                "Flush let the exception escape" +
                (devDefinesOn ? " (editor/dev defines on)" : " (release defines)"));

            CollectionAssert.AreEqual(new[] { 1 }, recorder.First);
        }
    }
}
