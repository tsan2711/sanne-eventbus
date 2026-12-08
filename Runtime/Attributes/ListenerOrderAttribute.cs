using System;

namespace Sanne.EventBus
{

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class ListenerOrderAttribute : Attribute
    {
        public int Order { get; }

        public ListenerOrderAttribute(int order) { Order = order; }
    }
}
