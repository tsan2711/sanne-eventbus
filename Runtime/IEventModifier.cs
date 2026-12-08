namespace Sanne.EventBus
{

    public interface IEventModifier<T> where T : struct
    {
        void Modify(ref T e);
    }
}
