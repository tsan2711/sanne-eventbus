using Sanne.EventBus;

namespace Sample
{

    [EventPhaseSet]
    public enum GamePhase
    {
        [Tick(TickSite.LateUpdate)] Combat = 10,
        [Tick(TickSite.LateUpdate)] State  = 20,
    }
}
