using System;

namespace Sanne.EventBus
{

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class EventModifierAttribute : Attribute
    {
        public int Order { get; }

        public EventModifierAttribute(int order) { Order = order; }
    }
}
