using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace NekoLib.Navigation.WinForms.Design;

/// <summary>A panel to pass to the WinForms adapter as its native root.</summary>
[ToolboxItem(true)]
public class NavigationPanel : Panel
{
    private const string DefaultPreview = "Page preview";
    private string _previewText = DefaultPreview;

    /// <summary>Text painted on the empty design surface without adding a child control.</summary>
    [Category("Design"), DesignOnly(true), DefaultValue(DefaultPreview)]
    public string PreviewText
    {
        get => _previewText;
        set { _previewText = value; Invalidate(); }
    }

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Controls.Count != 0 || !(DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime))
            return;

        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, SystemColors.ControlDark, ButtonBorderStyle.Dashed);
        TextRenderer.DrawText(e.Graphics, PreviewText, Font, ClientRectangle, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}
