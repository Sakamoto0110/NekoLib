using System.ComponentModel;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using NekoLib.Navigation.Contracts.Pages;

namespace NekoLib.Navigation.WinForms.Design;

/// <summary>A non-global mask with a localizable status message and room for custom controls.</summary>
[ToolboxItem(true), DefaultProperty(nameof(Message))]
public class LoadingMask : UserControl, ILoadingMask, INavigationHostAware
{
    private const string DefaultMessage = "Loading...";
    private string _message = DefaultMessage;

    /// <summary>Creates a non-tab-stop status surface without starting navigation.</summary>
    public LoadingMask()
    {
        TabStop = false;
        AccessibleRole = AccessibleRole.StatusBar;
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    /// <summary>Centered message. Set to an empty string for a fully custom layout.</summary>
    [Category("Appearance"), Localizable(true), DefaultValue(DefaultMessage)]
    public string Message
    {
        get => _message;
        set { _message = value; Invalidate(); }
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
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        if (RightToLeft == RightToLeft.Yes) flags |= TextFormatFlags.RightToLeft;
        TextRenderer.DrawText(e.Graphics, Message, Font, ClientRectangle, ForeColor, flags);
    }

    /// <inheritdoc/>
    public virtual Task OnOverlayOpenedAsync(object? payload) => Task.CompletedTask;

    /// <inheritdoc/>
    public virtual Task OnOverlayClosingAsync() => Task.CompletedTask;
}
