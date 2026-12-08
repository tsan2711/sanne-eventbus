using System;

namespace Sanne.EventBus
{

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TickAttribute : Attribute
    {
        public TickSite Site { get; }

        public TickAttribute(TickSite site) { Site = site; }
    }
}
