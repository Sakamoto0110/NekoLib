using System.Linq;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Metadata.Attributes;
using NekoLib.Navigation.Runtime.Factories;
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
    [STAThread]
    private static int Main(string[] args)
    {
        int code = 1;
        bool running = false;
        bool finished = false;
        Smoke = args.Contains("--smoke");
        bool mixed = args.Contains("--mixed");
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
                await VerifyAsync(shell, mixed);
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

    private static PageNavBootstrap Configure(Shell shell, Action<StoreMask> observe, bool mixed = false)
    {
        var builder = PageNavBootstrap.Use<Adapter>(shell.Root);
#if GENERATED_CATALOG
        // Use the composed bootstrap so the catalog-only path exercises mask selection.
        if (mixed)
            builder.RegisterPagesFromAssembly(typeof(StoreMask).Assembly);
        builder.ConfigurePages(AppPages.Register).ConfigurePages(ApplyManualMetadata);
#else
        builder.RegisterPagesFromAssembly(typeof(StoreMask).Assembly);
#endif
        return builder.ConfigureServices((services, _) =>
        {
            var factory = services.Get<PageFactory>();
            factory.Register<OrdersPage>();
            factory.Register(typeof(StoreMask), () =>
            {
                var mask = new StoreMask();
                Check(mask.NavigationHost == null, "Mask bound during construction.");
                observe(mask);
                return mask;
            });
        });
    }

    private static async Task VerifyAsync(Shell shell, bool mixed)
    {
#if GENERATED_CATALOG
        VerifyGeneratedCatalog(mixed);
#endif
        StoreMask? firstMask = null;
        var host = Configure(shell, mask => firstMask = mask, mixed).Start(shell, out var id);
        var target = NavigationService.TargetHost;
        try
        {
            Check(id != Guid.Empty && id == host.BindingId && ReferenceEquals(shell, host.Owner),
                "Incorrect binding identity or owner.");
            Check(shell.ChildCount == 0, "Preview content escaped the designer.");
            bool delivered = false;
            host.Navigated += (sender, e) =>
                delivered = ReferenceEquals(sender.Owner, shell) && e.BindingId == id &&
                    e.To is OrdersPage page && ReferenceEquals(page.NavigationHost, sender);

            if (Smoke)
                await VerifyIsolationAsync(host, () => firstMask, !mixed);
            else
                await host.SwitchPage<OrdersPage>();

            Check(delivered, "The fixed host did not deliver its own typed event.");
            VerifyViews(host, shell, firstMask);
            if (!Smoke) await Task.Delay(3000);
        }
        finally { await host.Shutdown(); }

        Check(!host.IsActive && host.WhenStopped.IsCompleted && host.Current == null &&
            shell.ChildCount == 0 && !target.TryGetHost(id, out _), "Shutdown left a binding or native child.");
        if (!Smoke) return;

        var replacement = Configure(shell, _ => { }, mixed).Start(out var replacementId);
        try
        {
            Check(id != replacementId && replacement.Current == null &&
                ReferenceEquals(target.CurrentHost, replacement), "Remount reused a stopped binding.");
        }
        finally { await replacement.Shutdown(); }
        Console.WriteLine("PASS fixed hosts, mask owners, typed event, selection, cleanup and remount");
    }

#if GENERATED_CATALOG
    private static void ApplyManualMetadata(PageMetadataBuilder pages) =>
        pages.Register<OrdersPage>(descriptor => descriptor.Name = "OrdersManual");

    private static void VerifyGeneratedCatalog(bool mixed)
    {
        var catalog = PageRegistry.Create(AppPages.Register);
        var orders = catalog.GetDescriptor(typeof(OrdersPage));
        Check(!catalog.TryGetDescriptor(typeof(ScanOnlyPage), out _) &&
            orders.Name == "OrdersFromAttribute" && orders.Tags.SequenceEqual(new[] { "sales" }),
            "The generated catalog did not preserve exclusions or attribute metadata.");

        var configured = PageRegistry.Create(pages =>
        {
            if (mixed)
                pages.RegisterFromAssembly(typeof(StoreMask).Assembly);
            AppPages.Register(pages);
            ApplyManualMetadata(pages);
        });
        var updated = configured.GetDescriptor("OrdersManual");
        Check(configured.TryGetDescriptor(typeof(ScanOnlyPage), out _) == mixed &&
            configured.AllDescriptors().Count(page => page.PageType == typeof(StoreMask)) == 1 &&
            configured.AllDescriptors().Count(page => page.PageType == typeof(OrdersPage)) == 1 &&
            updated.PageType == typeof(OrdersPage) &&
            updated.LoadMode == NavigationLoadMode.LoadBeforeShow &&
            updated.Tags.SequenceEqual(new[] { "sales" }),
            "Discovery composition or manual metadata precedence failed.");

        if (mixed) Console.WriteLine("PASS reflection union, catalog exclusion and deduplicated registration");
        Console.WriteLine("PASS Roslyn discovery, attribute metadata and manual rename");
    }
#endif

    private static async Task VerifyIsolationAsync(NavigationHost<Shell> first, Func<StoreMask?> firstMask, bool mixed)
    {
        var other = new Shell { ShowInTaskbar = false, Opacity = 0 };
        other.Show();
        try
        {
            StoreMask? secondMask = null;
            var second = Configure(other, mask => secondMask = mask, mixed).Start(out var secondId);
            var target = NavigationService.TargetHost;
            try
            {
                Check(secondId != first.BindingId && target.TryGetHost(first.BindingId, out var found) &&
                    ReferenceEquals(found, first) && ReferenceEquals(target.CurrentHost, second),
                    "Passive lookup changed selection.");
                await first.SwitchPage<OrdersPage>();
                Check(second.Current == null && secondMask == null && other.ChildCount == 0,
                    "A fixed operation reached the selected host.");
                Check(ReferenceEquals(target[first.BindingId], first) && ReferenceEquals(target.CurrentHost, first),
                    "Explicit selection failed.");
                await second.SwitchPage<OrdersPage>();
                VerifyViews(second, other, secondMask);
                Check(!ReferenceEquals(first.Current, second.Current) && !ReferenceEquals(firstMask(), secondMask),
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

    private static void VerifyViews(INavigationHost host, Shell shell, StoreMask? mask)
    {
        Check(mask != null && mask.Opened == 1 && mask.Closed == 1 &&
            ReferenceEquals(mask.NavigationHost, host) && mask.Parent == null && ((IPageView)mask).IsDisposed,
            "The custom mask did not complete its lifecycle on the fixed host.");
        Check(host.Current is OrdersPage page && page.Applied && ReferenceEquals(page.NavigationHost, host) &&
            page.Parent == shell.Root && shell.ChildCount == 1, "Incorrect page owner or presentation root.");
    }
}

#if GENERATED_CATALOG
[ExcludeFromNavigationCatalog]
internal sealed class ScanOnlyPage : View { }

[PageMetadata(Name = "OrdersFromAttribute", Tags = new[] { "sales" })]
#endif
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
