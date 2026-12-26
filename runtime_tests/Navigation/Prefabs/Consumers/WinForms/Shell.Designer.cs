namespace Pilot
{
    partial class Shell
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing) components?.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            navigationPanel = new NekoLib.Navigation.WinForms.Design.NavigationPanel();
            SuspendLayout();
            //
            // navigationPanel
            //
            navigationPanel.AccessibleName = "Orders workspace";
            navigationPanel.BackColor = System.Drawing.SystemColors.Window;
            navigationPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            navigationPanel.ForeColor = System.Drawing.SystemColors.WindowText;
            navigationPanel.Location = new System.Drawing.Point(0, 0);
            navigationPanel.Name = "navigationPanel";
            navigationPanel.Size = new System.Drawing.Size(560, 320);
            navigationPanel.TabIndex = 0;
            //
            // Shell
            //
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            ClientSize = new System.Drawing.Size(560, 320);
            Controls.Add(navigationPanel);
            Name = "Shell";
            Text = "Orders";
            ResumeLayout(false);
        }

        private NekoLib.Navigation.WinForms.Design.NavigationPanel navigationPanel;
    }
}
