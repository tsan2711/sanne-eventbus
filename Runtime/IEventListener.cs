namespace Sanne.EventBus
{

    public interface IEventListener<T> where T : struct
    {
        void OnEvent(in T e);
    }
}
