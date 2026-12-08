#pragma warning disable 618
using Sanne.EventBus;

namespace SanneCanary
{
    [Event(10)] public struct CanaryHighEvent { public int V; }
    [Event(0)]  public struct CanaryLowEvent  { public int V; }

    class AnalyzerLoadCanary : IEventListener<CanaryHighEvent>
    {
        public void OnEvent(in CanaryHighEvent e)
            => EventBus<CanaryLowEvent>.Publish(new CanaryLowEvent());
    }
}
