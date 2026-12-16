using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>
/// Stage C - dot-matrix: the value rendered as glowing dots on a 5x7 matrix,
/// VFD/LED-sign style, with a normal-font unit beside it. Unsupported glyphs
/// render as blank cells (honest, never a guess). Dot size auto-fits the
/// available width. Values arrive pre-scaled by the view-model.
/// </summary>
public sealed class DotMatrix : FrameworkElement
{
    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(DotMatrix),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitTextProperty = DependencyProperty.Register(
        nameof(UnitText), typeof(string), typeof(DotMatrix),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelTextProperty = DependencyProperty.Register(
        nameof(LabelText), typeof(string), typeof(DotMatrix),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DotBrushProperty = DependencyProperty.Register(
        nameof(DotBrush), typeof(Brush), typeof(DotMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FaintBrushProperty = DependencyProperty.Register(
        nameof(FaintBrush), typeof(Brush), typeof(DotMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(DotMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(DotMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string UnitText { get => (string)GetValue(UnitTextProperty); set => SetValue(UnitTextProperty, value); }
    public string LabelText { get => (string)GetValue(LabelTextProperty); set => SetValue(LabelTextProperty, value); }
    public Brush? DotBrush { get => (Brush?)GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }
    public Brush? FaintBrush { get => (Brush?)GetValue(FaintBrushProperty); set => SetValue(FaintBrushProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    private static readonly Brush FallbackDot = Frozen(Color.FromRgb(255, 59, 48));
    private static readonly Brush FallbackFaint = Frozen(Color.FromArgb(30, 130, 136, 146));
    private static readonly Brush FallbackText = Frozen(Color.FromRgb(214, 218, 224));
    private static readonly Brush FallbackLabel = Frozen(Color.FromRgb(126, 131, 140));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    // Classic 5x7 matrix font: one 5-char row string per line, MSB = leftmost dot.
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['0'] = new[] { "01110","10001","10011","10101","11001","10001","01110" },
        ['1'] = new[] { "00100","01100","00100","00100","00100","00100","01110" },
        ['2'] = new[] { "01110","10001","00001","00110","01000","10000","11111" },
        ['3'] = new[] { "11111","00010","00100","00010","00001","10001","01110" },
        ['4'] = new[] { "00010","00110","01010","10010","11111","00010","00010" },
        ['5'] = new[] { "11111","10000","11110","00001","00001","10001","01110" },
        ['6'] = new[] { "01110","10000","10000","11110","10001","10001","01110" },
        ['7'] = new[] { "11111","00001","00010","00100","01000","01000","01000" },
        ['8'] = new[] { "01110","10001","10001","01110","10001","10001","01110" },
        ['9'] = new[] { "01110","10001","10001","01111","00001","00010","01100" },
        ['A'] = new[] { "01110","10001","10001","11111","10001","10001","10001" },
        ['B'] = new[] { "11110","10001","10001","11110","10001","10001","11110" },
        ['C'] = new[] { "01110","10001","10000","10000","10000","10001","01110" },
        ['D'] = new[] { "11100","10010","10001","10001","10001","10010","11100" },
        ['E'] = new[] { "11111","10000","10000","11110","10000","10000","11111" },
        ['F'] = new[] { "11111","10000","10000","11110","10000","10000","10000" },
        ['G'] = new[] { "01110","10001","10000","10111","10001","10001","01111" },
        ['H'] = new[] { "10001","10001","10001","11111","10001","10001","10001" },
        ['I'] = new[] { "01110","00100","00100","00100","00100","00100","01110" },
        ['J'] = new[] { "00111","00010","00010","00010","00010","10010","01100" },
        ['K'] = new[] { "10001","10010","10100","11000","10100","10010","10001" },
        ['L'] = new[] { "10000","10000","10000","10000","10000","10000","11111" },
        ['M'] = new[] { "10001","11011","10101","10101","10001","10001","10001" },
        ['N'] = new[] { "10001","11001","10101","10011","10001","10001","10001" },
        ['O'] = new[] { "01110","10001","10001","10001","10001","10001","01110" },
        ['P'] = new[] { "11110","10001","10001","11110","10000","10000","10000" },
        ['Q'] = new[] { "01110","10001","10001","10001","10101","10010","01101" },
        ['R'] = new[] { "11110","10001","10001","11110","10100","10010","10001" },
        ['S'] = new[] { "01111","10000","10000","01110","00001","00001","11110" },
        ['T'] = new[] { "11111","00100","00100","00100","00100","00100","00100" },
        ['U'] = new[] { "10001","10001","10001","10001","10001","10001","01110" },
        ['V'] = new[] { "10001","10001","10001","10001","10001","01010","00100" },
        ['W'] = new[] { "10001","10001","10001","10101","10101","11011","10001" },
        ['X'] = new[] { "10001","10001","01010","00100","01010","10001","10001" },
        ['Y'] = new[] { "10001","10001","01010","00100","00100","00100","00100" },
        ['Z'] = new[] { "11111","00001","00010","00100","01000","10000","11111" },
        ['%'] = new[] { "11001","11010","00010","00100","01000","01011","10011" },
        ['.'] = new[] { "00000","00000","00000","00000","00000","01100","01100" },
        ['-'] = new[] { "00000","00000","00000","11111","00000","00000","00000" },
        [':'] = new[] { "00000","01100","01100","00000","01100","01100","00000" },
        ['/'] = new[] { "00001","00010","00010","00100","01000","01000","10000" },
        ['+'] = new[] { "00000","00100","00100","11111","00100","00100","00000" },
        [' '] = new[] { "00000","00000","00000","00000","00000","00000","00000" },
    };

    // Width-driven renderer: Auto-column slots (MEM/CPU style areas) pass an infinite
    // available width; without this the default zero desired width collapses the column
    // to nothing and the card renders blank for this style.
    protected override Size MeasureOverride(Size availableSize)
        => new Size(double.IsInfinity(availableSize.Width) ? 240.0 : availableSize.Width, 0);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 8 || h <= 8) return;
        string vt = ValueText ?? "";
        if (vt.Length == 0) return;

        var dot = DotBrush ?? FallbackDot;
        var faint = FaintBrush ?? FallbackFaint;
        var text = TextBrush ?? FallbackText;
        var label = LabelBrush ?? FallbackLabel;

        double topInset = string.IsNullOrEmpty(LabelText) ? 2 : Math.Clamp(h * 0.12, 9, 16);
        double availH = h - topInset - 4;
        double availW = w - 6;

        // Unit takes a normal-font slot on the right; size it from the unit string.
        string ut = UnitText ?? "";
        double unitW = 0;
        var mono = MonoFamily();
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var culture = CultureInfo.CurrentCulture;
        if (ut.Length > 0)
        {
            double unitSize = Math.Clamp(availH * 0.34, 9, 26);
            var unitFt = new FormattedText(ut, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), unitSize, text, dip);
            unitW = unitFt.Width + 8;
        }

        // Fit the dot pitch: each glyph is 5 dots wide + 1 dot gap, 7 rows tall.
        double pitch = Math.Min((availW - unitW) / (vt.Length * 6.0 - 1.0), availH / 7.6);
        pitch = Math.Max(1.2, pitch);
        double dotR = pitch * 0.34;
        double gridW = vt.Length * 6.0 * pitch - pitch;
        double gridH = 7.0 * pitch;
        double ox = (w - unitW - gridW) / 2.0 + (unitW > 0 ? 0 : 0);
        double oy = topInset + (availH - gridH) / 2.0;
        if (ox < 3) ox = 3;

        // Glow halo pass for lit dots (only when the dot brush is a solid color).
        Brush? halo = null;
        if (dot is SolidColorBrush sc) halo = new SolidColorBrush(sc.Color) { Opacity = 0.18 };

        for (int ci = 0; ci < vt.Length; ci++)
        {
            char c = char.ToUpperInvariant(vt[ci]);
            if (!Glyphs.TryGetValue(c, out var rows)) continue; // unsupported glyph: blank cell, honestly
            double gx = ox + ci * 6.0 * pitch;
            for (int ry = 0; ry < 7; ry++)
            {
                string row = rows[ry];
                for (int rx = 0; rx < 5; rx++)
                {
                    bool lit = row[rx] == '1';
                    double cx = gx + rx * pitch + pitch / 2;
                    double cy = oy + ry * pitch + pitch / 2;
                    if (lit)
                    {
                        if (halo is not null) dc.DrawEllipse(halo, null, new Point(cx, cy), dotR * 1.7, dotR * 1.7);
                        dc.DrawEllipse(dot, null, new Point(cx, cy), dotR, dotR);
                    }
                    else
                    {
                        dc.DrawEllipse(faint, null, new Point(cx, cy), dotR * 0.42, dotR * 0.42);
                    }
                }
            }
        }

        // Unit beside the matrix, bottom-aligned with it.
        if (ut.Length > 0)
        {
            double unitSize = Math.Clamp(availH * 0.34, 9, 26);
            var unitFt = new FormattedText(ut, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), unitSize, text, dip);
            dc.DrawText(unitFt, new Point(ox + gridW + 8, oy + gridH - unitFt.Height + unitFt.Height * 0.18));
        }

        // Label kicker on top.
        if (!string.IsNullOrEmpty(LabelText))
        {
            double size = Math.Clamp(h * 0.11, 7.5, 11);
            var ft = new FormattedText(LabelText, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, label, dip);
            dc.DrawText(ft, new Point((w - ft.Width) / 2, 2));
        }
    }

    private FontFamily MonoFamily()
    {
        try
        {
            if (FindResource("MonoFont") is FontFamily f) return f;
        }
        catch (ResourceReferenceKeyNotFoundException) { }
        return new FontFamily("Consolas, Segoe UI");
    }
}