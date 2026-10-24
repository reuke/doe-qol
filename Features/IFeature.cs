namespace DoeQol.Features
{
    /// <summary>Optional functionality. MainMod owns enable/disable transitions and scene resets.</summary>
    public interface IFeature
    {
        string Name { get; }
        bool Enabled { get; }
        void Start() { }
        void Update();
        void LateUpdate();
        void Reset();
        void Stop() => Reset();
    }
}
