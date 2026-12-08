using System;
using Unity.Collections;
using Unity.Jobs;

#pragma warning disable 618

namespace Sanne.EventBus
{

    [Obsolete("Call through the generated Events.<Name> facade — AsParallelWriter/AddProducer/" +
              "ScheduleProducer are emitted for any event declared EventStorage.Native — instead of " +
              "JobIngress<T> directly, for the same reason as EventBus<T>.")]
    public static class JobIngress<T> where T : unmanaged
    {
        private static NativeQueue<T> _queue;
        private static JobHandle      _producers;

        public static void Initialize()
        {
            if (_queue.IsCreated || EventBusDriver.IsShuttingDown) return;
            _queue = new NativeQueue<T>(Allocator.Persistent);
        }

        public static NativeQueue<T>.ParallelWriter AsParallelWriter()
        {

            if (EventBusDriver.IsShuttingDown)
                throw new InvalidOperationException(
                    $"{typeof(T).Name}: the bus has shut down — no more ParallelWriters are handed out.");
            if (!_queue.IsCreated)
                throw new InvalidOperationException(
                    $"{typeof(T).Name}: JobIngress was never initialized. Is this event declared " +
                    "EventStorage.Native? The writer only exists after the bus starts up " +
                    "(RuntimeInitializeLoadType.BeforeSceneLoad).");
            return _queue.AsParallelWriter();
        }

        public static void AddProducer(JobHandle handle)
            => _producers = JobHandle.CombineDependencies(_producers, handle);

        public static JobHandle ScheduleProducer<TJob>(TJob job, JobHandle deps = default)
            where TJob : struct, IJob
        {
            var handle = job.Schedule(deps);
            AddProducer(handle);
            return handle;
        }

        public static JobHandle ScheduleProducer<TJob>(TJob job, int arrayLength, int innerloopBatchCount, JobHandle deps = default)
            where TJob : struct, IJobParallelFor
        {
            var handle = job.Schedule(arrayLength, innerloopBatchCount, deps);
            AddProducer(handle);
            return handle;
        }

        public static bool Drain()
        {
            if (!_queue.IsCreated) return false;

            _producers.Complete();
            _producers = default;

            bool any = false;
            while (_queue.TryDequeue(out var e))
            {
                EventBus<T>.Publish(e);
                any = true;
            }
            return any;
        }

        public static void Dispose()
        {
            _producers.Complete();
            _producers = default;
            if (_queue.IsCreated) _queue.Dispose();
        }
    }
}
