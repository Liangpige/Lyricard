using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amc
{
    /// <summary>
    /// Window-level behaviour of the control panel: a minimising "pop" instead of the hard
    /// snap WPF does on a borderless window, and a real taskbar toggle.
    ///
    /// Why the toggle needs code at all: this window is <c>WindowStyle=None</c>, so Windows
    /// gives it WS_POPUP without WS_MINIMIZEBOX. Explorer's "click the taskbar button of the
    /// foreground window to minimise it" check looks at that style bit, so the click only
    /// ever brought a hidden window forward (via Local\Lyricard-show) and never put the
    /// visible one away. Adding the bit back and intercepting SC_MINIMIZE fixes both halves.
    /// </summary>
    public partial class MainWindow
    {
        const int GWL_STYLE = -16;
        const int WS_MINIMIZEBOX = 0x00020000;
        const int WM_SYSCOMMAND = 0x0112;
        const int SC_MINIMIZE = 0xF020;

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        /// <summary>Wraps the page tree so the whole panel can be scaled as one piece.</summary>
        Grid _shell;
        ScaleTransform _pop;
        HwndSourceHook _wndHook;
        bool _minimizing;

        /// <summary>Builds the persistent shell: page content lives inside it, so RebuildAll()
        /// only swaps the child and the transform survives every rebuild.</summary>
        void InstallShell()
        {
            _pop = new ScaleTransform(1.0, 1.0);
            _shell = new Grid();
            _shell.RenderTransform = _pop;
            _shell.RenderTransformOrigin = new Point(0.5, 0.5);
            RebuildAll();
            Content = _shell;
        }

        /// <summary>Replaces the page inside the shell (called by RebuildAll).</summary>
        void SwapShellChild()
        {
            UIElement ui = BuildUi();
            if (_shell == null) { Content = ui; return; }
            _shell.Children.Clear();
            _shell.Children.Add(ui);
        }

        void HookWindow()
        {
            var src = PresentationSource.FromVisual(this) as HwndSource;
            if (src == null) return;
            // Explorer only treats the button as "minimise me" when the window admits to
            // being minimisable; WindowStyle=None drops the bit.
            int style = GetWindowLong(src.Handle, GWL_STYLE);
            SetWindowLong(src.Handle, GWL_STYLE, style | WS_MINIMIZEBOX);
            _wndHook = WndProc;
            src.AddHook(_wndHook);
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SYSCOMMAND && ((int)wParam & 0xFFF0) == SC_MINIMIZE)
            {
                // Take the command away from the default proc so we can fade out first;
                // telling it "handled" is what stops the instant snap.
                MinimizeAnimated();
                handled = true;
            }
            return IntPtr.Zero;
        }

        /// <summary>Fade + shrink, then minimise. Cheap on a layered window (no relayout).</summary>
        internal void MinimizeAnimated()
        {
            if (_minimizing) return;
            _minimizing = true;

            var dur = TimeSpan.FromMilliseconds(110);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

            var fade = new DoubleAnimation(1.0, 0.0, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };
            fade.Completed += delegate
            {
                WindowState = WindowState.Minimized;
                // Reset while it is off screen: the restore animation must not start from
                // the faded state, otherwise the window stays invisible.
                BeginAnimation(OpacityProperty, null);
                Opacity = 1.0;
                _pop.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _pop.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _pop.ScaleX = 1.0;
                _pop.ScaleY = 1.0;
                _minimizing = false;
            };
            BeginAnimation(OpacityProperty, fade);
            _pop.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.965, dur) { EasingFunction = ease });
            _pop.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.965, dur) { EasingFunction = ease });
        }

        /// <summary>Called by the state change handler when a minimised window comes back.</summary>
        void PlayPopIn()
        {
            // Explicit From values: an animation without From starts at the *current* value,
            // so the second restore would be 1.0 -> 1.0 and look like nothing happened.
            var dur = TimeSpan.FromMilliseconds(170);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            _pop.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1.0, dur) { EasingFunction = ease });
            _pop.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1.0, dur) { EasingFunction = ease });
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Normal && IsVisible) PlayPopIn();
        }
    }
}
