using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ToolsBox.App.WorkCountdown;

/// <summary>A vector split-flap clock. Only changed numeral pages take part in a bounded flip.</summary>
public sealed class FlipCountdownClock : Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(FlipCountdownClock),
        new FrameworkPropertyMetadata("--:--:--", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextChanged));
    public static readonly DependencyProperty AnimationEnabledProperty = DependencyProperty.Register(
        nameof(AnimationEnabled), typeof(bool), typeof(FlipCountdownClock), new PropertyMetadata(true, OnPlaybackChanged));
    public static readonly DependencyProperty IsDarkThemeProperty = DependencyProperty.Register(
        nameof(IsDarkTheme), typeof(bool), typeof(FlipCountdownClock),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty FlipProgressProperty = DependencyProperty.Register(
        "FlipProgress", typeof(double), typeof(FlipCountdownClock),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    private const double PageWidth = 44;
    private const double PageHeight = 74;
    private const double Gap = 4;
    private const double ColonWidth = 14;
    private const double NaturalHeight = 84;
    private const double FlipMilliseconds = 450;
    private readonly Func<bool> _animationPreference;
    private readonly HashSet<int> _flippingPositions = [];
    private readonly Dictionary<char, FormattedText> _glyphs = [];
    private AnimationClock? _progressClock;
    private Window? _hostWindow;
    private bool _subscribed;
    private string _previousText = "--:--:--";
    private string _displayText = "--:--:--";

    static FlipCountdownClock()
    {
        FocusableProperty.OverrideMetadata(typeof(FlipCountdownClock), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(FlipCountdownClock), new FrameworkPropertyMetadata(false));
        FontFamilyProperty.OverrideMetadata(typeof(FlipCountdownClock), new FrameworkPropertyMetadata(new FontFamily("Consolas")));
        FontSizeProperty.OverrideMetadata(typeof(FlipCountdownClock), new FrameworkPropertyMetadata(60d));
        FontWeightProperty.OverrideMetadata(typeof(FlipCountdownClock), new FrameworkPropertyMetadata(FontWeights.SemiBold));
    }

    public FlipCountdownClock() : this(() => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast) { }

    internal FlipCountdownClock(Func<bool> animationPreference)
    {
        _animationPreference = animationPreference;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnVisibilityChanged;
    }

    public string Text { get => (string?)GetValue(TextProperty) ?? "--:--:--"; set => SetValue(TextProperty, value); }
    public bool AnimationEnabled { get => (bool)GetValue(AnimationEnabledProperty); set => SetValue(AnimationEnabledProperty, value); }
    public bool IsDarkTheme { get => (bool)GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }
    public bool IsFlipping => _progressClock is not null;
    public int FlippingDigitCount => _flippingPositions.Count;

    private double NaturalWidth => 8 + _displayText.Sum(character => character == ':' ? ColonWidth : PageWidth)
        + Math.Max(0, _displayText.Length - 1) * Gap;
    private bool CanAnimate => IsLoaded && IsVisible && AnimationEnabled && _animationPreference()
        && _hostWindow?.WindowState != WindowState.Minimized;

    protected override Size MeasureOverride(Size constraint) => new(NaturalWidth, NaturalHeight);

    protected override AutomationPeer OnCreateAutomationPeer() => new ClockAutomationPeer(this);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ForegroundProperty || e.Property == FontFamilyProperty || e.Property == FontSizeProperty || e.Property == FontWeightProperty)
        {
            _glyphs?.Clear();
            InvalidateVisual();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _glyphs.Clear();
        InvalidateVisual();
    }

    private static void OnTextChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((FlipCountdownClock)sender).ChangeText();

    private static void OnPlaybackChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var clock = (FlipCountdownClock)sender;
        if (!clock.CanAnimate) clock.Settle();
    }

    private void ChangeText()
    {
        string next = Text;
        if (next == _displayText) return;
        string previous = _displayText;
        Settle();
        _previousText = previous;
        _displayText = next;
        if (previous.Length == next.Length && CanAnimate)
        {
            for (int i = 0; i < next.Length; i++)
                if (previous[i] != next[i] && previous[i] != ':' && next[i] != ':') _flippingPositions.Add(i);
        }
        if (_flippingPositions.Count == 0) { Settle(); return; }

        SetCurrentValue(FlipProgressProperty, 0d);
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(FlipMilliseconds))
        {
            FillBehavior = FillBehavior.HoldEnd
        };
        _progressClock = (AnimationClock)animation.CreateClock(true);
        _progressClock.Completed += OnFlipCompleted;
        ApplyAnimationClock(FlipProgressProperty, _progressClock, HandoffBehavior.SnapshotAndReplace);
        _progressClock.Controller?.Begin();
    }

    private void OnFlipCompleted(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, _progressClock)) Settle();
    }

    private void Settle()
    {
        AnimationClock? previous = _progressClock;
        _progressClock = null;
        if (previous is not null)
        {
            previous.Completed -= OnFlipCompleted;
            previous.Controller?.Remove();
        }
        BeginAnimation(FlipProgressProperty, null);
        SetCurrentValue(FlipProgressProperty, 1d);
        _previousText = _displayText;
        _flippingPositions.Clear();
        InvalidateVisual();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is not null) _hostWindow.StateChanged += OnWindowStateChanged;
        if (!_subscribed) { SystemParameters.StaticPropertyChanged += OnSystemPreferenceChanged; _subscribed = true; }
        Settle();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_hostWindow is not null) _hostWindow.StateChanged -= OnWindowStateChanged;
        _hostWindow = null;
        if (_subscribed) { SystemParameters.StaticPropertyChanged -= OnSystemPreferenceChanged; _subscribed = false; }
        Settle();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue) Settle();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_hostWindow?.WindowState == WindowState.Minimized) Settle();
    }

    private void OnSystemPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => { if (IsLoaded && !CanAnimate) Settle(); })); return; }
        if (!CanAnimate) Settle();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (RenderSize.Width <= 0 || RenderSize.Height <= 0 || _displayText.Length == 0) return;
        double scale = Math.Min(RenderSize.Width / NaturalWidth, RenderSize.Height / NaturalHeight);
        drawing.PushTransform(new TranslateTransform((RenderSize.Width - NaturalWidth * scale) / 2,
            (RenderSize.Height - NaturalHeight * scale) / 2));
        drawing.PushTransform(new ScaleTransform(scale, scale));
        double x = 4;
        double progress = Math.Clamp((double)GetValue(FlipProgressProperty), 0, 1);
        for (int i = 0; i < _displayText.Length; i++)
        {
            char value = _displayText[i];
            if (value == ':')
            {
                drawing.PushOpacity(0.7);
                drawing.DrawEllipse(Foreground, null, new Point(x + ColonWidth / 2, 31), 2.5, 2.5);
                drawing.DrawEllipse(Foreground, null, new Point(x + ColonWidth / 2, 53), 2.5, 2.5);
                drawing.Pop();
                x += ColonWidth + Gap;
                continue;
            }
            var bounds = new Rect(x, 4, PageWidth, PageHeight);
            bool flipping = _flippingPositions.Contains(i);
            char oldValue = flipping ? _previousText[i] : value;
            DrawDigit(drawing, bounds, oldValue, value, flipping, progress);
            x += PageWidth + Gap;
        }
        drawing.Pop(); drawing.Pop();
    }

    private void DrawDigit(DrawingContext drawing, Rect bounds, char oldValue, char newValue, bool flipping, double progress)
    {
        var shadow = bounds; shadow.Offset(0, 3);
        drawing.DrawRoundedRectangle(Brush(0x22, 0, 0, 0), null, shadow, 7, 7);
        shadow.Offset(0, -1);
        drawing.DrawRoundedRectangle(Brush(0x15, 0, 0, 0), null, shadow, 7, 7);
        drawing.PushClip(new RectangleGeometry(bounds, 7, 7));
        DrawHalf(drawing, bounds, newValue, true, 0);
        DrawHalf(drawing, bounds, oldValue, false, 0);
        double hinge = bounds.Top + bounds.Height / 2;
        if (flipping && progress < 0.5)
        {
            double angle = Math.PI * progress;
            drawing.PushTransform(new ScaleTransform(1 + 0.018 * Math.Sin(angle), Math.Cos(angle), bounds.Left + bounds.Width / 2, hinge));
            DrawHalf(drawing, bounds, oldValue, true, 0.36 * Math.Sin(angle));
            drawing.Pop();
        }
        else if (flipping)
        {
            double angle = Math.PI * (progress - 0.5);
            drawing.PushTransform(new ScaleTransform(1 + 0.018 * Math.Cos(angle), Math.Sin(angle), bounds.Left + bounds.Width / 2, hinge));
            DrawHalf(drawing, bounds, newValue, false, 0.36 * Math.Cos(angle));
            drawing.Pop();
        }
        else DrawHalf(drawing, bounds, newValue, false, 0);
        drawing.Pop();
        drawing.DrawRoundedRectangle(null, new Pen(IsDarkTheme ? Brush(0xFF, 0x4A, 0x55, 0x66) : Brush(0xFF, 0xBF, 0xC9, 0xD6), 0.8), bounds, 7, 7);
        drawing.DrawRectangle(Brush(IsDarkTheme ? (byte)0xC0 : (byte)0x66, 0, 0, 0), null,
            new Rect(bounds.Left + 1, hinge - 0.7, bounds.Width - 2, 1.4));
        Brush pin = IsDarkTheme ? Brush(0xFF, 0x77, 0x83, 0x96) : Brush(0xFF, 0x9A, 0xA7, 0xB8);
        drawing.DrawRoundedRectangle(pin, null, new Rect(bounds.Left + 1, hinge - 3, 2.2, 6), 1, 1);
        drawing.DrawRoundedRectangle(pin, null, new Rect(bounds.Right - 3.2, hinge - 3, 2.2, 6), 1, 1);
    }

    private void DrawHalf(DrawingContext drawing, Rect bounds, char value, bool upper, double shade)
    {
        var half = new Rect(bounds.Left, bounds.Top + (upper ? 0 : bounds.Height / 2), bounds.Width, bounds.Height / 2);
        drawing.PushClip(new RectangleGeometry(half));
        Color light = IsDarkTheme ? Color.FromRgb(0x31, 0x3C, 0x4D) : Color.FromRgb(0xFD, 0xFE, 0xFF);
        Color dark = IsDarkTheme ? Color.FromRgb(0x18, 0x20, 0x2E) : Color.FromRgb(0xE4, 0xE9, 0xF1);
        var face = new LinearGradientBrush(upper ? light : Mix(light, dark, 0.45), dark, new Point(0, 0), new Point(0, 1));
        face.Freeze();
        drawing.DrawRectangle(face, null, bounds);
        FormattedText glyph = Glyph(value);
        drawing.DrawText(glyph, new Point(bounds.Left + (bounds.Width - glyph.WidthIncludingTrailingWhitespace) / 2,
            bounds.Top + (bounds.Height - glyph.Height) / 2 - 0.8));
        if (shade > 0) drawing.DrawRectangle(Brush((byte)Math.Round(shade * 255), 0, 0, 0), null, bounds);
        drawing.Pop();
    }

    private FormattedText Glyph(char value)
    {
        if (_glyphs.TryGetValue(value, out var text)) return text;
        text = new FormattedText(value.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal), FontSize,
            Foreground ?? SystemColors.ControlTextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        _glyphs.Add(value, text);
        return text;
    }

    private static SolidColorBrush Brush(byte alpha, byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue)); brush.Freeze(); return brush;
    }

    private static Color Mix(Color light, Color dark, double amount) => Color.FromRgb(
        (byte)(light.R + (dark.R - light.R) * amount), (byte)(light.G + (dark.G - light.G) * amount),
        (byte)(light.B + (dark.B - light.B) * amount));

    private sealed class ClockAutomationPeer(FlipCountdownClock owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(FlipCountdownClock);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetNameCore()
        {
            string prefix = AutomationProperties.GetName(owner);
            return (string.IsNullOrWhiteSpace(prefix) ? "倒计时" : prefix) + " " + owner.Text;
        }
    }
}
