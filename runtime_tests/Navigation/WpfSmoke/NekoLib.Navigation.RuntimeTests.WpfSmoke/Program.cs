using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NekoLib.Navigation;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Wpf.Adapters;

namespace NekoLib.Navigation.RuntimeTests.WpfSmoke
{
    internal static class Program
    {
        [STAThread]
        internal static void Main()
        {
            var app = new Application();
            app.Run(new MainWindow());
        }
    }

    internal sealed class MainWindow : Window
    {
        private NavigationHost _navigation;
        private bool _closing;
        private bool _canClose;
        private readonly Grid _host = new Grid { ClipToBounds = true };
        private readonly ListBox _log = new ListBox { FontFamily = new FontFamily("Consolas"), FontSize = 11 };

        public MainWindow()
        {
            Title = "NekoLib.Navigation — WPF smoke test";
            Width = 1040;
            Height = 840;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            Content = BuildLayout();
            BuildNavigation();

            Loaded += (_, __) => _ = _navigation.GoIdleAsync();
            Closing += async (_, e) =>
            {
                if (_canClose || _navigation == null) return;
                e.Cancel = true;
                if (_closing) return;
                _closing = true;
                try
                {
                    await _navigation.Shutdown();
                    // Defer the second Close until this cancelable callback has returned.
                    _canClose = true;
                    await Dispatcher.InvokeAsync(Close);
                }
                catch (Exception error)
                {
                    _closing = false;
                    Log("Shutdown failed: " + error.Message);
                }
            };
        }

        // -----------------------------------------------------------------
        // Layout: left = controls + log, right = navigation host
        // -----------------------------------------------------------------
        private UIElement BuildLayout()
        {
            var root = new Grid { Margin = new Thickness(10) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // --- left column: buttons (top) + log (fill) ---
            var left = new Grid { Margin = new Thickness(0, 0, 10, 0) };
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var buttons = new StackPanel();
            buttons.Children.Add(Header("Navegação"));
            buttons.Children.Add(Btn("Ir: Dashboard", async (_, __) => await NavigateFromSidebar(() => _navigation.SwitchPage<DashboardPage>())));
            buttons.Children.Add(Btn("Ir: Idle", async (_, __) => await NavigateFromSidebar(_navigation.GoIdleAsync)));
            buttons.Children.Add(Btn("Voltar (Back)", async (_, __) => await NavigateFromSidebar(async () => Log("GoBack -> " + await _navigation.GoBackAsync()))));

            buttons.Children.Add(Header("Overlays (caixas, não tela cheia)"));
            buttons.Children.Add(Btn("Dialog (modal, bool)", async (_, __) => await Try(async () => Log("Dialog -> " + await _navigation.ShowDialogAsync<SampleDialog>()))));
            buttons.Children.Add(Btn("Prompt (modal, texto)", async (_, __) => await Try(async () =>
            {
                var r = await _navigation.ShowPromptAsync<SamplePrompt, string>();
                Log("Prompt -> " + (r == null ? "(cancelado)" : "\"" + r + "\""));
            })));
            buttons.Children.Add(Btn("Toast (bottom-right, 3s)", (_, __) => Run(() => { Log("Toast"); _navigation.ShowToast<SampleToast>(durationMs: 3000); })));
            buttons.Children.Add(Btn("Popover (top-left)", async (_, __) => await Try(async () => Log("Popover -> " + await _navigation.ShowPopoverAsync<SamplePopover>()))));

            buttons.Children.Add(Header("Sessão / guards"));
            buttons.Children.Add(Btn("SignIn(\"admin\")", (_, __) => Run(() => { _navigation.Session.SignIn("admin"); Log("SignIn(admin) — auth=" + _navigation.Session.IsAuthenticated); })));
            buttons.Children.Add(Btn("SignOut", (_, __) => Run(() => { _navigation.Session.SignOut(); Log("SignOut — auth=" + _navigation.Session.IsAuthenticated); })));

            // Reset keeps the context alive; Shutdown unmounts the facade and Start
            // remounts a fresh one, which is how repeated mount/shutdown is exercised.
            buttons.Children.Add(Header("Ciclo de vida"));
            buttons.Children.Add(Btn("Reset (ResetAsync)", async (_, __) => await Try(async () =>
            {
                // ResetAsync deliberately does not navigate: it tears the shell down
                // and leaves the context alive so the application decides what comes
                // next. Going to Idle is what a real shell would do, and it keeps the
                // button from looking like a dead end.
                await _navigation.ResetAsync();
                Log("ResetAsync concluído — indo para Idle");
                await _navigation.GoIdleAsync();
            })));
            buttons.Children.Add(Btn("Shutdown", async (_, __) => await Try(async () =>
            {
                await _navigation.Shutdown();
                Log("Shutdown concluído — use Start para remontar");
            })));
            buttons.Children.Add(Btn("Start (re-bootstrap)", (_, __) => Run(() =>
            {
                BuildNavigation();
                _ = _navigation.GoIdleAsync();
            })));

            buttons.Children.Add(Header("Log"));
            buttons.Children.Add(Btn("Limpar log", (_, __) => _log.Items.Clear()));
            Grid.SetRow(buttons, 0);
            left.Children.Add(buttons);

            var logBox = new GroupBox { Header = "Eventos", Margin = new Thickness(0, 8, 0, 0), Content = _log };
            Grid.SetRow(logBox, 1);
            left.Children.Add(logBox);

            Grid.SetColumn(left, 0);
            root.Children.Add(left);

            // --- right column: navigation host ---
            _host.Background = Brushes.Gainsboro;
            var hostFrame = new Border
            {
                BorderBrush = Brushes.DarkGray,
                BorderThickness = new Thickness(1),
                Child = _host
            };
            Grid.SetColumn(hostFrame, 1);
            root.Children.Add(hostFrame);

            return root;
        }

        // -----------------------------------------------------------------
        // Bootstrap + event logging (the "lots of feedback" part)
        // -----------------------------------------------------------------
        private void BuildNavigation()
        {
            if (_closing) return;
            _navigation = PageNavBootstrap
                .Use<WpfPlatformAdapter>(_host)
                .RegisterPagesFromAssembly(typeof(MainWindow).Assembly)
                .SetIdle<IdlePage>()                              // idle role + [PageTimeout(20)] on the page
                .ConfigurePages(cfg => cfg.Page<DashboardPage>().StrongSingleton())
                .Start(this);

            _navigation.Navigating += (_, e) => Log("Navigating:     " + PageName(e.From) + " -> " + e.Target.Name);
            _navigation.Navigated += (_, e) => Log("Navigated:      " + PageName(e.From) + " -> " + PageName(e.To));
            _navigation.NavigationFailed += (_, e) => Log("NavFailed:      " + e.Target.Name + " — " + e.Error.Message);
            _navigation.CurrentChanged += (_, e) => Log("CurrentChanged: " + PageName(e.Page));
            _navigation.HistoryChanged += (sender, _) => Log("HistoryChanged: CanGoBack=" + sender.CanGoBack);
            _navigation.Events.NavigationLogged += e => Log("   · diag: " + e);
            _navigation.Events.GuardDenied += e => Log("   · guard denied: " + e);

            Log("Bootstrap pronto. Idle timeout = 20s (via [PageTimeout(20)] na IdlePage).");
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------
        private static string PageName(IPageView p) => p?.Name ?? "—";

        // Every handler is guarded: after Shutdown the facade is unmounted, so any
        // navigation, surface, or session call throws until Start remounts it.
        private System.Threading.Tasks.Task NavigateFromSidebar(Func<System.Threading.Tasks.Task> action) => Try(() =>
        {
            _navigation.NotifyUserInteraction();
            return action();
        });

        private async System.Threading.Tasks.Task Try(Func<System.Threading.Tasks.Task> action)
        {
            try { await action(); }
            catch (Exception ex) { Log("ERRO: " + ex.Message); }
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) { Log("ERRO: " + ex.Message); }
        }

        private void Log(string msg)
        {
            var line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg;
            if (_log.Dispatcher.CheckAccess())
                _log.Items.Insert(0, line);
            else
                _log.Dispatcher.BeginInvoke(new Action(() => _log.Items.Insert(0, line)));
        }

        private static Button Btn(string text, RoutedEventHandler onClick)
        {
            var b = new Button
            {
                Content = text,
                Margin = new Thickness(0, 0, 0, 5),
                Padding = new Thickness(8, 7, 8, 7),
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            b.Click += onClick;
            return b;
        }

        private static TextBlock Header(string text) => new TextBlock
        {
            Text = text,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.DimGray,
            Margin = new Thickness(0, 10, 0, 4)
        };
    }
}
