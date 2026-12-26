namespace NekoLib.Navigation.Contracts.Pages
{
    /// <summary>
    /// Optional contract for a page that needs to navigate within its own binding.
    /// The desktop PageView bases implement this contract. A custom IPageView can opt in independently.
    /// </summary>
    public interface INavigationHostAware
    {
        /// <summary>The fixed host, or null before page creation has finished.</summary>
        INavigationHost? NavigationHost { get; }

        /// <summary>
        /// Receive the fixed host before the first load or lifecycle callback.
        /// Store the supplied reference without starting another navigation during attachment.
        /// </summary>
        void AttachNavigationHost(INavigationHost host);
    }
}
