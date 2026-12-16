using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Rackster.App.ViewModels;

namespace Rackster.App.Controls;

/// <summary>
/// Compact header control that lets the user pick a card's visualization style live, without
/// losing its data stream or size. <see cref="Styles"/> lists the variants offered for that
/// card; <see cref="Current"/> is two-way (BindsTwoWayByDefault) — the ViewModel persists the
/// selection per card id. The popover closes on selection or outside click (StaysOpen=False).
/// </summary>
public partial class VizStyleSwitcher : UserControl
{
    public static readonly DependencyProperty StylesProperty =
        DependencyProperty.Register(nameof(Styles), typeof(IReadOnlyList<VizStyleOption>), typeof(VizStyleSwitcher),
            new PropertyMetadata(null, OnStylesOrCurrentChanged));

    public static readonly DependencyProperty CurrentProperty =
        DependencyProperty.Register(nameof(Current), typeof(string), typeof(VizStyleSwitcher),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnStylesOrCurrentChanged));

    public VizStyleSwitcher()
    {
        InitializeComponent();
    }

    /// <summary>The styles offered for this card (id + label). Null/empty hides the menu entries.</summary>
    public IReadOnlyList<VizStyleOption>? Styles
    {
        get => (IReadOnlyList<VizStyleOption>?)GetValue(StylesProperty);
        set => SetValue(StylesProperty, value);
    }

    /// <summary>The active style id. Two-way: choosing an entry writes back to the ViewModel.</summary>
    public string? Current
    {
        get => (string?)GetValue(CurrentProperty);
        set => SetValue(CurrentProperty, value);
    }

    private static void OnStylesOrCurrentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((VizStyleSwitcher)d).RebuildList();

    private void PartButton_Click(object sender, RoutedEventArgs e)
        => PartPopup.IsOpen = !PartPopup.IsOpen;

    /// <summary>
    /// Rebuilds the popover list. The lists are tiny (<= 6 entries) and the menu is transient,
    /// so a plain rebuild on change is cheaper and simpler than templated selection plumbing.
    /// Colours/fonts go through SetResourceReference so the menu follows live theme changes.
    /// </summary>
    private void RebuildList()
    {
        PartList.Children.Clear();
        if (Styles is null) return;

        foreach (VizStyleOption style in Styles)
        {
            bool isCurrent = style.Id == Current;

            var label = new TextBlock
            {
                Text = (isCurrent ? "✓  " : "     ") + style.Label,
                FontSize = 10,
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, isCurrent ? "AccentBrush" : "TextBrush");
            label.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");

            var item = new Button
            {
                Content = label,
                Cursor = Cursors.Hand,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 1, 0, 1),
                ToolTip = style.Id,
            };

            string id = style.Id;
            item.Click += (_, _) =>
            {
                Current = id;
                PartPopup.IsOpen = false;
            };

            PartList.Children.Add(item);
        }
    }
}