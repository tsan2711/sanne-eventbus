using System;

namespace Sanne.EventBus
{

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AutoSubscribeAttribute : Attribute
    {
    }
}
