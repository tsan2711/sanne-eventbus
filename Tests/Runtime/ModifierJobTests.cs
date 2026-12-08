#pragma warning disable 618
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.TestTools;
using Sanne.EventBus;

namespace Sanne.EventBus.Tests
{

    [Event(15, EventStorage.Native)]
    public struct JobFedEvent { public int V; }

    public class ModifierJobTests
    {
        [Event]
        public struct ModEvent { public int Amount; }

        [SetUp]
        public void SetUp() => EventBus<ModEvent>.Clear();

        [EventModifier(0)]
        class Shield : IEventModifier<ModEvent>
        {
            public void Modify(ref ModEvent e) => e.Amount -= 5;
        }

        [EventModifier(10)]
        class Armor : IEventModifier<ModEvent>
        {
            public void Modify(ref ModEvent e) => e.Amount *= 2;
        }

        class AmountRecorder : IEventListener<ModEvent>
        {
            public readonly List<int> Got = new List<int>();
            public void OnEvent(in ModEvent e) => Got.Add(e.Amount);
        }

        [Test]
        public void ModifierChain_RunsInDeclaredOrder_BeforeListeners()
        {
            var rec = new AmountRecorder();
            EventBus<ModEvent>.Subscribe(rec);

            EventBus<ModEvent>.AddModifier(new Armor());
            EventBus<ModEvent>.AddModifier(new Shield());

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();

            CollectionAssert.AreEqual(new[] { 10 }, rec.Got,
                "modifiers did not run in [EventModifier(n)] order before listeners");
        }

        [Test]
        public void Listener_SeesModifiedValue()
        {
            var rec = new AmountRecorder();
            EventBus<ModEvent>.Subscribe(rec);
            EventBus<ModEvent>.AddModifier(new Shield());

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 7 });
            EventBus<ModEvent>.Flush();

            Assert.AreEqual(2, rec.Got[0], "listener saw the unmodified event");
        }

        [Test]
        public void NoModifier_FlushStillWorks()
        {
            var rec = new AmountRecorder();
            EventBus<ModEvent>.Subscribe(rec);
            EventBus<ModEvent>.Publish(new ModEvent { Amount = 3 });
            EventBus<ModEvent>.Flush();
            Assert.AreEqual(3, rec.Got[0]);
        }

        [Test]
        public void AddModifier_IsIdempotent()
        {
            var rec = new AmountRecorder();
            var shield = new Shield();
            EventBus<ModEvent>.Subscribe(rec);
            EventBus<ModEvent>.AddModifier(shield);
            EventBus<ModEvent>.AddModifier(shield);

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();

            Assert.AreEqual(5, rec.Got[0], "duplicate AddModifier applied the modifier twice");
        }

        [Test]
        public void SameOrder_ModifiersKeepRegistrationOrder()
        {
            var rec = new AmountRecorder();
            EventBus<ModEvent>.Subscribe(rec);
            EventBus<ModEvent>.AddModifier(new PlusOne());
            EventBus<ModEvent>.AddModifier(new TimesTen());

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 1 });
            EventBus<ModEvent>.Flush();

            Assert.AreEqual(20, rec.Got[0], "equal-order modifiers did not keep registration order");
        }

        [EventModifier(0)] class PlusOne : IEventModifier<ModEvent> { public void Modify(ref ModEvent e) => e.Amount += 1; }
        [EventModifier(0)] class TimesTen : IEventModifier<ModEvent> { public void Modify(ref ModEvent e) => e.Amount *= 10; }

        class AddsModifierWhileDispatching : IEventListener<ModEvent>
        {
            public readonly PlusOne Added = new PlusOne();
            public void OnEvent(in ModEvent e) => EventBus<ModEvent>.AddModifier(Added);
        }

        [Test]
        public void AddModifier_DuringDispatch_DefersInsteadOfThrowing()
        {
            var spawner = new AddsModifierWhileDispatching();
            var rec = new AmountRecorder();
            EventBus<ModEvent>.Subscribe(spawner);
            EventBus<ModEvent>.Subscribe(rec);

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 1 });
            EventBus<ModEvent>.Publish(new ModEvent { Amount = 1 });
            EventBus<ModEvent>.Flush();

            CollectionAssert.AreEqual(new[] { 1, 1 }, rec.Got,
                "a modifier added mid-flush changed the pipeline for later events in the same flush");
            Assert.AreEqual(1, EventBus<ModEvent>.ModifierCount,
                "the deferred modifier was not registered, or was registered twice");

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 1 });
            EventBus<ModEvent>.Flush();
            Assert.AreEqual(2, rec.Got[2], "the deferred modifier never took effect on the next flush");
        }

        class RemovesModifierWhileDispatching : IEventListener<ModEvent>
        {
            public IEventModifier<ModEvent> Target;
            public void OnEvent(in ModEvent e) => EventBus<ModEvent>.RemoveModifier(Target);
        }

        [Test]
        public void RemoveModifier_DuringDispatch_DefersInsteadOfThrowing()
        {
            var shield = new Shield();
            var remover = new RemovesModifierWhileDispatching { Target = shield };
            var rec = new AmountRecorder();

            EventBus<ModEvent>.AddModifier(shield);
            EventBus<ModEvent>.Subscribe(remover);
            EventBus<ModEvent>.Subscribe(rec);

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();

            Assert.AreEqual(5, rec.Got[0], "the modifier did not run on the event it was removed during");
            Assert.AreEqual(0, EventBus<ModEvent>.ModifierCount, "the modifier was not removed after the flush");

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();
            Assert.AreEqual(10, rec.Got[1], "the removed modifier still ran on the next flush");
        }

        class ReAddsModifierWhileDispatching : IEventListener<ModEvent>
        {
            public IEventModifier<ModEvent> Target;
            public void OnEvent(in ModEvent e)
            {
                EventBus<ModEvent>.RemoveModifier(Target);
                EventBus<ModEvent>.AddModifier(Target);
            }
        }

        [Test]
        public void RemoveThenAdd_DuringDispatch_LeavesModifierRegisteredOnce()
        {
            var shield = new Shield();
            var rebinder = new ReAddsModifierWhileDispatching { Target = shield };
            var rec = new AmountRecorder();

            EventBus<ModEvent>.AddModifier(shield);
            EventBus<ModEvent>.Subscribe(rebinder);
            EventBus<ModEvent>.Subscribe(rec);

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();
            Assert.AreEqual(1, EventBus<ModEvent>.ModifierCount,
                "remove-then-add inside a flush did not leave exactly one registration");

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();
            Assert.AreEqual(5, rec.Got[1], "the modifier was lost or applied twice after remove-then-add");
        }

        [Test]
        public void ModifierOrder_SurvivesDeferredRegistration()
        {
            var rec = new AmountRecorder();
            EventBus<ModEvent>.Subscribe(new DefersBoth());
            EventBus<ModEvent>.Subscribe(rec);

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();

            EventBus<ModEvent>.Publish(new ModEvent { Amount = 10 });
            EventBus<ModEvent>.Flush();

            Assert.AreEqual(10, rec.Got[1],
                "deferred modifiers ran in registration order instead of [EventModifier(n)] order");
        }

        class DefersBoth : IEventListener<ModEvent>
        {
            bool _done;
            public void OnEvent(in ModEvent e)
            {
                if (_done) return;
                _done = true;
                EventBus<ModEvent>.AddModifier(new Armor());
                EventBus<ModEvent>.AddModifier(new Shield());
            }
        }

        struct WriterJob : IJob
        {
            public NativeQueue<JobFedEvent>.ParallelWriter Writer;
            public int Count;
            public void Execute()
            {
                for (int i = 0; i < Count; i++) Writer.Enqueue(new JobFedEvent { V = i });
            }
        }

        class JobFedRecorder : IEventListener<JobFedEvent>
        {
            public int Got;
            public void OnEvent(in JobFedEvent e) => Got++;
        }

        [UnityTest]
        public IEnumerator JobIngress_Drain_WaitsForProducers()
        {
            var rec = new JobFedRecorder();
            EventBus<JobFedEvent>.Subscribe(rec);

            var job = new WriterJob
            {
                Writer = JobIngress<JobFedEvent>.AsParallelWriter(),
                Count = 100,
            };

            JobIngress<JobFedEvent>.ScheduleProducer(job);

            yield return null;

            EventBus<JobFedEvent>.Unsubscribe(rec);
            Assert.AreEqual(100, rec.Got, "job-written events did not arrive via the single bus");
        }

        [Test]
        public void PublishNativeEvent_FromMainThread_NeedsNoIngress()
        {

            var rec = new JobFedRecorder();
            EventBus<JobFedEvent>.Subscribe(rec);
            EventBus<JobFedEvent>.Publish(new JobFedEvent { V = 1 });
            EventBus<JobFedEvent>.Flush();
            EventBus<JobFedEvent>.Unsubscribe(rec);
            Assert.AreEqual(1, rec.Got);
        }
    }
}
