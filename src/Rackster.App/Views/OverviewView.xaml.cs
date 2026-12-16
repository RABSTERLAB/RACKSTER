using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using Rackster.App.Controls;
using Rackster.App.Services;
using Rackster.App.ViewModels;

namespace Rackster.App.Views;

public partial class OverviewView : UserControl
{
    private readonly Dictionary<string, LayoutCard> _cards = new();
    private bool _applying;
    private Window? _hookedWnd;
    private SizeChangedEventHandler? _wndSizeChanged;
    private EventHandler? _wndLocationChanged;
    private bool _healPending;

    public OverviewView()
    {
        InitializeComponent();

        LayoutCard[] cards = { CardMem, CardCpu, CardNet, CardMatrix, CardThermal, CardGpu, CardDram };
        foreach (LayoutCard card in cards)
        {
            // Explicit automation id so each card is locatable in the UIA tree
            // (the peer itself is created by LayoutCard.OnCreateAutomationPeer).
            System.Windows.Automation.AutomationProperties.SetAutomationId(card, card.Name);
            _cards[card.CardId] = card;
            card.LayoutChanged += Card_LayoutChanged;
        }

        _wndSizeChanged = (_, _) => ScheduleSelfHeal();
        _wndLocationChanged = (_, _) => ScheduleSelfHeal();
        Loaded += (_, _) =>
        {
            // Re-attach content the dock is still holding for this view's cards:
            // the page can be re-hosted while a card is detached, and re-docking
            // into a dead element would lose the card for good.
            foreach (KeyValuePair<string, LayoutCard> entry in _cards)
                if (entry.Value.Content is null
                    && CardDock.TryGetContent(entry.Key, out FrameworkElement? docked)
                    && docked is not null)
                {
                    if (docked.Parent is Panel p) p.Children.Remove(docked);
                    entry.Value.Content = docked;
                    entry.Value.Visibility = Visibility.Visible;
                    // The stored redock callback points at the dead view's
                    // cards - drop the entry instead of running it.
                    CardDock.Forget(entry.Key);
                }
            ApplyLayout();
            ApplyClosedCards();
            // Hook the window only once actually hosted - Window.GetWindow is
            // null during the constructor, before the view joins the tree.
            if (_hookedWnd is null && Window.GetWindow(this) is { } hookWnd)
            {
                _hookedWnd = hookWnd;
                _hookedWnd.SizeChanged += _wndSizeChanged;
                // LocationChanged too: a monitor move can reposition the window
                // WITHOUT resizing it (and the fit-to-monitor pass is not
                // reliable on multi-display desks) - position-only moves never
                // fire SizeChanged, which is exactly when the stale layout
                // spills. Coalesced via _healPending.
                _hookedWnd.LocationChanged += _wndLocationChanged;
            }
            // (Re)subscribe the store commands on EVERY host: the page is
            // re-hosted when navigated away and back, and constructor-only
            // subscription left RESET LAYOUT / style reset / CARDS menu dead
            // after the first re-host (audit 2026-12-16). -= first keeps it
            // idempotent if Loaded ever fires twice.
            OverviewLayoutStore.ReloadRequested -= OnLayoutReloadRequested;
            OverviewLayoutStore.StylesResetRequested -= OnStylesResetRequested;
            OverviewLayoutStore.CardVisibilityRequested -= OnCardVisibilityRequested;
            OverviewLayoutStore.ReloadRequested += OnLayoutReloadRequested;
            OverviewLayoutStore.StylesResetRequested += OnStylesResetRequested;
            OverviewLayoutStore.CardVisibilityRequested += OnCardVisibilityRequested;
        };

        // Self-heal for monitor moves: the fit-to-monitor timer resizes the
        // window (often mid-drag), and the viewbox measure chain can lag a
        // programmatic resize - leaving the cards resolved against a stale
        // canvas width while the window is already a different size (the
        // "content spilling out of the cards" report). On every window size
        // change, force a synchronous layout pass and re-resolve if the canvas
        // drifted from the width the arrangement was last built for.

        // Reproportion the arrangement when the window (and thus the canvas width)
        // changes — cards remap with the available width, heights stay in design units.
        CardsCanvas.SizeChanged += (_, _) =>
        {
            if (!_applying) ApplyLayout();
        };

        // A preset applied (or layout reset) from the settings popup rewrites the stored
        // arrangement externally — re-apply it live while this page is showing. Unsubscribing
        // on Unloaded keeps the static event from leaking dead view instances.
        OverviewLayoutStore.ReloadRequested += OnLayoutReloadRequested;
        OverviewLayoutStore.StylesResetRequested += OnStylesResetRequested;
        OverviewLayoutStore.CardVisibilityRequested += OnCardVisibilityRequested;
        Unloaded += (_, _) =>
        {
            OverviewLayoutStore.ReloadRequested -= OnLayoutReloadRequested;
            OverviewLayoutStore.StylesResetRequested -= OnStylesResetRequested;
            OverviewLayoutStore.CardVisibilityRequested -= OnCardVisibilityRequested;
            if (_hookedWnd is not null)
            {
                if (_wndSizeChanged is not null) _hookedWnd.SizeChanged -= _wndSizeChanged;
                if (_wndLocationChanged is not null) _hookedWnd.LocationChanged -= _wndLocationChanged;
                _hookedWnd = null;
            }
        };
    }

    private void ScheduleSelfHeal()
    {
        // Coalesce: a window drag fires LocationChanged continuously - one
        // pending self-heal is enough, and it runs after the move settles.
        if (_healPending) return;
        _healPending = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _healPending = false;
            SelfHeal();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void SelfHeal()
    {
        if (!IsLoaded) return;
        // Force the pending layout pass so the canvas width is current, then
        // re-resolve the arrangement. Unconditional on purpose: ApplyLayout is
        // idempotent when the canvas is current (same rects back) and
        // corrective when the viewbox measure chain lagged the window - the
        // drift comparison alone missed position-only moves and half-passes.
        UpdateLayout();
        ApplyLayout();
    }

    private void OnLayoutReloadRequested() => ApplyLayout();

    // The shell's header reset chip clears the stored arrangement (ReloadRequested
    // re-applies the default layout); the in-memory style selections reset here.
    private void OnStylesResetRequested()
    {
        if (DataContext is OverviewViewModel vm) vm.ResetVizStyles();
    }

    private static readonly Dictionary<string, string> CardTitles = new()
    {
        ["mem"] = "MEMORY CORE",
        ["cpu"] = "CPU CORES",
        ["net"] = "NETWORK FLOW",
        ["matrix"] = "CORE MATRIX",
        ["thermal"] = "THERMAL & COOLING",
        ["gpu"] = "GRAPHICS",
        ["dram"] = "DRAM ACTIVITY",
    };

    /// <summary>Header chrome button (↗ tear off / ✕ close). The owning card is
    /// found by walking up the visual tree from the button - the buttons live in
    /// the card content, not on the card itself.</summary>
    private void CardChrome_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        LayoutCard? card = FindAncestorCard(btn);
        if (card is null) return;
        if ((btn.Tag as string) == "close") CloseCard(card);
        else TearOffCard(card);
    }

    private static LayoutCard? FindAncestorCard(DependencyObject src)
    {
        while (src is not null)
        {
            if (src is LayoutCard lc) return lc;
            src = VisualTreeHelper.GetParent(src);
        }
        return null;
    }

    /// <summary>Reparent the card's content into its own screen window. The
    /// canvas slot stays collapsed until the window closes (redock callback),
    /// and app shutdown re-docks everything so content is never lost.</summary>
    private void TearOffCard(LayoutCard card)
    {
        if (card.Content is not FrameworkElement content) return;
        if (CardDock.IsDetached(card.CardId)) { CardDock.Activate(card.CardId); return; }

        content.DataContext = card.DataContext;   // bindings survive the reparent
        double w = card.ActualWidth, h = card.ActualHeight;   // captured BEFORE collapse
        card.Content = null;
        card.Visibility = Visibility.Collapsed;

        string title = CardTitles.TryGetValue(card.CardId, out string? t) ? t : card.CardId.ToUpperInvariant();
        // Two dispatcher frames before attaching: emptying a ContentControl only
        // SCHEDULES the visual removal - the render pass must run first, or the
        // window attach throws "Must disconnect specified child from current
        // parent Visual" (the deferred error dialog). Loaded priority runs after
        // the render pass; the second frame covers a scheduled re-render.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                CardDock.Detach(card.CardId, title, content, w, h, () =>
                {
                    CardDock.ReleaseFromHost(content);
                    card.Content = content;
                    card.Visibility = Visibility.Visible;
                });
            }));
        }));
    }

    /// <summary>✕ - hide the card and persist. The CARDS menu (header) restores
    /// it exactly where it was; the layout itself is never touched.</summary>
    private void CloseCard(LayoutCard card)
    {
        card.Visibility = Visibility.Collapsed;
        var settings = SettingsStore.Load();
        if (!settings.ClosedCards.Contains(card.CardId))
        {
            settings.ClosedCards.Add(card.CardId);
            SettingsStore.Save(settings);
        }
    }

    private void OnCardVisibilityRequested(string cardId, bool visible)
    {
        if (!_cards.TryGetValue(cardId, out LayoutCard? card)) return;
        if (CardDock.IsDetached(cardId)) return;   // the detached window governs
        card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        var settings = SettingsStore.Load();
        if (visible) settings.ClosedCards.Remove(cardId);
        else if (!settings.ClosedCards.Contains(cardId)) settings.ClosedCards.Add(cardId);
        SettingsStore.Save(settings);
    }

    /// <summary>Apply the persisted closed set at startup and page re-hosts.
    /// Detached cards are skipped - their window governs their visibility.</summary>
    private void ApplyClosedCards()
    {
        var closed = SettingsStore.Load().ClosedCards;
        foreach (KeyValuePair<string, LayoutCard> entry in _cards)
        {
            if (CardDock.IsDetached(entry.Key)) continue;
            entry.Value.Visibility = closed.Contains(entry.Key)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }

    private void ApplyLayout()
    {
        double w = CardsCanvas.ActualWidth;
        if (w <= 1) return;

        _applying = true;
        try
        {
            Dictionary<string, double[]> rects = OverviewLayoutStore.Resolve(w);
            foreach (KeyValuePair<string, LayoutCard> entry in _cards)
            {
                if (!rects.TryGetValue(entry.Key, out double[] r)) continue;
                Canvas.SetLeft(entry.Value, r[0]);
                Canvas.SetTop(entry.Value, r[1]);
                entry.Value.Width = r[2];
                entry.Value.Height = r[3];
            }
        }
        finally
        {
            _applying = false;
        }

        // Re-pin the gauge cards' scaling surfaces at their freshly laid-out size
        // (deferred until this pass settles). The wide cards (matrix/thermal/gpu/
        // dram) carry no CardSurface, so the null-conditional call skips them.
        Dispatcher.BeginInvoke(new Action(PinCardSurfaces),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void PinCardSurfaces()
    {
        foreach (LayoutCard card in _cards.Values)
        {
            switch (card.Content)
            {
                case ChamferedBorder cb: (cb.Child as CardSurface)?.RequestRePin(); break;
                case Border b: (b.Child as CardSurface)?.RequestRePin(); break;
            }
        }
    }

    private void Card_LayoutChanged(object? sender, EventArgs e)
    {
        if (_applying || sender is not LayoutCard card) return;
        double w = CardsCanvas.ActualWidth;
        if (w <= 1) return;

        double left = Canvas.GetLeft(card);
        double top = Canvas.GetTop(card);
        if (double.IsNaN(left)) left = 0;
        if (double.IsNaN(top)) top = 0;
        OverviewLayoutStore.SaveRect(card.CardId, w, left, top, card.ActualWidth, card.ActualHeight);
    }
}