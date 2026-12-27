using System.Diagnostics;
using System.Linq;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Generated;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Metadata.Attributes;
using NekoLib.Navigation.Runtime.Factories;
using NekoLib.Navigation.Runtime.Registry;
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
using DefaultMask = NekoLib.Navigation.WinForms.Defaults.DefaultLoadingMask;
using Adapter = NekoLib.Navigation.WinForms.Adapters.WinFormsPlatformAdapter;
#else
using System.Windows;
using DefaultMask = NekoLib.Navigation.Wpf.Defaults.DefaultLoadingMask;
using Adapter = NekoLib.Navigation.Wpf.Adapters.WpfPlatformAdapter;
#endif

namespace Pilot;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        int code = 1;
#if WINFORMS
        Application.EnableVisualStyles();
        using var shell = new Shell();
        shell.Shown += async (_, _) => await ExerciseAsync();
        Application.Run(shell);
#else
        var app = new Application();
        var shell = new Shell();
        shell.ContentRendered += async (_, _) => await ExerciseAsync();
        app.Run(shell);
#endif
        return code;

        async Task ExerciseAsync()
        {
            try
            {
                await VerifyAsync(shell, args.Contains("--measure-timings"));
                Console.WriteLine("PASS " + typeof(Adapter).Name + " CLR " + Environment.Version);
                code = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally { shell.Close(); }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task VerifyAsync(Shell shell, bool measureTimings)
    {
        var assembly = typeof(Shell).Assembly;
        var reflected = PageRegistry.CreateFromAssembly(assembly);
        var generated = PageRegistry.Create(AppPages.Register);
        Check(reflected.AllDescriptors().Count() == 4, "Update the test oracle when adding new pages.");
        Check(generated.AllDescriptors().Count() == 3, "Exclusion or partial page mismatch.");
        foreach (var page in reflected.AllDescriptors().Where(p => p.PageType != typeof(ManualPage)))
        {
            var other = generated.GetDescriptor(page.PageType);
            Check(page.Name == other.Name && page.Role == other.Role &&
                page.ReusePolicy == other.ReusePolicy && page.LoadMode == other.LoadMode &&
                page.Guard?.GetType() == other.Guard?.GetType() &&
                page.IdleTimeoutSeconds == other.IdleTimeoutSeconds &&
                page.AllowAnonymous == other.AllowAnonymous &&
                page.KeepAttachedWhenHidden == other.KeepAttachedWhenHidden &&
                page.Tags.SequenceEqual(other.Tags), "Metadata mismatch: " + page.Name);
        }

        var mixed = PageRegistry.Create(pages =>
        {
            AppPages.Register(pages);
            pages.RegisterFromAssembly(assembly);
            pages.Register<OrdersPage>(d => d.AddTag("manual"));
        });
        Check(mixed.AllDescriptors().Count() == 4 &&
              mixed.GetDescriptor("ORDERS").Tags.SequenceEqual(new[] { "sales", "manual" }),
              "Repeated discovery duplicated a descriptor or its tags.");

        try
        {
            PageRegistry.Create(pages =>
            {
                AppPages.Register(pages);
                pages.Register<ManualPage>(d => d.Name = "ORDERS");
            });
            throw new Exception("Case-insensitive duplicate escaped validation.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Duplicate page name")) { }

        // Inspect descriptor composition independently of host lifetime and selection.
        var configured = PageRegistry.Create(pages =>
        {
            AppPages.Register(pages);
            pages.Register<ManualPage>();
            pages.Register<WelcomePage>(d => d.Role = PageRole.Idle);
            pages.Register<OrdersPage>(d =>
            {
                d.Name = "Cart";
                d.ReusePolicy = PageReusePolicy.StrongSingleton;
                d.AddTag("app");
            });
        });
        var orders = configured.GetDescriptor("cart");
        Check(orders.ReusePolicy == PageReusePolicy.StrongSingleton &&
              orders.Tags.SequenceEqual(new[] { "sales", "app" }) &&
              configured.GetDescriptor(typeof(ManualPage)) != null &&
              configured.GetDescriptor(typeof(WelcomePage)).Role == PageRole.Idle,
              "Manual metadata or idle mismatch.");

        var token = new object();
        DefaultMask? defaultMask = null;
        var bootstrap = PageNavBootstrap.Use<Adapter>(shell.Root)
            .ConfigurePages(AppPages.Register)
            .ConfigurePages(p => p.Register<ManualPage>())
            .SetIdle<WelcomePage>()
            .ConfigurePages(p => p.Page<OrdersPage>().Named("Cart").StrongSingleton().Tag("app"))
            .ConfigureServices((services, _) =>
            {
                var factory = services.Get<PageFactory>();
                factory.Register(typeof(OrdersPage), () => new OrdersPage(token));
                factory.Register(typeof(DefaultMask), () => defaultMask = new DefaultMask());
            });
        var startTimer = measureTimings ? Stopwatch.StartNew() : null;
        var host = bootstrap.Start(shell, out var id);
        startTimer?.Stop();
        try
        {
            Check(id != Guid.Empty && id == host.BindingId && ReferenceEquals(host.Owner, shell),
                "The bootstrap did not bind the supplied owner.");
            await host.SwitchPage<OrdersPage>();
            Check(defaultMask != null && ((IPageView)defaultMask).IsDisposed && defaultMask.Parent == null,
                "The adapter default was not created and cleaned up.");
            var view = host.Current as OrdersPage;
            Check(view != null && view.Token == token && ReferenceEquals(view.NavigationHost, host),
                "Factory injection or page binding mismatch.");
            await host.SwitchPage<ManualPage>();
            Check(host.Current is ManualPage, "The excluded page was not registered manually.");
            await host.SwitchPage<OrdersPage>();
            Check(ReferenceEquals(view, host.Current), "Manual strong reuse did not override the attribute.");
            await host.GoIdleAsync();
            Check(host.Current is WelcomePage idle && ReferenceEquals(idle.NavigationHost, host),
                "The configured idle page did not attach to the same host.");
            Console.WriteLine("PASS reflection, generated and mixed parity with a consumer factory");
        }
        finally { await host.Shutdown(); }
        Check(!host.IsActive && host.Current == null && host.WhenStopped.IsCompleted &&
              !NavigationService.TargetHost.TryGetHost(id, out _), "Stopped binding is still addressable.");

        if (startTimer == null) return;
        Console.WriteLine(FormattableString.Invariant($"TIMING Start ms={startTimer.Elapsed.TotalMilliseconds:F3}"));

        // Both paths build four descriptors. Reverse the order for the second pair.
        for (int round = 0; round < 2; round++)
        {
            MeasureRegistries(round == 0);
            MeasureRegistries(round != 0);
        }

        void MeasureRegistries(bool useCatalog)
        {
            const int count = 100;
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < count; i++)
            {
                if (useCatalog)
                    PageRegistry.Create(pages => { AppPages.Register(pages); pages.Register<ManualPage>(); });
                else
                    PageRegistry.CreateFromAssembly(assembly);
            }
            timer.Stop();
            var source = useCatalog ? "catalog" : "scan";
            Console.WriteLine(FormattableString.Invariant(
                $"TIMING {source} registries={count} ms={timer.Elapsed.TotalMilliseconds:F3}"));
        }
    }
}

[PageTimeout(60)]
internal sealed class WelcomePage : View { }

internal abstract class BaseOrder : View { }

[PageMetadata(Name = "Orders", Tags = new[] { "sales" })]
[PageReuse(PageReusePolicy.WeakSingleton)]
[PageLoad(NavigationLoadMode.LoadBeforeShow)]
[KeepAttached]
internal sealed partial class OrdersPage : BaseOrder, IBackgroundLoadable
{
    public object Token { get; }
    public Task LoadInBackgroundAsync(object? args) => Task.CompletedTask;
    public Task ApplyBackgroundResultAsync() => Task.CompletedTask;
    public OrdersPage(object token)
    {
        if (NavigationHost != null) throw new InvalidOperationException("Bound during construction.");
        Token = token;
    }
}

internal sealed partial class OrdersPage { }

[RequireRole("supervisor"), RequireAuthenticated, AllowAnonymous]
internal sealed class AuditPage : View { }

[ExcludeFromNavigationCatalog]
internal sealed class ManualPage : View { }

#if WINFORMS
internal sealed class Shell : Form
{
    internal Panel Root { get; } = new Panel { Dock = DockStyle.Fill };
    public Shell() { Controls.Add(Root); ShowInTaskbar = false; Opacity = 0; }
}
#else
internal sealed class Shell : Window
{
    internal System.Windows.Controls.Grid Root { get; } = new System.Windows.Controls.Grid();
    public Shell() { Content = Root; ShowInTaskbar = false; Opacity = 0; }
}
#endif
