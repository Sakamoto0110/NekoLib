using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NekoLib.Navigation.WinForms.Hosting
{
    /// <summary>
    /// Base class for all WinForms pages: implements <see cref="IPageView"/>,
    /// <see cref="IPageLifecycle"/> and <see cref="IPageVisibility"/>, and exposes
    /// a single designer-safe entry point.
    /// </summary>
    public class PageView : UserControl, IPageView, IPageLifecycle, IPageVisibility, INavigationHostAware
    {
        /// <summary>The fixed host for this page. Unavailable in the constructor and designer.</summary>
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public INavigationHost? NavigationHost { get; private set; }

        /// <inheritdoc />
        void INavigationHostAware.AttachNavigationHost(INavigationHost host)
        {
            if (host == null) throw new System.ArgumentNullException(nameof(host));
            if (NavigationHost != null && !ReferenceEquals(NavigationHost, host))
                throw new System.InvalidOperationException("A page cannot move between navigation hosts.");
            NavigationHost = host;
        }

        /// <inheritdoc />
        public object NativeView => this;
        /// <inheritdoc />
        public new bool IsDisposed { get; private set; }

        /// <summary>
        /// Critical for visual inheritance. Prevents the designer from 
        /// executing framework code during design-time.
        /// </summary>
        public new bool DesignMode =>
            base.DesignMode ||
            LicenseManager.UsageMode == LicenseUsageMode.Designtime;

        /// <summary>
        /// Compatibility property retained from the original base class. The
        /// navigation runtime does not currently consult it; back/history policy
        /// must not depend on this value.
        /// </summary>
        public virtual bool AllowBackNavigation => true;

        /// <summary>Initializes a designer-safe WinForms page view.</summary>
        protected PageView()
        {
            // Keep the ctor designer-safe: the WinForms designer instantiates this
            // type, so it must not run navigation/runtime logic here. Seed the
            // IPageView.Name fallback used when no descriptor name is available.
            // NAV-008(g): the simple type name, matching the WPF bases and the
            // PageDescriptorBuilder default. This used to be FullName here and Name
            // there, so the same navigation logged differently per platform. WPF
            // cannot use FullName at all — a WPF Name must be a valid identifier and
            // a namespace-qualified name is not one. The descriptor name stays
            // authoritative for registration and history.
            Name = GetType().Name;
        }

        // Optional lifecycle hooks — override to load/refresh state on entry and to
        // persist/flush on exit. The runtime invokes both on the UI thread.
        /// <inheritdoc />
        public virtual Task OnNavigatedToAsync(NavigationArgs args)
            => Task.CompletedTask;

        /// <inheritdoc />
        public virtual Task OnNavigatedFromAsync()
            => Task.CompletedTask;

        /// <inheritdoc />
        public virtual void ShowPage() => Visible = true;

        /// <inheritdoc />
        public virtual void HidePage() => Visible = false;

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                IsDisposed = true;
            }
            base.Dispose(disposing);
        }
    }
}
