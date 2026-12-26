namespace Pilot
{
    partial class StoreMask
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing) components?.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            SuspendLayout();
            AccessibleName = "Loading orders";
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            BackColor = System.Drawing.SystemColors.Info;
            ForeColor = System.Drawing.SystemColors.InfoText;
            Message = "Loading orders...";
            Name = "StoreMask";
            Size = new System.Drawing.Size(560, 320);
            ResumeLayout(false);
        }
    }
}
