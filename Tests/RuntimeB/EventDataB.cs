using Sanne.EventBus;

namespace Sanne.EventBus.TestsB
{
    [Event(0)]
    public struct ProbeFirstEvent { public int V; }

    [Event(30, EventStorage.Native)]
    public struct ProbeLastEvent { public int V; }
}
