
using NekoLib.Core.Inspection;
using NekoLib.Core.Logging;
using NekoLib.Core.Telemetry;
using NekoLib.Navigation.Contracts.Guards;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Contracts.Platform;
using NekoLib.Navigation.Contracts.Runtime;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Core;
using NekoLib.Navigation.Runtime.Factories;
using NekoLib.Navigation.Runtime.Registry;
using NekoLib.Navigation.Runtime.Services;
using NekoLib.Navigation.Runtime.Session;
using NekoLib.Navigation.Toolkit.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace NekoLib.Navigation.Bootstrap
{
   

    /// <summary>
    /// Fluent bootstrap for creating a navigation context, registering pages,
    /// wiring platform services, and activating a fixed navigation host.
    /// </summary>
    public sealed class PageNavBootstrap
    {
        private readonly object _nativeHost;
        private readonly Func<IPlatformAdapter> _createPlatform;
        private PageRegistry? _registry;
        private Action<PageMetadataBuilder>? _pageConfig;
        private Action<ServiceLocator, IPlatformAdapter>? _serviceConfig;
        private Func<IInteractionObserverService>? _interactionObserverFactory;

        private ILogger? _logger;
        private ITelemetry? _telemetry;
        private IInspectionRecorder? _inspection;
        private bool _useGlobalInspection;

        private TimeSpan? _idleTimeout;
        private TimeSpan? _sessionTimeout;

        private Type? _idlePageType;
        private Type? _globalLoadingMaskType;

         
        private PageNavBootstrap(object nativeHost, Func<IPlatformAdapter> createPlatform)
        {
            if (nativeHost == null) throw new ArgumentNullException(nameof(nativeHost));
            _nativeHost = nativeHost;
            _createPlatform = createPlatform;
        }
        // --------------------------------------------------------------------
        // Entry points
        // --------------------------------------------------------------------
 


        /// <summary>
        /// Start a bootstrap chain with a concrete platform adapter such as
        /// <c>WinFormsPlatformAdapter</c> or <c>WpfPlatformAdapter</c>.
        /// </summary>
        public static PageNavBootstrap Use<TPlatform>(object nativeHost) where TPlatform : IPlatformAdapter, new()
        {
            return new PageNavBootstrap(nativeHost, () => new TPlatform());
        }
      

        // --------------------------------------------------------------------
        // Configuration
        // --------------------------------------------------------------------

        /// <summary>Uses an application-selected interaction policy instead of the platform default.</summary>
        /// <param name="factory">Creates a fresh observer on the UI thread for each Start. Bootstrap owns and disposes the result on shutdown or failed startup.</param>
        /// <returns>This bootstrap for chaining.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="factory"/> is null.</exception>
        public PageNavBootstrap UseInteractionObserver(Func<IInteractionObserverService> factory)
        {
            _interactionObserverFactory = factory ?? throw new ArgumentNullException(nameof(factory));
            return this;
        }

        /// <summary>
        /// Use a prebuilt registry instead of assembly scanning/manual page
        /// configuration. Page configuration methods cannot be combined with this.
        /// </summary>
        public PageNavBootstrap UseRegistry(PageRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            return this;
        }

        /// <summary>
        /// Project navigation outcomes into the independent logging pipeline.
        /// </summary>
        public PageNavBootstrap UseLogging(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            return this;
        }

        /// <summary>
        /// Capture correlated page-switch operations in the independent telemetry
        /// pipeline. Authentication remains application-owned and is reported
        /// through <c>NavigationTimingContext</c> when supplied in the arguments.
        /// </summary>
        public PageNavBootstrap UseTelemetry(ITelemetry telemetry)
        {
            _telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
            return this;
        }

        /// <summary>
        /// Forward navigation events into an opt-in observability sink (debug builds).
        /// A disabled sink (e.g. <see cref="NullInspection"/>) is a no-op. Events stay
        /// available through the context event hub regardless.
        /// </summary>
        public PageNavBootstrap UseInspection(IInspectionRecorder inspection)
        {
            _inspection = inspection ?? throw new ArgumentNullException(nameof(inspection));
            _useGlobalInspection = false;
            return this;
        }

        /// <summary>
        /// Resolve the opt-in process-wide observability hub from
        /// <see cref="InspectionProvider.Current"/> when <see cref="Start()"/> runs.
        /// If the current hub is the no-op implementation, no observer is attached.
        /// </summary>
        public PageNavBootstrap UseInspection()
        {
            _inspection = null;
            _useGlobalInspection = true;
            return this;
        }

        /// <summary>
        /// Return to the idle page after <paramref name="milliseconds"/> ms without
        /// any user interaction; also signs the framework-owned session out so
        /// guards re-evaluate on the next attempt. The bootstrap wires the
        /// platform interaction observer and timer adapter automatically; no
        /// consumer code is required.
        /// <para>
        /// The idle page is resolved through the standard registry mechanism:
        /// the page tagged with <c>.AsIdle()</c> / <c>PageRole.Idle</c>, with a
        /// name fallback to a registered page named <c>IdlePage</c>.
        /// </para>
        /// </summary>
        public PageNavBootstrap UseIdleTimeout(int milliseconds)
        {
            if (milliseconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(milliseconds));

            return UseIdleTimeout(TimeSpan.FromMilliseconds(milliseconds));
        }

        /// <summary>
        /// Signs the session out and navigates to the idle page after the configured
        /// time without observed user interaction. An idle-page timeout takes precedence.
        /// </summary>
        /// <param name="timeout">A positive inactivity duration.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is zero or negative.</exception>
        public PageNavBootstrap UseIdleTimeout(TimeSpan timeout)
        {
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout));

            _idleTimeout = timeout;
            return this;
        }

        /// <summary>
        /// Sets the maximum elapsed time from each successful sign-in. Expiration
        /// signs the session out and navigates to the configured idle page.
        /// </summary>
        /// <param name="maximumLifetime">A positive duration independent of user activity.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumLifetime"/> is zero or negative.</exception>
        public PageNavBootstrap UseSessionTimeout(TimeSpan maximumLifetime)
        {
            if (maximumLifetime <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(maximumLifetime));

            _sessionTimeout = maximumLifetime;
            return this;
        }

        /// <summary>
        /// Selects a registered global loading mask for this host. The adapter default can
        /// also be selected explicitly, even when custom masks are registered.
        /// </summary>
        /// <typeparam name="TMask">A concrete global loading mask.</typeparam>
        /// <returns>This bootstrap for chaining.</returns>
        /// <remarks>
        /// The last explicit selection applies to the next startup attempt, including retries.
        /// Selection does not register a custom mask. At startup, a missing or invalid choice
        /// fails before the host is mounted. Without a choice, one custom mask wins automatically,
        /// multiple custom masks are ambiguous, and zero uses the adapter default if available.
        /// </remarks>
        public PageNavBootstrap UseGlobalLoadingMask<TMask>() where TMask : class, IGlobalLoadingMask
        {
            _globalLoadingMaskType = typeof(TMask);
            return this;
        }

        /// <summary>
        /// Declarative shortcut for marking <typeparamref name="TPage"/> as the idle
        /// page (equivalent to <c>ConfigurePages(cfg =&gt; cfg.Page&lt;TPage&gt;().AsIdle())</c>),
        /// surfaced at the top level of the fluent chain.
        /// <para>
        /// Throws if called more than once on the same bootstrap, or if a
        /// <c>.AsIdle()</c> call in <see cref="ConfigurePages(System.Action{PageBuilderConfigurator})"/>
        /// targets a different page. The idle page is exclusive, and split
        /// declarations make navigation behaviour non-obvious.
        /// </para>
        /// </summary>
        public PageNavBootstrap SetIdle<TPage>() where TPage : IPageView
        {
            if (_idlePageType != null)
                throw new InvalidOperationException(
                    $"PageNavBootstrap.SetIdle was already called with '{_idlePageType.FullName}'. " +
                    "Call SetIdle<TPage>() at most once.");
            _idlePageType = typeof(TPage);
            return this;
        }

        /// <summary>
        /// Auto-register pages by scanning an assembly for <c>IPageView</c>
        /// implementations and page metadata attributes.
        /// </summary>
        public PageNavBootstrap RegisterPagesFromAssembly(Assembly asm)
        {
            _assemblies.Add(asm ?? throw new ArgumentNullException(nameof(asm)));
            return this;
        }
 

        /// <summary>
        /// Add application-specific services before the runtime service locator is locked.
        /// </summary>
        public PageNavBootstrap ConfigureServices(Action<ServiceLocator,IPlatformAdapter> configure)
        {
            _serviceConfig = configure ?? throw new ArgumentNullException(nameof(configure));
            return this;
        }
        // 
        /// <summary>
        /// Apply manual page metadata overrides after attribute defaults.
        /// </summary>
        public PageNavBootstrap ConfigurePages(Action<PageMetadataBuilder> configure)
        {
            _pageConfig += configure ?? throw new ArgumentNullException(nameof(configure));
            return this;
        }
        // 
        /// <summary>
        /// Apply manual page metadata overrides through the fluent page DSL.
        /// </summary>
        // 
        public PageNavBootstrap ConfigurePages(Action<PageBuilderConfigurator> configureDsl)
        {
            _pageConfig += builder =>
            {
                var dsl = new PageBuilderConfigurator(builder);
                configureDsl(dsl);
            };

            return this;
        }
        // --------------------------------------------------------------------
        // Build
        // --------------------------------------------------------------------
        private readonly List<Assembly> _assemblies = new();

        /// <summary>Reserve this surface and return its fixed host. A successful start selects it for unqualified calls.</summary>
        /// <exception cref="InvalidOperationException">The surface is reserved or its configuration is invalid.</exception>
        public NavigationHost Start() => StartCore(entry => new NavigationHost(entry));

        /// <summary>Mount the surface and return its fixed host and binding ID.</summary>
        /// <param name="bindingId">The identity of the returned host, assigned only after successful startup.</param>
        public NavigationHost Start(out Guid bindingId)
        {
            var host = Start();
            bindingId = host.BindingId;
            return host;
        }

        /// <summary>Mount a surface and associate it with its strongly typed application owner.</summary>
        /// <param name="owner">The shell or window that owns this mount.</param>
        public NavigationHost<TOwner> Start<TOwner>(TOwner owner) where TOwner : class
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            return (NavigationHost<TOwner>)StartCore(entry => new NavigationHost<TOwner>(entry, owner));
        }

        /// <summary>Mount the surface and return its fixed, strongly typed host and binding ID.</summary>
        /// <param name="owner">The shell or window that owns this mount.</param>
        /// <param name="bindingId">The identity of the returned host, assigned only after successful startup.</param>
        public NavigationHost<TOwner> Start<TOwner>(TOwner owner, out Guid bindingId) where TOwner : class
        {
            var host = Start(owner);
            bindingId = host.BindingId;
            return host;
        }

        private NavigationHost StartCore(Func<NavigationEntry, NavigationHost> createHost)
        {
            // The native surface is known before adapter and page callbacks can reenter Start.
            var mount = new Mount(NavigationService.TargetHost.Reserve(_nativeHost));
            try { return Build(mount, createHost); }
            catch (Exception error)
            {
                mount.Rollback(error);
                throw;
            }
        }

        private sealed class Mount
        {
            internal readonly NavigationTarget.Reservation Reservation;
            internal IDisposable? Observer;
            internal NavigationBootstrapLifetime? Bootstrap;
            internal NavigationEntry? Entry;
            internal IDisposable? Inspection;
            internal IDisposable? Telemetry;

            internal Mount(NavigationTarget.Reservation reservation) => Reservation = reservation;

            internal void Rollback(Exception startupError)
            {
                var cleanup = new NavigationCleanup();
                if (Bootstrap != null) cleanup.Attempt(Bootstrap.StopIdle);
                if (Telemetry != null) cleanup.Attempt(Telemetry.Dispose);
                if (Inspection != null) cleanup.Attempt(Inspection.Dispose);
                if (Entry != null) cleanup.Attempt(Entry.AbortConstruction);
                if (Bootstrap != null) cleanup.Attempt(Bootstrap.Dispose);
                if (Observer != null) cleanup.Attempt(Observer.Dispose);
                if (cleanup.Succeeded && !(startupError is NavigationRollbackException))
                    cleanup.Attempt(Reservation.Release);
                if (!cleanup.Succeeded || startupError is NavigationRollbackException)
                    Reservation.Retain(this);
                cleanup.ThrowIfRollbackFailed(startupError);
            }
        }

        private PageRegistry BuildRegistry(IPlatformAdapter platform, out PageDescriptor? idleDescriptor,
            out Type? globalLoadingMaskType)
        {
            var registry = _registry;
            IEnumerable<PageDescriptor> pages;
            if (registry != null)
            {
                if (_assemblies.Count > 0 || _pageConfig != null || _idlePageType != null)
                    throw new InvalidOperationException(
                        "Cannot configure pages (RegisterPagesFromAssembly / ConfigurePages / SetIdle) " +
                        "when an external registry is supplied via UseRegistry.");

                pages = registry.AllDescriptors();
            }
            else
            {
                var builder = new PageMetadataBuilder();
                foreach (var asm in _assemblies)
                    builder.RegisterFromAssembly(asm);

                if (_idlePageType != null)
                    builder.RegisterType(_idlePageType, d => d.Role = PageRole.Idle);

                _pageConfig?.Invoke(builder);
                pages = builder.Build();
            }

            // Evaluate all registration sources together. Only add a missing adapter
            // default if it wins, and never mutate an externally supplied registry.
            var adapterDefault = platform.GetDefaultLoadingMaskType();
            globalLoadingMaskType = GlobalLoadingMaskSelector.Select(pages, adapterDefault, _globalLoadingMaskType);
            if (adapterDefault != null && globalLoadingMaskType == adapterDefault &&
                !pages.Any(d => d.PageType == adapterDefault))
            {
                var fallback = new PageMetadataBuilder();
                fallback.RegisterType(adapterDefault);
                registry = PageRegistry.FromDescriptors(pages.Concat(fallback.Build()));
            }

            registry ??= PageRegistry.FromDescriptors(pages);
            if (_registry == null)
            {
                // Enforce: at most one page can be tagged Role=Idle. Multiple
                // declarations (e.g. SetIdle<X>() + ConfigurePages(cfg =>
                // cfg.Page<Y>().AsIdle())) leave the runtime to pick one
                // arbitrarily; better to fail loud at bootstrap time.
                var idlePages = registry.AllDescriptors()
                    .Where(d => d.Role == PageRole.Idle)
                    .ToList();
                if (idlePages.Count > 1)
                {
                    var names = string.Join(", ", idlePages.Select(d => d.PageType.FullName));
                    throw new InvalidOperationException(
                        "Multiple idle pages registered: " + names + ". " +
                        "Use SetIdle<TPage>() or .AsIdle() in ConfigurePages — not both, " +
                        "and never targeting different pages.");
                }
            }

            // ------------------------------------------------------------
            // 1b) Resolve the idle page and validate [PageTimeout] placement
            //
            // The idle timeout (seconds) is the *inactivity* timeout, so it is
            // declared on the idle page itself. Any other page carrying a timeout
            // is a configuration mistake — fail loud instead of silently ignoring
            // it (the timeout would never fire, since only the idle descriptor's
            // value is read below).
            // ------------------------------------------------------------
            var allDescriptors = registry.AllDescriptors().ToList();
            idleDescriptor = IdlePageRules.Resolve(allDescriptors);

            if (_sessionTimeout.HasValue && idleDescriptor == null)
                throw new InvalidOperationException(
                    "UseSessionTimeout requires an idle page. Register one and use SetIdle<TPage>() or .AsIdle().");

            foreach (var d in allDescriptors)
            {
                if (d.IdleTimeoutSeconds.HasValue && !ReferenceEquals(d, idleDescriptor))
                    throw new InvalidOperationException(
                        $"Page '{d.PageType.FullName}' declares an idle timeout " +
                        $"({d.IdleTimeoutSeconds}s) but is not the idle page. Declare the " +
                        "timeout on the idle page (PageRole.Idle, an 'idle' tag, or a name " +
                        "containing 'Idle'), or use UseIdleTimeout for the global timeout.");
            }
            return registry;
        }

        private NavigationHost Build(Mount mount, Func<NavigationEntry, NavigationHost> createHost)
        {
            // Validate the platform before allocating any native resources.
            // ------------------------------------------------------------
            // A rejected duplicate must not even run the adapter constructor.
            var platform = _createPlatform();
            if (!platform.CanHandle(_nativeHost))
                throw new InvalidOperationException(
                    $"Platform adapter '{platform.GetType().Name}' cannot handle host of type '{_nativeHost?.GetType().FullName}'.");

            // ------------------------------------------------------------
            var registry = BuildRegistry(platform, out var idleDescriptor, out var globalLoadingMaskType);

            // 3) Service locator (OPEN phase)
            // ------------------------------------------------------------
            var services = new ServiceLocator();

            // ------------------------------------------------------------
            // 4) Create IPageHost from native host
            // ------------------------------------------------------------
            var host = platform.CreateHost(_nativeHost)
                ?? throw new InvalidOperationException(
                    "Platform adapter returned null IPageHost.");

            services.Register(typeof(IPageHost), host);

            // ------------------------------------------------------------
            // 5) Register platform services (from native host)
            // ------------------------------------------------------------
            services.Register(typeof(IEventDispatcherAdapter),
                platform.CreateEventDispatcher(_nativeHost));

            var platformBlocker = platform.CreateInteractionBlocker(_nativeHost);
            if (platformBlocker != null)
            {
                services.Register(
                    typeof(IInteractionBlocker),
                    new ReferenceCountedInteractionBlocker(platformBlocker));
            }

            var observer = _interactionObserverFactory != null
                ? _interactionObserverFactory() ?? throw new InvalidOperationException("The interaction observer factory returned null.")
                : platform.CreateInteractionObserverAdapter(_nativeHost);
            if (observer != null)
                services.Register(typeof(IInteractionObserverService), observer);

            mount.Observer = observer as IDisposable;
            var timerAdapter = platform.CreateTimerAdapter()
                ?? throw new InvalidOperationException("The platform did not create an idle timer.");
            var bootstrapLifetime = new NavigationBootstrapLifetime(
                observer, timerAdapter,
                dispatcher: services.Get<IEventDispatcherAdapter>());
            mount.Bootstrap = bootstrapLifetime;
            mount.Observer = null; // Ownership transferred to the bootstrap lifetime.

            var subscriber = platform.CreateEventSubscriber(_nativeHost);
            if (subscriber != null)
                services.Register(typeof(IEventSubscriptionAdapter), subscriber);

            var focusObserver = platform.CreateFocusObserver(_nativeHost);
            if (focusObserver != null)
                services.Register(typeof(IFocusObserverAdapter), focusObserver);

            services.Register(typeof(ITimerAdapter), timerAdapter);

            // ------------------------------------------------------------
            // 6) Runtime services
            // ------------------------------------------------------------
            var pageFactory = new PageFactory();

            // NAV-008(d): PageFactory.Warn had no subscriber anywhere, so every page
            // and every surface was being built through the migration-only
            // default-constructor fallback in complete silence — nothing here ever
            // registers a factory. Give the event a real consumer instead of touching
            // the frozen PageFactory. Capture the logger in a local so the handler
            // does not root this builder for the lifetime of the factory.
            var warnLogger = _logger;
            pageFactory.Warn += message =>
            {
                if (warnLogger != null)
                    warnLogger.Warn(message, category: "Navigation");
                else
                    System.Diagnostics.Debug.WriteLine(message);
            };

            services.Register(typeof(PageFactory), pageFactory);

            // Replaces the legacy OverlayService with three ISP-friendly services.
            var viewHost = host as IViewHost
                ?? throw new InvalidOperationException(
                    "The platform page host must also implement IViewHost.");

            // NAV-010: the platform toolkit is the same probe shape as IViewHost
            // above, deliberately. A factory method on IPlatformAdapter would break
            // every third-party adapter; an adapter whose host does not implement
            // INavigationToolkit just leaves it unregistered, and anchored surface
            // placement falls back to reading its own parent.
            if (host is INavigationToolkit navigationToolkit)
                services.Register(typeof(INavigationToolkit), navigationToolkit);

            IInteractionBlocker modalBlocker = null;
            if (services.CanResolve(typeof(IInteractionBlocker)))
                modalBlocker = (IInteractionBlocker)services.Get(typeof(IInteractionBlocker));

            IEventDispatcherAdapter uiDispatcher = null;
            if (services.CanResolve(typeof(IEventDispatcherAdapter)))
                uiDispatcher = (IEventDispatcherAdapter)services.Get(typeof(IEventDispatcherAdapter));

            var toastService = new ToastService(viewHost, pageFactory, uiDispatcher);
            services.Register(typeof(IToastService), toastService);

            var dialogService = new DialogService(viewHost, pageFactory, modalBlocker);
            services.Register(typeof(IDialogService), dialogService);

            var promptService = new PromptService(viewHost, pageFactory, modalBlocker);
            services.Register(typeof(IPromptService), promptService);

            var popoverService = new PopoverService(viewHost, pageFactory, focusObserver);
            services.Register(typeof(IPopoverService), popoverService);

            if (modalBlocker is IPageAwareInteractionBlocker pageAwareBlocker)
            {
                ((INavigationInteractionBlockerAware)toastService)
                    .AttachInteractionBlocker(pageAwareBlocker);
                ((INavigationInteractionBlockerAware)dialogService)
                    .AttachInteractionBlocker(pageAwareBlocker);
                ((INavigationInteractionBlockerAware)promptService)
                    .AttachInteractionBlocker(pageAwareBlocker);
                ((INavigationInteractionBlockerAware)popoverService)
                    .AttachInteractionBlocker(pageAwareBlocker);
            }

            _serviceConfig?.Invoke(services, platform);

            // ------------------------------------------------------------
            // 9) Create NavigationContext
            // ------------------------------------------------------------
            var context = new NavigationContext(
                host: host,
                services: services,
                registry: registry,
                platform: platform,
                logger: _logger,
                globalLoadingMaskType: globalLoadingMaskType
            );
            // ------------------------------------------------------------
            // Diagnostics bridge (optional)
            // ------------------------------------------------------------

            // Opt-in observability: the observer projects the runtime's internal
            // scalar trace without retaining pages or payloads. No-op when disabled.
            var resolvedInspection = _useGlobalInspection
                ? InspectionProvider.Current
                : _inspection;

            services.Register(context);

            // Make the framework-owned session resolvable by both its concrete
            // type and the IUserContext contract guards consume. Same instance:
            // mutating context.Session is immediately visible to any service or
            // guard that resolves it from the locator.
            services.Register(typeof(NavigationSession), context.Session);
            services.Register(typeof(IUserContext), context.Session);

            // ------------------------------------------------------------
            // 10) Lock services
            // ------------------------------------------------------------
            services.Lock();

            // ------------------------------------------------------------
            // 11) Optional idle timeout
            //
            // Wires the platform interaction observer + timer adapter so any
            // period without UI input longer than the effective interval returns
            // to the idle page and signs the built-in session out. The consumer
            // writes no timer/observer/session code.
            //
            // Effective interval (idle page wins, global is fallback):
            //   idle page [PageTimeout]/.IdleTimeout(seconds)  ->  UseIdleTimeout.
            // A timeout declared on the idle page also enables the timer on its
            // own, so UseIdleTimeout is not required when the idle page sets one.
            // ------------------------------------------------------------
            var effectiveIdleTimeout = idleDescriptor?.IdleTimeoutSeconds is int idleSeconds && idleSeconds > 0
                ? TimeSpan.FromSeconds(idleSeconds)
                : _idleTimeout;

            var entry = new NavigationEntry(mount.Reservation, new NavigationRuntime(context),
                createHost, bootstrapLifetime);
            mount.Entry = entry;

            // Observe initial timer configuration, but do not accept work until publication.
            mount.Inspection = resolvedInspection != null && resolvedInspection.IsEnabled
                ? InspectionNavigationObserver.Attach(context, resolvedInspection)
                : NekoLib.Core.Disposable.Empty;
            mount.Telemetry = _telemetry != null
                ? NavigationTelemetryObserver.Attach(context.Events, _telemetry)
                : NekoLib.Core.Disposable.Empty;

            if (effectiveIdleTimeout.HasValue)
                bootstrapLifetime.ConfigureIdle(effectiveIdleTimeout.Value, entry);
            if (_sessionTimeout.HasValue)
                bootstrapLifetime.ConfigureSessionTimeout(_sessionTimeout.Value, entry);

            return entry.Activate(NavigationObservationLifetime.Combine(mount.Inspection, mount.Telemetry));
        }
    }
}
