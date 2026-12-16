using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Rackster.App.Controls;

namespace Rackster.App.Services
{
    /// <summary>
    /// Owns torn-off card windows - one per card key. Tearing off reparents the
    /// card's content into a <see cref="DetachedCardWindow"/>; closing that
    /// window (or app shutdown via <see cref="RedockAll"/>) hands the content
    /// back through the caller's redock callback. Session-scoped by design:
    /// detachments are not persisted across launches, but closed cards are
    /// (SettingsStore.ClosedCards) and shutdown always re-docks so no content
    /// is ever lost with a dying window.
    /// </summary>
    public static class CardDock
    {
        private sealed class Entry
        {
            public required DetachedCardWindow Window { get; init; }
            public required Action Redock { get; init; }
            public required FrameworkElement Content { get; init; }
        }

        private static readonly Dictionary<string, Entry> _open = new();

        public static bool IsDetached(string key) => _open.ContainsKey(key);

        public static void Activate(string key)
        {
            if (_open.TryGetValue(key, out Entry? e))
            {
                if (e.Window.WindowState == WindowState.Minimized) e.Window.WindowState = WindowState.Normal;
                e.Window.Activate();
            }
        }

        /// <summary>Reparent <paramref name="content"/> into its own window.
        /// The caller must have already detached the content from its source
        /// slot; <paramref name="redock"/> is invoked when the window closes.</summary>
        public static void Detach(string key, string title, FrameworkElement content,
                                  double cardW, double cardH, Action redock)
        {
            if (_open.ContainsKey(key)) { Activate(key); return; }

            var win = new DetachedCardWindow(title, content, cardW, cardH, () => CloseAndRedock(key));

            // Open just below-right of the main window so it visibly appears.
            // NO Owner (the user, 2026-12-16): owned windows are minimized by the OS
            // whenever their owner minimizes, which killed the whole point of
            // tearing a card off to a second screen. Unowned, a detached card is
            // an independent window - it survives the main window's minimize,
            // keeps sampling, and gets its own taskbar button (ShowInTaskbar =
            // true, as the window itself always intended). App shutdown still
            // re-docks every card via CardDock.RedockAll on MainWindow.Closing.
            if (Application.Current?.MainWindow is { } main)
            {
                double left = main.Left + 56;
                double top = main.Top + 56;
                double maxX = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - win.Width - 8;
                double maxY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - win.Height - 8;
                win.Left = Math.Min(left, Math.Max(SystemParameters.VirtualScreenLeft, maxX));
                win.Top = Math.Min(top, Math.Max(SystemParameters.VirtualScreenTop, maxY));
            }

            _open[key] = new Entry { Window = win, Redock = redock, Content = content };
            // ANY close path (Alt+F4, taskbar Close, WM_CLOSE) must retire the
            // entry - not just the title-bar buttons - or IsDetached() keeps
            // lying and re-tearing silently activates a dead window (audit
            // 2026-12-16). CloseAndRedock is idempotent: the entry is already
            // gone when a button-initiated Close() re-enters here.
            win.Closed += (_, _) => CloseAndRedock(key);
            win.Show();
        }

        /// <summary>The content currently held in a detached window - lets a
        /// re-hosted page re-attach its cards after the dock outlived the view
        /// (the re-dock target must be a live element, never a dead one).</summary>
        public static bool TryGetContent(string key, out FrameworkElement? content)
        {
            if (_open.TryGetValue(key, out Entry? e)) { content = e.Content; return true; }
            content = null;
            return false;
        }

        /// <summary>Close a window and drop its entry WITHOUT running the redock
        /// callback - used when a re-hosted page adopts the content itself (the
        /// stored callback points at the dead view's cards).</summary>
        public static void Forget(string key)
        {
            if (_open.TryGetValue(key, out Entry? e))
            {
                _open.Remove(key);
                try { e.Window.Close(); } catch { }
            }
        }

        /// <summary>Synchronously detach an element from its current Panel host -
        /// required before re-attaching it anywhere (WPF throws "Must disconnect
        /// specified child from current parent Visual" otherwise).</summary>
        public static void ReleaseFromHost(FrameworkElement element)
        {
            if (element.Parent is Panel p) p.Children.Remove(element);
        }

        private static void CloseAndRedock(string key)
        {
            if (!_open.TryGetValue(key, out Entry? e)) return;
            _open.Remove(key);
            // A throwing redock must not orphan the window with the entry gone
            // (RedockAll already guards its call the same way) - and the window
            // must close even if the callback blew up, or its content dies with
            // it. Close() is idempotent, so the title-bar path double-closing
            // is harmless.
            try { e.Redock(); } catch { }
            try { e.Window.Close(); } catch { }
        }

        /// <summary>App shutdown: hand every detached card's content back to its
        /// canvas slot before the windows die, so nothing is lost.</summary>
        public static void RedockAll()
        {
            foreach (string key in new List<string>(_open.Keys))
            {
                if (!_open.TryGetValue(key, out Entry? e)) continue;
                _open.Remove(key);
                try { e.Redock(); } catch { /* shutdown must not throw */ }
                try { e.Window.Close(); } catch { }
            }
        }
    }
}
