// FILE: NekoLib.Navigation.Contracts/Pages/IGlobalLoadingMask.cs
namespace NekoLib.Navigation.Contracts.Pages
{
    /// <summary>
    /// Marks a loading mask as a candidate for automatic global selection.
    /// Each host chooses from the final registrations at startup. With no explicit choice,
    /// zero custom candidates use the adapter default and multiple candidates fail startup.
    /// </summary>
    public interface IGlobalLoadingMask : ILoadingMask { }
}
