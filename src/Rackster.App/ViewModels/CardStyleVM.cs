using System.Collections.Generic;
using System.Linq;
using Rackster.App.Services;

namespace Rackster.App.ViewModels;

/// <summary>One selectable visualization style for a dashboard card.</summary>
public sealed class VizStyleOption
{
    /// <summary>Stable persisted id (e.g. "ring-donut"). Never renamed once shipped.</summary>
    public required string Id { get; init; }

    /// <summary>Human label shown in the switcher popover.</summary>
    public required string Label { get; init; }
}

/// <summary>
/// Per-card visualization-style state: the styles offered for the card, the current
/// selection, and its persistence. The selection is stored per card id in settings.json
/// so arrangements save and restore with the layout; RESET LAYOUT restores each card's
/// default style (storage is cleared first, so nothing is re-persisted here).
/// </summary>
public sealed class CardStyleVM : ObservableObject
{
    public string CardId { get; }
    public IReadOnlyList<VizStyleOption> Styles { get; }
    public string DefaultStyleId { get; }

    private string _current;

    public CardStyleVM(string cardId, IReadOnlyList<VizStyleOption> styles, string defaultStyleId)
    {
        CardId = cardId;
        Styles = styles;
        DefaultStyleId = defaultStyleId;
        string? saved = OverviewLayoutStore.GetVizStyle(cardId);
        _current = styles.Any(s => s.Id == saved) ? saved! : defaultStyleId;
    }

    /// <summary>The active style id. Setting it persists immediately (live re-render via bindings).</summary>
    public string Current
    {
        get => _current;
        set
        {
            // A cleared picker or an obsolete style ID must not blank the card.
            if (!Styles.Any(style => style.Id == value) || !SetProperty(ref _current, value)) return;
            OverviewLayoutStore.SaveVizStyle(CardId, value);
        }
    }

    /// <summary>Restore the default style WITHOUT persisting — RESET LAYOUT already cleared storage.</summary>
    public void ResetToDefault()
    {
        if (_current == DefaultStyleId) return;
        _current = DefaultStyleId;
        Raise(nameof(Current));
    }
}