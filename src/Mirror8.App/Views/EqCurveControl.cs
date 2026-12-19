using System.Globalization;
using System.Windows;
using System.Windows.Media;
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
            typeof(object),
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

    public object? Bands
    {
        get => GetValue(BandsProperty);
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

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 20 || height < 20)
        {
            return;
        }

        const double padLeft = 28.0;
        const double padRight = 8.0;
        const double padTop = 10.0;
        const double padBottom = 10.0;

        double plotWidth = width - padLeft - padRight;
        double plotHeight = height - padTop - padBottom;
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

        EqBandConfig[] bands = ExtractBands();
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
        for (int i = 0; i < bands.Length; i++)
        {
            EqBandConfig b = bands[i];
            double x = FreqToX(b.FrequencyHz, padLeft, plotWidth);
            double db = Math.Clamp(SixBandEqualizer.EvaluateTotalDb(sampleRate, bands, b.FrequencyHz), -DbRange, DbRange);
            double y = DbToY(db, padTop, plotHeight);
            Point center = new(x, y);
            dc.DrawEllipse(NodeRingBrush, null, center, 4.5, 4.5);
            dc.DrawEllipse(nodeFill, null, center, 3.0, 3.0);
        }
    }

    private EqBandConfig[] ExtractBands()
    {
        if (Bands is System.Collections.IEnumerable enumerable)
        {
            List<EqBandConfig> list = [];
            foreach (object? item in enumerable)
            {
                if (item is ViewModels.EqBandViewModel vm)
                {
                    list.Add(vm.ToConfig());
                }
                else if (item is EqBandConfig cfg)
                {
                    list.Add(cfg);
                }
            }

            if (list.Count > 0)
            {
                return [.. list];
            }
        }

        return DestinationProfile.CreateDefaultBands();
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
