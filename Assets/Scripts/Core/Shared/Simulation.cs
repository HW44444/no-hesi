namespace NoHesi.Core
{
    /// <summary>Shared tick contract for engine-independent models.</summary>
    public interface ISimModel
    {
        void Reset();
        void Step(float dt);
    }
}
