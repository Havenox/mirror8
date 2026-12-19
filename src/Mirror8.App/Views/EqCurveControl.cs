using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Mirror8.App.ViewModels;
using Mirror8.Core.Dsp;
using Mirror8.Core.Models;

namespace Mirror8.App.Views;

/// <summary>
/// Controle vetorial leve que desenha grade dB / log-frequência, curva de resposta do EQ 6 bandas
/// (#1ED760), preenchimento translúcido e marcadores das bandas em tempo real via DrawingContext.
/// </summary>
internal sealed class EqCurveControl : FrameworkElement
{
    private const double MinFreq = 20.0;
    private const double MaxFreq = 20000.0;
    private const double DbRange = 12.0;
    private const int CurveSamples = 96;

    private static readonly double LogMinFreq = Math.Log10(MinFreq);
    private static readonly double LogMaxFreq = Math.Log10(MaxFreq);
    private static readonly double[] GridFreqs = [60, 230, 1000, 3600, 8000, 14000];

    private static readonly Pen GridPen = CreateFrozenPen(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), 1.0, dashed: true);
    private static readonly Pen ZeroLinePen = CreateFrozenPen(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF), 1.0, dashed: false);
    private static readonly Pen CurveActivePen = CreateFrozenPen(Color.FromArgb(0xFF, 0x1E, 0xD7, 0x60), 2.0, dashed: false);
    private static readonly Pen CurveInactivePen = CreateFrozenPen(Color.FromArgb(0x70, 0xB3, 0xB3, 0xB3), 1.6, dashed: false);
    private static readonly Brush NodeActiveBrush = CreateFrozenBrush(Color.FromArgb(0xFF, 0x1E, 0xD7, 0x60));
    private static readonly Brush NodeInactiveBrush = CreateFrozenBrush(Color.FromArgb(0x88, 0xB3, 0xB3, 0xB3));
    private static readonly Brush NodeRingBrush = CreateFrozenBrush(Color.FromArgb(0xFF, 0x0D, 0x0D, 0x0D));
    private static readonly Brush LabelBrush = CreateFrozenBrush(Color.FromArgb(0x99, 0xB3, 0xB3, 0xB3));
    private static readonly Typeface MonoTypeface = new(new FontFamily("JetBrains Mono, Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly LinearGradientBrush ActiveFillBrush = CreateFillBrush(isActive: true);
    private static readonly LinearGradientBrush InactiveFillBrush = CreateFillBrush(isActive: false);

    public static readonly DependencyProperty BandsProperty =
        DependencyProperty.Register(
            nameof(Bands),
            typeof(IReadOnlyList<EqBandViewModel>),
            typeof(EqCurveControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CurveVersionProperty =
        DependencyProperty.Register(
            nameof(CurveVersion),
            typeof(int),
            typeof(EqCurveControl),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SampleRateProperty =
        DependencyProperty.Register(
            nameof(SampleRate),
            typeof(int),
            typeof(EqCurveControl),
            new FrameworkPropertyMetadata(48000, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsEqEnabledProperty =
        DependencyProperty.Register(
            nameof(IsEqEnabled),
            typeof(bool),
            typeof(EqCurveControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<EqBandViewModel>? Bands
    {
        get => (IReadOnlyList<EqBandViewModel>?)GetValue(BandsProperty);
        set => SetValue(BandsProperty, value);
    }

    public int CurveVersion
    {
        get => (int)GetValue(CurveVersionProperty);
        set => SetValue(CurveVersionProperty, value);
    }

    public int SampleRate
    {
        get => (int)GetValue(SampleRateProperty);
        set => SetValue(SampleRateProperty, value);
    }

    public bool IsEqEnabled
    {
        get => (bool)GetValue(IsEqEnabledProperty);
        set => SetValue(IsEqEnabledProperty, value);
    }

    private const double LeftInset = 28;
    private const double TopInset = 10;
    private double PlotWidth => ActualWidth - LeftInset - 8;
    private double PlotHeight => ActualHeight - 2 * TopInset;

    private EqBandViewModel? _draggedBand;
    private Vector _grabOffset;

    public EqCurveControl()
    {
        Focusable = true;
        DataContextChanged += (_, _) => EndDrag();
        IsVisibleChanged += (_, _) => EndDrag();
    }

    private Point NodePosition(EqBandViewModel band) => new(
        FreqToX(band.FrequencyHz, LeftInset, PlotWidth),
        DbToY(band.GainDb, TopInset, PlotHeight));

    private EqBandViewModel? FindNode(Point pointer)
    {
        if (Bands is null || PlotWidth <= 0 || PlotHeight <= 0)
        {
            return null;
        }

        EqBandViewModel? nearest = null;
        double bestDistance = 10 * 10;
        foreach (EqBandViewModel band in Bands)
        {
            double distance = (pointer - NodePosition(band)).LengthSquared;
            if (distance <= bestDistance)
            {
                nearest = band;
                bestDistance = distance;
            }
        }

        return nearest;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point pointer = e.GetPosition(this);
        if (FindNode(pointer) is not { } band)
        {
            return;
        }

        Focus();
        if (CaptureMouse())
        {
            _draggedBand = band;
            _grabOffset = pointer - NodePosition(band);
            Cursor = Cursors.SizeAll;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point pointer = e.GetPosition(this);
        if (_draggedBand is null)
        {
            Cursor = FindNode(pointer) is null ? null : Cursors.Hand;
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }

        DragTo(pointer - _grabOffset);
        e.Handled = true;
    }

    private void DragTo(Point position)
    {
        if (_draggedBand is not { } band || Bands is null || PlotWidth <= 0 || PlotHeight <= 0)
        {
            return;
        }

        // Mantém os pontos selecionáveis mesmo com ganhos iguais e frequências próximas.
        double x = position.X;
        Point current = NodePosition(band);
        if (band.Index > 0)
        {
            double left = NodePosition(Bands[band.Index - 1]).X + 9;
            x = Math.Max(x, Math.Min(current.X, left));
        }

        if (band.Index + 1 < Bands.Count)
        {
            double right = NodePosition(Bands[band.Index + 1]).X - 9;
            x = Math.Min(x, Math.Max(current.X, right));
        }

        double ratio = Math.Clamp((x - LeftInset) / PlotWidth, 0, 1);
        double frequency = Math.Pow(10, LogMinFreq + ratio * (LogMaxFreq - LogMinFreq));
        double gain = DbRange * (1 - 2 * (position.Y - TopInset) / PlotHeight);
        band.MoveTo(
            Math.Abs(current.X - x) < 0.001 ? band.FrequencyHz : (float)Math.Round(frequency),
            Math.Abs(current.Y - position.Y) < 0.001 ? band.GainDb : (float)Math.Round(gain, 1));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_draggedBand is not null)
        {
            DragTo(e.GetPosition(this) - _grabOffset);
            EndDrag();
            e.Handled = true;
        }
    }

    private void EndDrag()
    {
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _draggedBand = null;
        Cursor = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (PlotWidth <= 0 || PlotHeight <= 0 || Bands is null)
        {
            return;
        }

        double padLeft = LeftInset;
        double padTop = TopInset;
        double plotWidth = PlotWidth;
        double plotHeight = PlotHeight;
        double centerY = padTop + (plotHeight * 0.5);

        // Grade horizontal (+12 / 0 / -12 dB)
        double topY = padTop;
        double bottomY = padTop + plotHeight;
        dc.DrawLine(GridPen, new Point(padLeft, topY), new Point(padLeft + plotWidth, topY));
        dc.DrawLine(ZeroLinePen, new Point(padLeft, centerY), new Point(padLeft + plotWidth, centerY));
        dc.DrawLine(GridPen, new Point(padLeft, bottomY), new Point(padLeft + plotWidth, bottomY));

        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        DrawAxisLabel(dc, "+12", 2, topY - 6, pixelsPerDip);
        DrawAxisLabel(dc, "0", 12, centerY - 6, pixelsPerDip);
        DrawAxisLabel(dc, "-12", 2, bottomY - 6, pixelsPerDip);

        // Grade vertical log-frequência
        foreach (double freq in GridFreqs)
        {
            double x = FreqToX(freq, padLeft, plotWidth);
            dc.DrawLine(GridPen, new Point(x, topY), new Point(x, bottomY));
        }

        EqBandConfig[] bands = Bands.Select(band => band.ToConfig()).ToArray();
        int sampleRate = SampleRate > 0 ? SampleRate : 48000;
        bool active = IsEqEnabled;

        Point[] points = new Point[CurveSamples];
        for (int i = 0; i < CurveSamples; i++)
        {
            double t = (double)i / (CurveSamples - 1);
            double logF = LogMinFreq + (t * (LogMaxFreq - LogMinFreq));
            double freq = Math.Pow(10.0, logF);
            double db = SixBandEqualizer.EvaluateTotalDb(sampleRate, bands, freq);
            db = Math.Clamp(db, -DbRange, DbRange);

            double x = padLeft + (t * plotWidth);
            double y = DbToY(db, padTop, plotHeight);
            points[i] = new Point(x, y);
        }

        // Preenchimento translúcido até a linha 0 dB
        StreamGeometry fillGeo = new();
        using (StreamGeometryContext ctx = fillGeo.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, centerY), isFilled: true, isClosed: true);
            for (int i = 0; i < points.Length; i++)
            {
                ctx.LineTo(points[i], isStroked: false, isSmoothJoin: true);
            }

            ctx.LineTo(new Point(points[^1].X, centerY), isStroked: false, isSmoothJoin: false);
        }

        fillGeo.Freeze();
        dc.DrawGeometry(active ? ActiveFillBrush : InactiveFillBrush, null, fillGeo);

        // Curva principal
        StreamGeometry lineGeo = new();
        using (StreamGeometryContext ctx = lineGeo.Open())
        {
            ctx.BeginFigure(points[0], isFilled: false, isClosed: false);
            for (int i = 1; i < points.Length; i++)
            {
                ctx.LineTo(points[i], isStroked: true, isSmoothJoin: true);
            }
        }

        lineGeo.Freeze();
        dc.DrawGeometry(null, active ? CurveActivePen : CurveInactivePen, lineGeo);

        // Marcadores das 6 bandas
        Brush nodeFill = active ? NodeActiveBrush : NodeInactiveBrush;
        foreach (EqBandViewModel band in Bands)
        {
            Point center = NodePosition(band);
            double radius = band == _draggedBand ? 5 : 3.5;
            dc.DrawEllipse(NodeRingBrush, null, center, radius + 1, radius + 1);
            dc.DrawEllipse(nodeFill, null, center, radius, radius);
        }
    }

    private static double FreqToX(double freqHz, double padLeft, double plotWidth)
    {
        double clamped = Math.Clamp(freqHz, MinFreq, MaxFreq);
        double t = (Math.Log10(clamped) - LogMinFreq) / (LogMaxFreq - LogMinFreq);
        return padLeft + (t * plotWidth);
    }

    private static double DbToY(double db, double padTop, double plotHeight)
    {
        double norm = 0.5 - (db / (2.0 * DbRange));
        return padTop + (Math.Clamp(norm, 0.0, 1.0) * plotHeight);
    }

    private static void DrawAxisLabel(DrawingContext dc, string text, double x, double y, double pixelsPerDip)
    {
        FormattedText ft = new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            MonoTypeface,
            8.5,
            LabelBrush,
            pixelsPerDip);
        dc.DrawText(ft, new Point(x, y));
    }

    private static Pen CreateFrozenPen(Color color, double thickness, bool dashed)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        Pen pen = new(brush, thickness);
        if (dashed)
        {
            pen.DashStyle = new DashStyle([2, 3], 0);
        }

        pen.Freeze();
        return pen;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateFillBrush(bool isActive)
    {
        Color top = isActive ? Color.FromArgb(0x45, 0x1E, 0xD7, 0x60) : Color.FromArgb(0x22, 0xB3, 0xB3, 0xB3);
        Color bottom = isActive ? Color.FromArgb(0x04, 0x1E, 0xD7, 0x60) : Color.FromArgb(0x02, 0xB3, 0xB3, 0xB3);
        LinearGradientBrush brush = new(top, bottom, new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }
}
