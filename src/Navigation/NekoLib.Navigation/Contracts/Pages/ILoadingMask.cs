namespace NekoLib.Navigation.Contracts.Pages
{
    /// <summary>
    /// Identifies a loading mask that uses the <see cref="IPageOverlay"/> lifecycle.
    /// Implementing this interface alone keeps the mask out of global discovery.
    /// </summary>
    /// <remarks>
    /// Implement <see cref="IGlobalLoadingMask"/> to make the mask eligible for
    /// automatic global selection.
    /// </remarks>
    public interface ILoadingMask : IPageOverlay { }
}
