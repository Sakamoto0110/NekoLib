using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Navigation;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Metadata.Attributes;
#if WINFORMS
using Native = System.Windows.Forms;
using Owner = System.Windows.Forms.Form;
using Panel = System.Windows.Forms.Panel;
using Adapter = NekoLib.Navigation.WinForms.Adapters.WinFormsPlatformAdapter;
using Page = NekoLib.Navigation.WinForms.Hosting.PageView;
#else
using System.Windows.Threading;
using Owner = System.Windows.Window;
using Panel = System.Windows.Controls.Grid;
using Adapter = NekoLib.Navigation.Wpf.Adapters.WpfPlatformAdapter;
using Page = NekoLib.Navigation.Wpf.Hosting.PageView;
#endif

namespace NavigationHosts
{
    public sealed class Home : Page { }

    public sealed class Gate
    {
        public readonly TaskCompletionSource<bool> Started = Program.Signal();
        public readonly TaskCompletionSource<bool> Release = Program.Signal();
        public int Applied;
    }

    public abstract class Loading : Page, IBackgroundLoadable
    {
        private Gate _gate = null!;
        public Task LoadInBackgroundAsync(object? payload)
        {
            _gate = (Gate)(payload ?? throw new ArgumentNullException(nameof(payload)));
            _gate.Started.TrySetResult(NavigationHost != null);
            return _gate.Release.Task;
        }
        public Task ApplyBackgroundResultAsync()
        {
            Interlocked.Increment(ref _gate.Applied);
            return Task.CompletedTask;
        }
    }

    [PageLoad(NavigationLoadMode.LoadBeforeShow)]
    public sealed class Before : Loading { }
    [PageLoad(NavigationLoadMode.ShowImmediately)]
    public sealed class Immediate : Loading { }
    [PageLoad(NavigationLoadMode.LoadInBackground)]
    public sealed class Background : Loading { }

    internal interface IShell
    {
        int ThreadId { get; }
        Guid Id { get; }
    }

    internal sealed class Shell<T> : Owner, IShell
    {
        public int ThreadId { get; } = Thread.CurrentThread.ManagedThreadId;
        public Guid Id { get; private set; }
        public readonly Panel Root = new Panel();

        public PageNavBootstrap CreateBootstrap()
        {
#if WINFORMS
            Controls.Add(Root);
            _ = Root.Handle;
#else
            Content = Root;
#endif
            return PageNavBootstrap.Use<Adapter>(Root);
        }

        public PageNavBootstrap Configure() =>
            CreateBootstrap().ConfigurePages(b =>
            {
                b.Register<Home>();
                b.Register<Before>();
                b.Register<Immediate>();
                b.Register<Background>();
            });

        public NavigationHost<Shell<T>> Start()
        {
            var fixedHost = Configure().Start(this, out var id);
            if (id == Guid.Empty || id != fixedHost.BindingId || !ReferenceEquals(fixedHost.Owner, this))
                throw new InvalidOperationException("Typed startup returned a different binding.");
            Id = id;
            return fixedHost;
        }
    }

    internal sealed class Loop : IDisposable
    {
        private readonly Thread _thread;
        private readonly TaskCompletionSource<bool> _ready = Program.Signal();
        private readonly List<Owner> _windows = new List<Owner>();
        private Action<Action> _post = null!;

        public Loop()
        {
            _thread = new Thread(Run) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_ready.Task.Wait(10000)) throw new TimeoutException("UI loop did not start.");
        }

        private void Run()
        {
            try
            {
#if WINFORMS
                using var root = new Native.Control();
                _ = root.Handle;
                _post = action => root.BeginInvoke(action);
                _post(() => _ready.SetResult(true));
                Native.Application.Run();
#else
                var dispatcher = Dispatcher.CurrentDispatcher;
                _post = action => dispatcher.BeginInvoke(action);
                _post(() => _ready.SetResult(true));
                Dispatcher.Run();
#endif
            }
            catch (Exception error) { _ready.TrySetException(error); }
        }

        public Task<NavigationHost<Shell<T>>> Start<T>() =>
            Mount<T, NavigationHost<Shell<T>>>(owner => owner.Start());

        public Task<NavigationHost> StartMaskHost(Func<PageNavBootstrap, NavigationHost> start) =>
            Mount<object, NavigationHost>(owner => start(owner.CreateBootstrap()));

        public Task<NavigationHost> StartWithoutOwner() => Mount<object, NavigationHost>(owner =>
        {
            var host = owner.Configure().Start(out var id);
            if (id == Guid.Empty || id != host.BindingId || !ReferenceEquals(host, NavigationService.TargetHost[id]))
                throw new InvalidOperationException("Untyped startup returned a different binding.");
            return host;
        });

        private Task<TResult> Mount<T, TResult>(Func<Shell<T>, TResult> mount)
        {
            var completion = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _post(() =>
            {
                try
                {
                    var owner = new Shell<T>();
                    _windows.Add(owner);
                    completion.SetResult(mount(owner));
                }
                catch (Exception error) { completion.SetException(error); }
            });
            return completion.Task;
        }

        public void Dispose()
        {
            _post(() =>
            {
                foreach (var window in _windows)
                {
                    window.Close();
#if WINFORMS
                    window.Dispose();
#endif
                }
                _windows.Clear();
#if WINFORMS
                Native.Application.ExitThread();
#else
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
#endif
            });
            if (!_thread.Join(10000)) throw new TimeoutException("UI loop did not stop.");
        }
    }

    internal static class Program
    {
        internal static TaskCompletionSource<bool> Signal() =>
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class Listener
        {
            public readonly ConcurrentBag<Guid> Seen = new ConcurrentBag<Guid>();
            public void Record(INavigationHost<IShell> sender, NavigatedEventArgs args)
            {
                IShell owner = sender.Owner;
                Seen.Add(owner.Id == args.BindingId && owner.ThreadId == Thread.CurrentThread.ManagedThreadId &&
                    ReferenceEquals(sender, ((Page)args.To).NavigationHost) ? owner.Id : Guid.Empty);
            }
        }

        private static async Task Exercise(Dictionary<string, WeakReference> released)
        {
            var target = NavigationService.TargetHost;
            Check(target.CurrentHost == null && NavigationService.CurrentPage == null, "Unexpected initial selection.");
            using var a = new Loop();
            using var b = new Loop();
            await MaskElection.Exercise(a, b);
            var plain = await a.StartWithoutOwner();
            await target.SwitchPage<Home>();
            Check(ReferenceEquals(plain, NavigationService.CurrentHost) && plain.Current is Home &&
                ReferenceEquals(plain.Current, target.CurrentPage), "Single-host route failed.");
            await target.Shutdown();
            var first = await a.Start<int>();
            var hosts = new INavigationHost<IShell>[]
            {
                first, await a.Start<string>(), await a.Start<long>(), await a.Start<DateTime>(),
                await a.Start<short>(), await b.Start<TimeSpan>(), await b.Start<byte>(),
                await b.Start<char>(), await b.Start<float>(), await b.Start<decimal>()
            };
            var captured = NavigationService.CurrentHost;
            Check(ReferenceEquals(captured, hosts[9]), "The last successful startup was not selected.");
            var listener = new Listener();
            released.Add("subscriber", new WeakReference(listener));
            int local = 0;
            first.Navigated += (sender, _) => { Shell<int> shell = sender.Owner; local++; };
            NavigationEventHandler<IShell, NavigatedEventArgs> handler = listener.Record;
            foreach (var host in hosts)
            {
                host.Navigated += handler;
                host.Navigated += handler;
                host.Navigated -= handler;
            }
            await Task.WhenAll(hosts.Select(host => host.SwitchPage<Home>()));
            Check(local == 1 && hosts.Select(h => h.BindingId).OrderBy(x => x)
                .SequenceEqual(listener.Seen.OrderBy(x => x)), "Duplicate or foreign delivery.");
            Check(hosts.Select(h => h.GetType()).Distinct().Count() == 10, "Owner types collapsed.");
            for (int i = 0; i < hosts.Length; i++)
            {
                released.Add("host" + i, new WeakReference(hosts[i]));
                released.Add("page" + i, new WeakReference(hosts[i].Current));
                released.Add("owner" + i, new WeakReference(hosts[i].Owner));
            }
            var selected = new ConcurrentBag<Guid>();
            target.Navigated += (sender, _) => selected.Add(sender.BindingId);
            for (int i = 0; i < 3; i++)
            {
                var host = hosts[i];
                var gate = new Gate();
                var page = new[] { typeof(Before), typeof(Immediate), typeof(Background) }[i];
                Check(ReferenceEquals(target[host.BindingId], host) && ReferenceEquals(target.CurrentHost, host) &&
                    ReferenceEquals(NavigationService.CurrentPage, host.Current) && ReferenceEquals(captured, hosts[9]),
                    "The selected host, fixed snapshot or current page changed unexpectedly.");
                var load = target.SwitchPage(page, NavigationArgs.Default(gate));
                Check(await gate.Started.Task, "Page loaded without the owning host.");
                var other = NavigationService.TargetHost[hosts[9].BindingId];
                if (i == 2) await load;
                var stop = host.Shutdown();
                Check(!host.IsActive && ReferenceEquals(stop, host.Shutdown()), "Shutdown was not shared.");
                if (i < 2) Check(!stop.IsCompleted, "An admitted foreground load escaped the drain.");
                await NavigationService.SwitchPage<Home>();
                if (i == 2) await stop;
                gate.Release.SetResult(true);
                await load;
                await stop;
                Check(gate.Applied == (i == 2 ? 0 : 1), "Incorrect apply count.");
                Check(other.IsActive && other.Current is Home && host.Current == null, "Host isolation failed.");
            }
            Check(selected.Count == 3 && selected.All(id => id == hosts[9].BindingId),
                "A selected event escaped its originating selection.");
            _ = target[hosts[8].BindingId];
            await target.Shutdown();
            Check(!hosts[8].IsActive && hosts[9].IsActive && ReferenceEquals(NavigationService.CurrentHost, captured),
                "Target shutdown did not restore the previous selection.");
            await Task.WhenAll(hosts.Select(h => h.Shutdown()));
            Check(NavigationService.CurrentHost == null && target.CurrentPage == null, "A stopped host is still selected.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run(Dictionary<string, WeakReference> released)
        {
            var task = Exercise(released);
            if (Task.WhenAny(task, Task.Delay(45000)).GetAwaiter().GetResult() != task)
                throw new TimeoutException("Native binding exercise stalled.");
            task.GetAwaiter().GetResult();
        }

        public static int Main()
        {
            try
            {
                var released = new Dictionary<string, WeakReference>();
                Run(released);
                for (int i = 0; i < 8 && released.Values.Any(w => w.IsAlive); i++)
                {
                    Thread.Sleep(100);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                }
                var live = released.Where(p => p.Value.IsAlive).Select(p => p.Key).ToArray();
                Check(live.Length == 0, "Retained: " + string.Join(", ", live));
                Console.WriteLine("PASS both Start ID overloads, live target, 10 owners, 2 STA loops, 3 load modes, 31 released references.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
