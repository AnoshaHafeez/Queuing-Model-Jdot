using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using JSimulator.Core.Simulation;

namespace JSimulator.App.Controls;

public partial class GanttChartControl : UserControl
{
    public static readonly DependencyProperty SegmentsProperty =
        DependencyProperty.Register(nameof(Segments), typeof(IReadOnlyList<GanttSegment>), typeof(GanttChartControl),
            new PropertyMetadata(null, OnChartDataChanged));

    public static readonly DependencyProperty ServerCountProperty =
        DependencyProperty.Register(nameof(ServerCount), typeof(int), typeof(GanttChartControl),
            new PropertyMetadata(1, OnChartDataChanged));

    public static readonly DependencyProperty TotalTimeProperty =
        DependencyProperty.Register(nameof(TotalTime), typeof(double), typeof(GanttChartControl),
            new PropertyMetadata(0.0, OnChartDataChanged));

    public static readonly DependencyProperty HasPriorityProperty =
        DependencyProperty.Register(nameof(HasPriority), typeof(bool), typeof(GanttChartControl),
            new PropertyMetadata(false, OnChartDataChanged));

    public static readonly DependencyProperty ZoomFactorProperty =
        DependencyProperty.Register(nameof(ZoomFactor), typeof(double), typeof(GanttChartControl),
            new PropertyMetadata(1.0, OnChartDataChanged));

    public static readonly DependencyProperty SelectedSegmentProperty =
        DependencyProperty.Register(nameof(SelectedSegment), typeof(GanttSegment), typeof(GanttChartControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty TimeUnitLabelProperty =
        DependencyProperty.Register(nameof(TimeUnitLabel), typeof(string), typeof(GanttChartControl),
            new PropertyMetadata("minutes", OnChartDataChanged));

    public IReadOnlyList<GanttSegment>? Segments
    {
        get => (IReadOnlyList<GanttSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public int ServerCount
    {
        get => (int)GetValue(ServerCountProperty);
        set => SetValue(ServerCountProperty, value);
    }

    public double TotalTime
    {
        get => (double)GetValue(TotalTimeProperty);
        set => SetValue(TotalTimeProperty, value);
    }

    public bool HasPriority
    {
        get => (bool)GetValue(HasPriorityProperty);
        set => SetValue(HasPriorityProperty, value);
    }

    public double ZoomFactor
    {
        get => (double)GetValue(ZoomFactorProperty);
        set => SetValue(ZoomFactorProperty, value);
    }

    public GanttSegment? SelectedSegment
    {
        get => (GanttSegment?)GetValue(SelectedSegmentProperty);
        set => SetValue(SelectedSegmentProperty, value);
    }

    public string TimeUnitLabel
    {
        get => (string)GetValue(TimeUnitLabelProperty);
        set => SetValue(TimeUnitLabelProperty, value);
    }

    private static readonly Color[] PriorityColors =
    {
        Color.FromRgb(0x4F, 0x46, 0xE5), // P1: Indigo
        Color.FromRgb(0x0E, 0xA5, 0xE9), // P2: Sky
        Color.FromRgb(0x10, 0xB9, 0x81), // P3: Emerald
        Color.FromRgb(0xF5, 0x9E, 0x0B), // P4: Amber
        Color.FromRgb(0xEC, 0x48, 0x99)  // P5+: Rose
    };

    private static readonly Color[] FifoColors =
    {
        Color.FromRgb(0x31, 0x5E, 0xFB),
        Color.FromRgb(0x0E, 0xA5, 0xE9),
        Color.FromRgb(0x15, 0x9B, 0x68),
        Color.FromRgb(0x63, 0x66, 0xF1),
        Color.FromRgb(0x0D, 0x94, 0x88)
    };

    public GanttChartControl()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
    }

    private static void OnChartDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GanttChartControl ctrl) ctrl.Redraw();
    }

    public void Redraw()
    {
        GanttCanvas.Children.Clear();

        int servers = Math.Max(1, ServerCount);
        var segments = Segments ?? Array.Empty<GanttSegment>();
        double maxTime = Math.Max(TotalTime, segments.Count > 0 ? segments.Max(s => s.EndTime) : 0.0);
        if (maxTime <= 0) maxTime = 10.0;

        const double leftMargin = 92.0;
        const double rightMargin = 28.0;
        const double topMargin = 16.0;
        const double laneHeight = 42.0;
        const double laneGap = 16.0;
        const double bottomAxisHeight = 48.0;

        double viewportWidth = Math.Max(680.0, ChartScroll.ActualWidth > 20 ? ChartScroll.ActualWidth - 4 : ActualWidth - 4);
        double zoom = Math.Clamp(ZoomFactor, 0.5, 8.0);
        double canvasWidth = Math.Max(viewportWidth, viewportWidth * zoom);
        double plotWidth = Math.Max(200.0, canvasWidth - leftMargin - rightMargin);
        double lanesHeight = servers * laneHeight + (servers - 1) * laneGap;
        double canvasHeight = topMargin + lanesHeight + bottomAxisHeight;

        GanttCanvas.Width = canvasWidth;
        GanttCanvas.Height = canvasHeight;

        // Gridlines & bottom time ticks (10 intervals)
        const int tickCount = 10;
        double axisY = topMargin + lanesHeight + 8;

        var axisLine = new Line
        {
            X1 = leftMargin,
            X2 = leftMargin + plotWidth,
            Y1 = axisY,
            Y2 = axisY,
            Stroke = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)),
            StrokeThickness = 1
        };
        GanttCanvas.Children.Add(axisLine);

        for (int t = 0; t <= tickCount; t++)
        {
            double frac = (double)t / tickCount;
            double x = leftMargin + frac * plotWidth;
            double tickTime = frac * maxTime;

            var gridLine = new Line
            {
                X1 = x,
                X2 = x,
                Y1 = topMargin,
                Y2 = axisY,
                Stroke = new SolidColorBrush(Color.FromRgb(0xEB, 0xF0, 0xF7)),
                StrokeDashArray = new DoubleCollection { 3, 3 },
                StrokeThickness = 1
            };
            GanttCanvas.Children.Add(gridLine);

            var tickText = new TextBlock
            {
                Text = tickTime.ToString("0.#"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B))
            };
            tickText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tickText, x - tickText.DesiredSize.Width / 2.0);
            Canvas.SetTop(tickText, axisY + 4);
            GanttCanvas.Children.Add(tickText);
        }

        var axisTitle = new TextBlock
        {
            Text = $"Simulation Time ({TimeUnitLabel})",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69))
        };
        axisTitle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(axisTitle, leftMargin + (plotWidth - axisTitle.DesiredSize.Width) / 2.0);
        Canvas.SetTop(axisTitle, axisY + 22);
        GanttCanvas.Children.Add(axisTitle);

        // Server lanes (1 lane per server)
        for (int s = 1; s <= servers; s++)
        {
            double y = topMargin + (s - 1) * (laneHeight + laneGap);

            var label = new TextBlock
            {
                Text = $"Server {s}",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B))
            };
            Canvas.SetLeft(label, 14);
            Canvas.SetTop(label, y + (laneHeight - 18) / 2.0);
            GanttCanvas.Children.Add(label);

            var track = new Border
            {
                Width = plotWidth,
                Height = laneHeight,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFB)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)),
                BorderThickness = new Thickness(1)
            };
            Canvas.SetLeft(track, leftMargin);
            Canvas.SetTop(track, y);
            GanttCanvas.Children.Add(track);
        }

        // Draw customer service blocks
        foreach (var seg in segments)
        {
            if (seg.ServerId < 1 || seg.ServerId > servers) continue;

            double x = leftMargin + (seg.StartTime / maxTime) * plotWidth;
            double width = Math.Max(3.0, ((seg.EndTime - seg.StartTime) / maxTime) * plotWidth);
            double y = topMargin + (seg.ServerId - 1) * (laneHeight + laneGap) + 4;
            double blockHeight = laneHeight - 8;

            Color baseColor = HasPriority
                ? PriorityColors[(Math.Max(1, seg.Priority) - 1) % PriorityColors.Length]
                : FifoColors[(Math.Max(1, seg.CustomerId) - 1) % FifoColors.Length];

            var block = new Border
            {
                Width = width,
                Height = blockHeight,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(baseColor),
                BorderBrush = seg.IsPreempted
                    ? new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15))
                    : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = seg.IsPreempted ? new Thickness(2) : new Thickness(1),
                Cursor = Cursors.Hand,
                Opacity = seg.IsActive ? 0.85 : 1.0,
                ToolTip = $"{seg.CustomerLabel} (S{seg.ServerId}, P{seg.Priority})\n" +
                          $"Segment: {seg.StartTime:F3} → {seg.EndTime:F3} ({seg.Duration:F3} min)\n" +
                          $"Arrival: {seg.CustomerArrivalTime:F3} | Wait: {seg.CustomerTotalWait:F3} | Resp: {seg.CustomerResponseTime:F3}" +
                          (seg.IsPreempted ? "\n[Preempted]" : "")
            };

            if (width >= 26)
            {
                string text = width >= 68
                    ? $"{seg.CustomerLabel} ({seg.StartTime:0.#}-{seg.EndTime:0.#})"
                    : seg.CustomerLabel;

                block.Child = new TextBlock
                {
                    Text = text,
                    Foreground = Brushes.White,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(2, 0, 2, 0)
                };
            }

            block.MouseLeftButtonDown += (_, _) => SelectedSegment = seg;
            block.MouseEnter += (_, _) => SelectedSegment = seg;

            Canvas.SetLeft(block, x);
            Canvas.SetTop(block, y);
            GanttCanvas.Children.Add(block);
        }
    }

    public void SavePng(string filePath)
    {
        GanttCanvas.Measure(new Size(GanttCanvas.Width, GanttCanvas.Height));
        GanttCanvas.Arrange(new Rect(0, 0, GanttCanvas.Width, GanttCanvas.Height));
        GanttCanvas.UpdateLayout();

        int width = Math.Max(1, (int)Math.Ceiling(GanttCanvas.Width));
        int height = Math.Max(1, (int)Math.Ceiling(GanttCanvas.Height));

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(GanttCanvas);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }
}
