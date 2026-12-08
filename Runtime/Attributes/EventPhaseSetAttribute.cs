using System;

namespace Sanne.EventBus
{

    [AttributeUsage(AttributeTargets.Enum)]
    public sealed class EventPhaseSetAttribute : Attribute { }
}
