using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NekoLib.Navigation.Contracts.Pages;

namespace NekoLib.Navigation.Wpf.Design;

/// <summary>A non-global status surface. Set Content, ContentTemplate or Template to customize it.</summary>
public class LoadingMask : UserControl, ILoadingMask, INavigationHostAware
{
    static LoadingMask()
    {
        ContentProperty.OverrideMetadata(typeof(LoadingMask), new FrameworkPropertyMetadata("Loading..."));
        FocusableProperty.OverrideMetadata(typeof(LoadingMask), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(LoadingMask), new FrameworkPropertyMetadata(false));
        HorizontalContentAlignmentProperty.OverrideMetadata(typeof(LoadingMask),
            new FrameworkPropertyMetadata(HorizontalAlignment.Center));
        VerticalContentAlignmentProperty.OverrideMetadata(typeof(LoadingMask),
            new FrameworkPropertyMetadata(VerticalAlignment.Center));
    }

    /// <inheritdoc/>
    object IPageView.NativeView => this;

    /// <summary>The fixed host supplied by the runtime. Null during construction and design.</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public INavigationHost? NavigationHost { get; private set; }

    /// <inheritdoc/>
    void INavigationHostAware.AttachNavigationHost(INavigationHost host)
    {
        if (host == null) throw new System.ArgumentNullException(nameof(host));
        if (NavigationHost != null && !ReferenceEquals(NavigationHost, host))
            throw new System.InvalidOperationException("A mask cannot move between navigation hosts.");
        NavigationHost = host;
    }

    /// <inheritdoc/>
    public bool IsDisposed { get; private set; }

    /// <inheritdoc/>
    public virtual Task OnOverlayOpenedAsync(object? payload) => Task.CompletedTask;

    /// <inheritdoc/>
    public virtual Task OnOverlayClosingAsync() => Task.CompletedTask;

    /// <summary>Marks the mask disposed. Derived controls should release subscriptions and call the base method.</summary>
    public virtual void Dispose() => IsDisposed = true;
}
