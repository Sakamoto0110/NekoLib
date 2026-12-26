using System;
using System.Threading.Tasks;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.WinForms.Design;

namespace Pilot
{
    public partial class StoreMask : LoadingMask, IGlobalLoadingMask
    {
        internal int Opened { get; private set; }
        internal int Closed { get; private set; }

        public StoreMask() => InitializeComponent();

        public override Task OnOverlayOpenedAsync(object? payload)
        {
            if (Parent == null || NavigationHost == null) throw new InvalidOperationException("Opened before attach.");
            Opened++;
            return base.OnOverlayOpenedAsync(payload);
        }

        public override Task OnOverlayClosingAsync()
        {
            if (Parent == null || NavigationHost == null) throw new InvalidOperationException("Closed after detach.");
            Closed++;
            return base.OnOverlayClosingAsync();
        }
    }
}
