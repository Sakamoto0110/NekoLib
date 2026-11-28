using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NekoLib.Navigation.Contracts.Pages;

namespace NekoLib.Navigation.Wpf.Hosting
{
    /// <summary>
    /// WPF base class for toast views. Anchored to bottom-right by default and
    /// dismisses on click (early-dismiss equivalent to the WinForms toast base).
    /// </summary>
    /// <remarks>
    /// <b>Reachability:</b> a click on the background and on most children
    /// dismisses, because the input system re-raises
    /// <see cref="UIElement.MouseLeftButtonDown"/> along the bubble route of
    /// <c>Mouse.MouseDownEvent</c>. A child that marks the event handled does not
    /// — <see cref="System.Windows.Controls.Primitives.ButtonBase"/> does so
    /// outside <c>ClickMode.Hover</c>. A toast that contains child controls must
    /// therefore offer an explicit close affordance calling <see cref="Dismiss"/>.
    /// The WinForms base is stricter — see the overlay section of the Navigation
    /// README.
    /// </remarks>
    public class ToastViewBase : UserControl, IToastView
    {
        private Action _dismissCallback;

        /// <inheritdoc />
        public object NativeView => this;
        /// <inheritdoc />
        public bool IsDisposed { get; private set; }

        /// <summary>Gets whether the control is running inside the WPF designer.</summary>
        public bool DesignMode =>
            base.GetValue(DesignerProperties.IsInDesignModeProperty) is bool b && b;

        /// <summary>Initializes a designer-safe anchored toast surface.</summary>
        protected ToastViewBase()
        {
            Name = GetType().Name;
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(0, 0, 20, 20);
            Focusable = false;

            MouseLeftButtonDown += OnViewClicked;
        }

        /// <inheritdoc />
        void IToastView.BindDismiss(Action dismissCallback)
            => _dismissCallback = dismissCallback;

        /// <inheritdoc />
        void IToastView.OnShown(object? payload) => OnShown(payload);

        /// <summary>Override to react to the toast becoming visible.</summary>
        protected virtual void OnShown(object? payload) { }

        /// <summary>Programmatic early dismiss. Equivalent to the user clicking the toast.</summary>
        protected void Dismiss() => _dismissCallback?.Invoke();

        private void OnViewClicked(object sender, MouseButtonEventArgs e)
            => _dismissCallback?.Invoke();

        /// <summary>
        /// NAV-009(b): virtual so a subclass can extend disposal, the way the
        /// WinForms bases allow through <c>Dispose(bool)</c>. An override must call
        /// <c>base.Dispose()</c> — that is what unsubscribes the click handler,
        /// clears the dismiss callback and sets <see cref="IsDisposed"/>.
        /// </summary>
        public virtual void Dispose()
        {
            if (IsDisposed) return;
            MouseLeftButtonDown -= OnViewClicked;
            _dismissCallback = null;
            IsDisposed = true;
        }
    }
}
