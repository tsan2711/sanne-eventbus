using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Sanne.EventBus
{

    [Obsolete("Call through the generated Events.<Name> facade (emitted in the event's own namespace) " +
              "instead of EventBus<T> directly. The facade is the path you cannot get wrong, and it is " +
              "what lets v2.1 move the core to world instances without breaking callers.")]
    public static class EventBus<T> where T : struct
    {
        private static readonly Queue<T>[] _queues = { new Queue<T>(32), new Queue<T>(32) };
        private static int _writeIndex = 0;

        private static readonly List<IEventListener<T>>            _listeners     = new(64);
        private static readonly HashSet<IEventListener<T>>         _set           = new(64);
        private static readonly List<IEventListener<T>>            _pendingAdds   = new(16);
        private static readonly HashSet<IEventListener<T>>         _pendingAddSet = new(16);

        private static readonly Dictionary<IEventListener<T>, int> _pendingRems   = new(16);

        private struct ModifierEntry
        {
            public int               Order;
            public int               Seq;
            public IEventModifier<T> Modifier;
        }

        private static readonly List<ModifierEntry> _modifiers = new(4);
        private static int _modifierSeq;

        private static readonly List<IEventModifier<T>>            _pendingModAdds = new(4);
        private static readonly Dictionary<IEventModifier<T>, int> _pendingModRems = new(4);

        private static bool _isDispatching;
        private static bool _hasOrderedListeners;

        internal const int RunawayThreshold = 10000;
        internal const int TrimPeakFloor    = 256;
        internal const int TrimStreak       = 300;

        internal static int QueuePeak;
        private static int  _lowStreak;
        private static bool _runawayWarned;

        public static int QueuedCount    => _queues[0].Count + _queues[1].Count;
        public static int ModifierCount  => _modifiers.Count + _pendingModAdds.Count - _pendingModRems.Count;
        public static int LastFlushCount { get; private set; }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static bool WrongThread(string op)
        {
            int main = EventBusDriver.MainThreadId;
            if (main == 0 || Thread.CurrentThread.ManagedThreadId == main) return false;

            Debug.LogError(
                $"[Sanne] {typeof(T).Name}.{op} was called from a worker thread " +
                $"(id {Thread.CurrentThread.ManagedThreadId}, main is {main}). The bus is single-threaded on " +
                "the main thread: its queue and listener list are not thread-safe, so a cross-thread call " +
                "corrupts state silently. This call was ignored. To publish from a job, declare the event " +
                "[Event(phase, EventStorage.Native)] and use Events.<Name>.AsParallelWriter() / " +
                "ScheduleProducer(). From a Task or async continuation, return to the main thread first.");
            return true;
        }
#endif

        public static void Clear()
        {
            _queues[0].Clear();
            _queues[1].Clear();
            _writeIndex    = 0;
            _isDispatching = false;
            _hasOrderedListeners = false;
            _listeners.Clear();    _set.Clear();
            _pendingAdds.Clear();  _pendingAddSet.Clear();
            _pendingRems.Clear();
            _modifiers.Clear();
            _pendingModAdds.Clear();
            _pendingModRems.Clear();
            _modifierSeq = 0;
            QueuePeak      = 0;
            _lowStreak     = 0;
            _runawayWarned = false;
            LastFlushCount = 0;
        }

        public static void Subscribe(IEventListener<T> listener) => TrySubscribe(listener);

        public static void Subscribe(IEventListener<T> listener, EventScope scope)
        {
            if (scope == null) throw new ArgumentNullException(nameof(scope));
            scope.ThrowIfDisposed(typeof(T));
            if (TrySubscribe(listener)) scope.Add(() => Unsubscribe(listener));
        }

        private static bool TrySubscribe(IEventListener<T> listener)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (WrongThread(nameof(Subscribe))) return false;
#endif

            if (_isDispatching)
            {

                if (_pendingRems.TryGetValue(listener, out int slot))
                {
                    _listeners[slot] = listener;
                    _pendingRems.Remove(listener);
                    return false;
                }
                if (_set.Contains(listener)) return false;
                if (_pendingAddSet.Add(listener)) { _pendingAdds.Add(listener); return true; }
                return false;
            }

            if (!_set.Add(listener)) return false;
            InsertListener(listener);
            return true;
        }

        private static void InsertListener(IEventListener<T> listener)
        {
            int order = ListenerOrderCache.OrderOf(listener);

            if (!_hasOrderedListeners)
            {
                if (order == 0) { _listeners.Add(listener); return; }
                _hasOrderedListeners = true;
            }

            int idx = _listeners.Count;
            while (idx > 0 && ListenerOrderCache.OrderOf(_listeners[idx - 1]) > order) idx--;
            _listeners.Insert(idx, listener);
        }

        public static void Unsubscribe(IEventListener<T> listener)
        {
            if (listener == null) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (WrongThread(nameof(Unsubscribe))) return;
#endif

            if (_isDispatching)
            {
                if (_pendingAddSet.Remove(listener)) { _pendingAdds.Remove(listener); return; }
                if (!_set.Contains(listener) || _pendingRems.ContainsKey(listener)) return;

                int idx = _listeners.IndexOf(listener);
                if (idx < 0) return;
                _listeners[idx] = null;
                _pendingRems[listener] = idx;
                return;
            }

            if (!_set.Remove(listener)) return;
            int i = _listeners.IndexOf(listener);
            if (i >= 0) _listeners.RemoveAt(i);
        }

        public static int SweepDestroyed(List<string> report = null)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (WrongThread(nameof(SweepDestroyed))) return 0;
#endif
            int removed = 0;

            for (int i = _listeners.Count - 1; i >= 0; i--)
            {
                var l = _listeners[i];
                if (!IsDestroyed(l)) continue;
                report?.Add($"{typeof(T).Name} — {l.GetType().Name}");
                Unsubscribe(l);
                removed++;
            }

            for (int i = _pendingAdds.Count - 1; i >= 0; i--)
            {
                var l = _pendingAdds[i];
                if (!IsDestroyed(l)) continue;
                report?.Add($"{typeof(T).Name} — {l.GetType().Name}");
                Unsubscribe(l);
                removed++;
            }

            for (int i = _modifiers.Count - 1; i >= 0; i--)
            {
                var m = _modifiers[i].Modifier;
                if (!IsDestroyedModifier(m)) continue;
                report?.Add($"{typeof(T).Name} — {m.GetType().Name} (modifier)");
                RemoveModifier(m);
                removed++;
            }

            for (int i = _pendingModAdds.Count - 1; i >= 0; i--)
            {
                var m = _pendingModAdds[i];
                if (!IsDestroyedModifier(m)) continue;
                report?.Add($"{typeof(T).Name} — {m.GetType().Name} (modifier)");
                RemoveModifier(m);
                removed++;
            }

            return removed;
        }

        private static bool IsDestroyed(IEventListener<T> listener)
        {
            if (listener == null) return false;
            return listener is UnityEngine.Object uo && uo == null;
        }

        private static bool IsDestroyedModifier(IEventModifier<T> modifier)
        {
            if (modifier == null) return false;
            return modifier is UnityEngine.Object uo && uo == null;
        }

        public static void AddModifier(IEventModifier<T> modifier) => TryAddModifier(modifier);

        public static void AddModifier(IEventModifier<T> modifier, EventScope scope)
        {
            if (scope == null) throw new ArgumentNullException(nameof(scope));
            scope.ThrowIfDisposed(typeof(T));
            if (TryAddModifier(modifier)) scope.Add(() => RemoveModifier(modifier));
        }

        private static bool TryAddModifier(IEventModifier<T> modifier)
        {
            if (modifier == null) throw new ArgumentNullException(nameof(modifier));
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (WrongThread(nameof(AddModifier))) return false;
#endif
            if (_isDispatching)
            {
                if (_pendingModRems.TryGetValue(modifier, out int slot))
                {
                    var revived = _modifiers[slot];
                    revived.Modifier = modifier;
                    _modifiers[slot] = revived;
                    _pendingModRems.Remove(modifier);
                    return false;
                }
                if (IndexOfModifier(modifier) >= 0) return false;
                for (int i = 0; i < _pendingModAdds.Count; i++)
                    if (ReferenceEquals(_pendingModAdds[i], modifier)) return false;

                _pendingModAdds.Add(modifier);
                return true;
            }

            if (IndexOfModifier(modifier) >= 0) return false;
            InsertModifier(modifier);
            return true;
        }

        private static int IndexOfModifier(IEventModifier<T> modifier)
        {
            for (int i = 0; i < _modifiers.Count; i++)
                if (ReferenceEquals(_modifiers[i].Modifier, modifier)) return i;
            return -1;
        }

        private static void InsertModifier(IEventModifier<T> modifier)
        {
            int order = 0;
            var attrs = modifier.GetType().GetCustomAttributes(typeof(EventModifierAttribute), inherit: false);
            if (attrs.Length > 0) order = ((EventModifierAttribute)attrs[0]).Order;

            var entry = new ModifierEntry { Order = order, Seq = _modifierSeq++, Modifier = modifier };
            int idx = _modifiers.Count;
            while (idx > 0 && _modifiers[idx - 1].Order > order) idx--;
            _modifiers.Insert(idx, entry);
        }

        public static void RemoveModifier(IEventModifier<T> modifier)
        {
            if (modifier == null) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (WrongThread(nameof(RemoveModifier))) return;
#endif
            if (_isDispatching)
            {
                for (int i = _pendingModAdds.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(_pendingModAdds[i], modifier)) continue;
                    _pendingModAdds.RemoveAt(i);
                    return;
                }
                if (_pendingModRems.ContainsKey(modifier)) return;

                int slot = IndexOfModifier(modifier);
                if (slot < 0) return;
                var cleared = _modifiers[slot];
                cleared.Modifier = null;
                _modifiers[slot] = cleared;
                _pendingModRems[modifier] = slot;
                return;
            }

            int idx = IndexOfModifier(modifier);
            if (idx >= 0) _modifiers.RemoveAt(idx);
        }

        public static void Publish(T eventData)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (WrongThread(nameof(Publish))) return;
#endif
            var q = _queues[_writeIndex];
            q.Enqueue(eventData);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!_runawayWarned && q.Count > RunawayThreshold)
            {
                _runawayWarned = true;
                Debug.LogError($"[Sanne] {typeof(T).Name}: {q.Count} events are queued and none have been " +
                               "flushed. The queue is running away — usually publishing every frame into an " +
                               "earlier phase, a phase whose tick never runs, or timeScale = 0 stopping a " +
                               "FixedUpdate phase. Open Window > Sanne > Event Bus to inspect the queues.");
            }
#endif
        }

        public static int Count => _set.Count + _pendingAdds.Count - _pendingRems.Count;

        public static int ActiveCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _listeners.Count; i++)
                    if (_listeners[i] != null) n++;
                return n;
            }
        }

        public static bool Flush()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (WrongThread(nameof(Flush))) return false;
#endif
            if (_isDispatching)
                throw new InvalidOperationException(
                    $"Nested flush detected for {typeof(T).Name}. " +
                    "Listener must not call Flush() on the bus it is currently handling.");

            _writeIndex = 1 - _writeIndex;
            var readQueue = _queues[1 - _writeIndex];

            int count = readQueue.Count;
            if (count > QueuePeak) QueuePeak = count;
            if (QueuePeak >= TrimPeakFloor && count < QueuePeak / 4)
            {
                if (++_lowStreak >= TrimStreak)
                {
                    _queues[0].TrimExcess();
                    _queues[1].TrimExcess();
                    QueuePeak  = count;
                    _lowStreak = 0;
                }
            }
            else _lowStreak = 0;

            LastFlushCount = count;
            if (count == 0) return false;

            _isDispatching = true;
            try
            {
                while (readQueue.Count > 0)
                {
                    var e = readQueue.Dequeue();
                    RunModifiers(ref e);
                    RunListeners(in e);
                }
            }
            finally { EndDispatch(); }
            return true;
        }

        private static void RunModifiers(ref T e)
        {

            for (int i = 0; i < _modifiers.Count; i++)
            {
                var m = _modifiers[i].Modifier;
                if (m == null) continue;

                try { m.Modify(ref e); }
                catch (Exception ex)
                {
                    Report("Modifier", m.GetType().Name, ex);
                }
            }
        }

        private static void RunListeners(in T e)
        {
            for (int i = 0; i < _listeners.Count; i++)
            {
                var l = _listeners[i];
                if (l == null) continue;

#if UNITY_EDITOR || DEVELOPMENT_BUILD

                if (l is UnityEngine.Object uo && uo == null)
                {
                    Debug.LogError($"[Sanne] {typeof(T).Name}: listener {l.GetType().Name} was destroyed " +
                                   "without unsubscribing. Add Unsubscribe to OnDisable. Removed it for you.");
                    Unsubscribe(l);
                    continue;
                }

#endif
                try { l.OnEvent(in e); }
                catch (Exception ex)
                {
                    Report("Listener", l.GetType().Name, ex);
                }
            }
        }

        /// <summary>
        /// Reports a contained fault so the console's FIRST line already says which listener/modifier
        /// broke on which event.
        ///
        /// <para>Two things this deliberately does not do. It does not pass <paramref name="ex"/> as an
        /// inner exception: Unity renders a wrapped exception inner-first, which buries the only line
        /// that identifies the culprit under the payload's stack trace ("Rethrow as Exception: ..." at
        /// the bottom). Folding the original in as text keeps its type, message and stack while putting
        /// the context where a human actually looks. And it is not compiled out of release builds — a
        /// shipped build is exactly where no debugger is attached, so stripping the names there leaves
        /// the one report that matters unreadable.</para>
        /// </summary>
        private static void Report(string role, string culprit, Exception ex)
        {
            Debug.LogException(new Exception(
                $"[Sanne] {role} {culprit} threw while handling {typeof(T).Name} — {ex}"));
        }

        private static void EndDispatch()
        {
            _isDispatching = false;

            if (_pendingRems.Count > 0)
            {
                foreach (var kv in _pendingRems) _set.Remove(kv.Key);
                _pendingRems.Clear();
                Compact();
            }

            if (_pendingAdds.Count > 0)
            {
                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    var l = _pendingAdds[i];
                    if (_set.Add(l)) InsertListener(l);
                }
                _pendingAdds.Clear();
                _pendingAddSet.Clear();
            }

            if (_pendingModRems.Count > 0)
            {
                _pendingModRems.Clear();
                CompactModifiers();
            }

            if (_pendingModAdds.Count > 0)
            {
                for (int i = 0; i < _pendingModAdds.Count; i++)
                {
                    var m = _pendingModAdds[i];
                    if (IndexOfModifier(m) < 0) InsertModifier(m);
                }
                _pendingModAdds.Clear();
            }
        }

        private static void CompactModifiers()
        {
            int write = 0;
            for (int read = 0; read < _modifiers.Count; read++)
            {
                if (_modifiers[read].Modifier == null) continue;
                if (write != read) _modifiers[write] = _modifiers[read];
                write++;
            }
            _modifiers.RemoveRange(write, _modifiers.Count - write);
        }

        private static void Compact()
        {
            int write = 0;
            for (int read = 0; read < _listeners.Count; read++)
            {
                var l = _listeners[read];
                if (l == null) continue;
                if (write != read) _listeners[write] = l;
                write++;
            }
            _listeners.RemoveRange(write, _listeners.Count - write);
        }
    }
}
