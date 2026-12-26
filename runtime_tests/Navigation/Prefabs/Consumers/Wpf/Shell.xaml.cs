using System.Windows;
using NekoLib.Navigation.Wpf.Design;

namespace Pilot;

public partial class Shell : Window
{
    public Shell() => InitializeComponent();

    internal NavigationPanel Root => NavigationRoot;
    internal int ChildCount => Root.Children.Count;
}
