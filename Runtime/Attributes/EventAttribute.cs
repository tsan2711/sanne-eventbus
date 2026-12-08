using System;

namespace Sanne.EventBus
{

    [AttributeUsage(AttributeTargets.Struct)]
    public sealed class EventAttribute : Attribute
    {

        public EventAttribute() { }

        public EventAttribute(object phase, EventStorage storage = EventStorage.Managed) { }

        public EventAttribute(EventPhase phase, EventStorage storage = EventStorage.Managed) { }

        public EventAttribute(int phase, EventStorage storage = EventStorage.Managed) { }
    }
}
