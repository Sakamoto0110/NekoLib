using System.Linq;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Metadata.Attributes;
using NekoLib.Navigation.Runtime.Core;
using NekoLib.Navigation.Runtime.Factories;
using NekoLib.Navigation.Runtime.Services;
#if GENERATED_CATALOG
using NekoLib.Navigation.Generated;
using NekoLib.Navigation.Runtime.Registry;
#endif
#if WINFORMS
using View = NekoLib.Navigation.WinForms.Hosting.PageView;
#else
using View = NekoLib.Navigation.Wpf.Hosting.PageView;
#endif
using System;
using System.Threading.Tasks;
using NekoLib.Navigation;
using NekoLib.Navigation.Bootstrap;
#if WINFORMS
using System.Windows.Forms;
using Adapter = NekoLib.Navigation.WinForms.Adapters.WinFormsPlatformAdapter;
#else
using System.Windows;
using Adapter = NekoLib.Navigation.Wpf.Adapters.WpfPlatformAdapter;
#endif

namespace Pilot;

internal static class Program
{
    private enum DiscoveryMode
    {
        Reflection,
        Catalog,
        Mixed,
        ExternalRegistry
    }

    [STAThread]
    private static int Main(string[] args)
    {
        int code = 1;
        bool running = false;
        bool finished = false;
        Smoke = args.Contains("--smoke");
        bool mixed = args.Contains("--mixed");
        bool external = args.Contains("--external-registry");
#if GENERATED_CATALOG
        if (mixed && external)
        {
            Console.Error.WriteLine("Choose either mixed discovery or an external registry.");
            return 1;
        }
        var mode = external ? DiscoveryMode.ExternalRegistry : mixed ? DiscoveryMode.Mixed : DiscoveryMode.Catalog;
#else
        if (mixed || external)
        {
            Console.Error.WriteLine("This discovery mode requires the generated catalog.");
            return 1;
        }
        var mode = DiscoveryMode.Reflection;
#endif
#if WINFORMS
        Application.EnableVisualStyles();
        using var shell = new Shell();
        shell.FormClosing += (_, e) => e.Cancel = !finished;
        shell.Shown += async (_, _) => await ExerciseAsync();
        if (Smoke) { shell.ShowInTaskbar = false; shell.Opacity = 0; }
        Application.Run(shell);
#else
        var app = new Application();
        var shell = new Shell();
        shell.Closing += (_, e) => e.Cancel = !finished;
        shell.ContentRendered += async (_, _) => await ExerciseAsync();
        if (Smoke) { shell.ShowInTaskbar = false; shell.Opacity = 0; }
        app.Run(shell);
#endif
        return code;

        async Task ExerciseAsync()
        {
            if (running) return;
            running = true;
            try
            {
                await VerifyAsync(shell, mode);
                Console.WriteLine("PASS " + typeof(Adapter).Name + " CLR " + Environment.Version);
                code = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally
            {
                finished = true;
#if WINFORMS
                shell.BeginInvoke(new Action(shell.Close));
#else
                _ = shell.Dispatcher.BeginInvoke(new Action(shell.Close));
#endif
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static bool Smoke { get; private set; }

    private sealed class MountProbe
    {
        private readonly DiscoveryMode _mode;
        private ServiceLocator? _services;
#if GENERATED_CATALOG
        private PageRegistry? _externalRegistry;
#endif
        private int _overrides;

        internal MountProbe(DiscoveryMode mode) => _mode = mode;
        internal StoreMask? Mask { get; private set; }
        internal int MaskCreations { get; private set; }

        internal PageNavBootstrap Configure(Shell shell)
        {
            var builder = PageNavBootstrap.Use<Adapter>(shell.Root);
            if (_mode == DiscoveryMode.Reflection || _mode == DiscoveryMode.Mixed)
                builder.RegisterPagesFromAssembly(typeof(StoreMask).Assembly);
#if GENERATED_CATALOG
            if (_mode == DiscoveryMode.ExternalRegistry)
            {
                _externalRegistry = PageRegistry.Create(AppPages.Register);
                builder.UseRegistry(_externalRegistry);
            }
            else
            {
                builder.ConfigurePages(AppPages.Register);
            }
#endif
            if (_mode != DiscoveryMode.ExternalRegistry)
                builder.ConfigurePages(ApplyManualMetadata);

            return builder.ConfigureServices((services, _) =>
            {
                _services = services;
                var factory = services.Get<PageFactory>();
                factory.Register<OrdersPage>();
                factory.Register(typeof(StoreMask), () =>
                {
                    var mask = new StoreMask();
                    Check(mask.NavigationHost == null, "Mask bound during construction.");
                    MaskCreations++;
                    Mask = mask;
                    return mask;
                });
            });
        }

        private void ApplyManualMetadata(PageMetadataBuilder pages)
        {
            pages.Register<OrdersPage>(descriptor =>
            {
                _overrides++;
                Check(descriptor.Name == "OrdersFromAttribute", "Metadata attributes must precede manual configuration.");
                descriptor.Name = "OrdersManual";
            });
        }

        internal void VerifyRegistry(INavigationHost host)
        {
            // Start registers the context after ConfigureServices returns.
            var services = _services ?? throw new InvalidOperationException("Missing services from bootstrap.");
            var context = services.Get<NavigationContext>();
            Check(ReferenceEquals(context.Events, host.Events), "Resolved a context for another host.");
            var registry = context.Registry;
            var external = _mode == DiscoveryMode.ExternalRegistry;
            var ordersName = external ? "OrdersFromAttribute" : "OrdersManual";
            var orders = registry.GetDescriptor(ordersName);
            var descriptors = registry.AllDescriptors().ToArray();
            Check(_overrides == (external ? 0 : 1) &&
                orders.PageType == typeof(OrdersPage) &&
                orders.LoadMode == NavigationLoadMode.LoadBeforeShow &&
                orders.Tags.SequenceEqual(new[] { "sales" }) &&
                descriptors.Count(page => page.PageType == typeof(OrdersPage)) == 1,
                "Unexpected effective metadata, descriptor count or manual override count.");
            var globals = descriptors.Where(page => typeof(IGlobalLoadingMask).IsAssignableFrom(page.PageType)).ToArray();
            Check(globals.Length == 1 && globals[0].PageType == typeof(StoreMask),
                "Only the custom global mask should be registered on this host.");
#if GENERATED_CATALOG
            if (external)
                Check(ReferenceEquals(registry, _externalRegistry), "Bootstrap replaced the external catalog.");
            Check(registry.TryGetDescriptor(typeof(ScanOnlyPage), out _) == (_mode == DiscoveryMode.Mixed),
                "Only mixed discovery should register the page that was excluded from the catalog.");
#endif
        }
    }

    private static async Task VerifyAsync(Shell shell, DiscoveryMode mode)
    {
        var first = new MountProbe(mode);
        var host = first.Configure(shell).Start(shell, out var id);
        var target = NavigationService.TargetHost;
        try
        {
            first.VerifyRegistry(host);
            Check(id != Guid.Empty && id == host.BindingId && ReferenceEquals(shell, host.Owner),
                "Incorrect binding identity or owner.");
            Check(shell.ChildCount == 0, "Preview content escaped the designer.");
            bool delivered = false;
            host.Navigated += (sender, e) =>
                delivered = ReferenceEquals(sender.Owner, shell) && e.BindingId == id &&
                    e.To is OrdersPage page && ReferenceEquals(page.NavigationHost, sender);

            if (Smoke)
                await VerifyIsolationAsync(host, first, mode);
            else
                await host.SwitchPage<OrdersPage>();

            Check(delivered, "The fixed host did not deliver its own typed event.");
            VerifyViews(host, shell, first);
            if (!Smoke) await Task.Delay(3000);
        }
        finally { await host.Shutdown(); }

        Check(!host.IsActive && host.WhenStopped.IsCompleted && host.Current == null &&
            shell.ChildCount == 0 && !target.TryGetHost(id, out _), "Shutdown left a binding or native child.");
        if (!Smoke) return;

        var remount = new MountProbe(mode);
        var replacement = remount.Configure(shell).Start(out var replacementId);
        try
        {
            remount.VerifyRegistry(replacement);
            Check(id != replacementId && replacement.Current == null &&
                ReferenceEquals(target.CurrentHost, replacement), "Remount reused a stopped binding.");
        }
        finally { await replacement.Shutdown(); }
        Console.WriteLine("PASS effective host registry, metadata, override count and single mask");
        if (mode == DiscoveryMode.Reflection)
            Console.WriteLine("PASS reflection-only discovery");
        else if (mode == DiscoveryMode.ExternalRegistry)
            Console.WriteLine("PASS external registry with generated catalog");
        else
        {
            if (mode == DiscoveryMode.Mixed)
                Console.WriteLine("PASS reflection union, catalog exclusion and deduplicated registration");
            Console.WriteLine("PASS Roslyn discovery, attribute metadata and manual rename");
        }
        Console.WriteLine("PASS fixed hosts, mask owners, typed event, selection, cleanup and remount");
    }

    private static async Task VerifyIsolationAsync(NavigationHost<Shell> first, MountProbe firstProbe, DiscoveryMode mode)
    {
        var secondMode = mode switch
        {
            DiscoveryMode.Catalog => DiscoveryMode.Mixed,
            DiscoveryMode.Mixed => DiscoveryMode.Catalog,
            _ => mode
        };
        var other = new Shell { ShowInTaskbar = false, Opacity = 0 };
        other.Show();
        try
        {
            var secondProbe = new MountProbe(secondMode);
            var second = secondProbe.Configure(other).Start(out var secondId);
            var target = NavigationService.TargetHost;
            try
            {
                secondProbe.VerifyRegistry(second);
                Check(secondId != first.BindingId && target.TryGetHost(first.BindingId, out var found) &&
                    ReferenceEquals(found, first) && ReferenceEquals(target.CurrentHost, second),
                    "Passive lookup changed selection.");
                await first.SwitchPage<OrdersPage>();
                Check(second.Current == null && secondProbe.Mask == null && other.ChildCount == 0,
                    "A fixed operation reached the selected host.");
                Check(ReferenceEquals(target[first.BindingId], first) && ReferenceEquals(target.CurrentHost, first),
                    "Explicit selection failed.");
                await second.SwitchPage<OrdersPage>();
                VerifyViews(second, other, secondProbe);
                Check(!ReferenceEquals(first.Current, second.Current) && !ReferenceEquals(firstProbe.Mask, secondProbe.Mask),
                    "Page or mask shared across hosts.");
                _ = target[secondId];
            }
            finally { await second.Shutdown(); }

            Check(first.IsActive && ReferenceEquals(target.CurrentHost, first) &&
                !target.TryGetHost(secondId, out _) && other.ChildCount == 0,
                "Closing the selected host damaged the surviving binding.");
        }
        finally { other.Close(); }
    }

    private static void VerifyViews(INavigationHost host, Shell shell, MountProbe probe)
    {
        var mask = probe.Mask;
        Check(probe.MaskCreations == 1 && mask != null && mask.Opened == 1 && mask.Closed == 1 &&
            ReferenceEquals(mask.NavigationHost, host) && mask.Parent == null && ((IPageView)mask).IsDisposed,
            "The custom mask did not complete its lifecycle on the fixed host.");
        Check(host.Current is OrdersPage page && page.Applied && ReferenceEquals(page.NavigationHost, host) &&
            page.Parent == shell.Root && shell.ChildCount == 1, "Incorrect page owner or presentation root.");
    }
}

#if GENERATED_CATALOG
[ExcludeFromNavigationCatalog]
internal sealed class ScanOnlyPage : View { }
#endif
[PageMetadata(Name = "OrdersFromAttribute", Tags = new[] { "sales" })]
[PageLoad(NavigationLoadMode.LoadBeforeShow)]
public sealed class OrdersPage : View, IBackgroundLoadable
{
    internal bool Applied { get; private set; }
    public Task LoadInBackgroundAsync(object? args)
    {
        if (NavigationHost == null) throw new InvalidOperationException("Load started before binding.");
        return Task.Delay(Program.Smoke ? 40 : 1600);
    }

    public Task ApplyBackgroundResultAsync()
    {
#if WINFORMS
        Controls.Add(new Label { Text = "Orders ready", Dock = DockStyle.Fill, TextAlign = System.Drawing.ContentAlignment.MiddleCenter });
#else
        Content = new System.Windows.Controls.TextBlock { Text = "Orders ready", HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
#endif
        Applied = true;
        return Task.CompletedTask;
    }
}
