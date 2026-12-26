using System.Windows.Forms;
using NekoLib.Navigation.WinForms.Design;

namespace Pilot
{
    public partial class Shell : Form
    {
        public Shell() => InitializeComponent();

        internal NavigationPanel Root => navigationPanel;
        internal int ChildCount => Root.Controls.Count;
    }
}
