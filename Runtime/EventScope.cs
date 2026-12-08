using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanne.EventBus
{
    public sealed class EventScope : IDisposable
    {
        private readonly List<Action> _undo;
        private bool _disposed;

        public EventScope(int capacity = 8)
        {
            _undo = new List<Action>(capacity);
        }

        public bool IsDisposed => _disposed;

        public int Count => _undo.Count;

        internal void ThrowIfDisposed(Type eventType)
        {
            if (!_disposed) return;
            throw new ObjectDisposedException(nameof(EventScope),
                $"This EventScope was already disposed, so a subscription to {eventType.Name} added now " +
                "would never be undone — it would leak exactly the way the scope exists to prevent. " +
                "Create a new EventScope for the new lifetime instead of reusing a disposed one.");
        }

        internal void Add(Action undo)
        {
            _undo.Add(undo);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            for (int i = _undo.Count - 1; i >= 0; i--)
            {
                try { _undo[i](); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
            _undo.Clear();
        }
    }
}
