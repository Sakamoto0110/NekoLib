using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.WinForms.Adapters;

namespace NekoLib.Navigation.RuntimeTests.WinFormsSmoke
{
    internal static class Program
    {
        [STAThread]
        internal static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    /// <summary>
    /// WinForms counterpart of the WPF smoke window: same controls, same labels and
    /// the same navigation host layout, so the two platforms can be compared step by
    /// step. The left column sits OUTSIDE the navigation host, so its buttons stay
    /// interactive while a modal blocks the host. Navigation buttons explicitly
    /// report input because the interaction observer watches the host subtree.
    /// </summary>
    internal sealed class MainForm : Form
    {
        private const int LeftColumnWidth = 340;

        private NavigationHost _navigation;
        private bool _closing;
        private bool _canClose;
        private readonly Panel _host = new Panel { Dock = DockStyle.Fill, BackColor = Color.Gainsboro };
        private readonly ListBox _log = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            Font = new Font("Consolas", 8.25F)
        };

        public MainForm()
        {
            Text = "NekoLib.Navigation — WinForms smoke test";
            ClientSize = new Size(1040, 800);
            StartPosition = FormStartPosition.CenterScreen;

            Controls.Add(BuildLayout());

            // The host must be realized before Navigation marshals anything to it, so
            // bootstrap runs on Load rather than in the constructor.
            Load += (_, __) =>
            {
                BuildNavigation();
                _ = _navigation.GoIdleAsync();
            };

            // FormClosing keeps the message pump alive while the runtime tears down.
            FormClosing += async (_, e) =>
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
                    BeginInvoke(new Action(Close));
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
        private Control BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LeftColumnWidth));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // --- left column: buttons (auto) + log (fill) ---
            var left = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0, 0, 10, 0)
            };
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false
            };

            buttons.Controls.Add(Header("Navegação"));
            buttons.Controls.Add(Btn("Ir: Dashboard", async (_, __) => await NavigateFromSidebar(() => _navigation.SwitchPage<DashboardPage>())));
            buttons.Controls.Add(Btn("Ir: Idle", async (_, __) => await NavigateFromSidebar(_navigation.GoIdleAsync)));
            buttons.Controls.Add(Btn("Voltar (Back)", async (_, __) => await NavigateFromSidebar(async () => Log("GoBack -> " + await _navigation.GoBackAsync()))));

            buttons.Controls.Add(Header("Overlays (caixas, não tela cheia)"));
            buttons.Controls.Add(Btn("Dialog (modal, bool)", async (_, __) => await Try(async () => Log("Dialog -> " + await _navigation.ShowDialogAsync<SampleDialog>()))));
            buttons.Controls.Add(Btn("Prompt (modal, texto)", async (_, __) => await Try(async () =>
            {
                var result = await _navigation.ShowPromptAsync<SamplePrompt, string>();
                Log("Prompt -> " + (result == null ? "(cancelado)" : "\"" + result + "\""));
            })));
            buttons.Controls.Add(Btn("Toast (bottom-right, 3s)", (_, __) => Run(() => { Log("Toast"); _navigation.ShowToast<SampleToast>(durationMs: 3000); })));
            buttons.Controls.Add(Btn("Popover (top-left)", async (_, __) => await Try(async () => Log("Popover -> " + await _navigation.ShowPopoverAsync<SamplePopover>()))));

            buttons.Controls.Add(Header("Sessão / guards"));
            buttons.Controls.Add(Btn("SignIn(\"admin\")", (_, __) => Run(() => { _navigation.Session.SignIn("admin"); Log("SignIn(admin) — auth=" + _navigation.Session.IsAuthenticated); })));
            buttons.Controls.Add(Btn("SignOut", (_, __) => Run(() => { _navigation.Session.SignOut(); Log("SignOut — auth=" + _navigation.Session.IsAuthenticated); })));

            // Reset keeps the context alive; Shutdown unmounts the facade and Start
            // remounts a fresh one, which is how repeated mount/shutdown is exercised.
            buttons.Controls.Add(Header("Ciclo de vida"));
            buttons.Controls.Add(Btn("Reset (ResetAsync)", async (_, __) => await Try(async () =>
            {
                // ResetAsync deliberately does not navigate: it tears the shell down
                // and leaves the context alive so the application decides what comes
                // next. Going to Idle is what a real shell would do, and it keeps the
                // button from looking like a dead end.
                await _navigation.ResetAsync();
                Log("ResetAsync concluído — indo para Idle");
                await _navigation.GoIdleAsync();
            })));
            buttons.Controls.Add(Btn("Shutdown", async (_, __) => await Try(async () =>
            {
                await _navigation.Shutdown();
                Log("Shutdown concluído — use Start para remontar");
            })));
            buttons.Controls.Add(Btn("Start (re-bootstrap)", (_, __) => Run(() =>
            {
                BuildNavigation();
                _ = _navigation.GoIdleAsync();
            })));

            buttons.Controls.Add(Header("Log"));
            buttons.Controls.Add(Btn("Limpar log", (_, __) => _log.Items.Clear()));

            left.Controls.Add(buttons, 0, 0);

            var logBox = new GroupBox
            {
                Text = "Eventos",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 8, 0, 0),
                Padding = new Padding(6)
            };
            logBox.Controls.Add(_log);
            left.Controls.Add(logBox, 0, 1);

            root.Controls.Add(left, 0, 0);

            // --- right column: navigation host, framed like the WPF scenario ---
            var hostFrame = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(1),
                BackColor = Color.DarkGray,
                Margin = new Padding(0)
            };
            hostFrame.Controls.Add(_host);
            root.Controls.Add(hostFrame, 1, 0);

            return root;
        }

        // -----------------------------------------------------------------
        // Bootstrap + event logging
        // -----------------------------------------------------------------
        private void BuildNavigation()
        {
            if (_closing) return;
            _navigation = PageNavBootstrap
                .Use<WinFormsPlatformAdapter>(_host)
                .RegisterPagesFromAssembly(typeof(MainForm).Assembly)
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
        private static string PageName(IPageView page) => page?.Name ?? "—";

        // Every handler is guarded: after Shutdown the facade is unmounted, so any
        // navigation, surface, or session call throws until Start remounts it.
        private Task NavigateFromSidebar(Func<Task> action) => Try(() =>
        {
            _navigation.NotifyUserInteraction();
            return action();
        });

        private async Task Try(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) { Log("ERRO: " + ex.Message); }
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) { Log("ERRO: " + ex.Message); }
        }

        private void Log(string message)
        {
            var line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message;

            if (!_log.IsHandleCreated || !_log.InvokeRequired)
                InsertLogLine(line);
            else
                _log.BeginInvoke((Action)(() => InsertLogLine(line)));
        }

        private void InsertLogLine(string line)
        {
            if (_log.IsDisposed)
                return;

            _log.Items.Insert(0, line);
        }

        private static Button Btn(string text, EventHandler onClick)
        {
            var button = new Button
            {
                Text = text,
                Width = LeftColumnWidth - 12,
                Height = 34,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 0, 0, 5),
                UseVisualStyleBackColor = true
            };
            button.Click += onClick;
            return button;
        }

        private static Label Header(string text) => new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Color.DimGray,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Margin = new Padding(0, 10, 0, 4)
        };
    }
}
