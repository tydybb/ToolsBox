using System.Windows;
using System.Windows.Controls;

namespace ToolsBox.App.Tests.WorkCountdown;

public sealed class AdaptiveCountdownCopyPanelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyOrEntirelyCollapsedCopyDoesNotReserveHeight(bool addCollapsedRow) => WpfTestThread.RunAsync(() =>
    {
        Panel panel = Create();
        if (addCollapsedRow) panel.Children.Add(Row("隐藏内容", Visibility.Collapsed));
        panel.Measure(new Size(220, double.PositiveInfinity));
        Assert.Equal(0, panel.DesiredSize.Height);
        return Task.CompletedTask;
    });

    [Fact]
    public Task SingleRowIsVerticallyCenteredWithoutAnArtificialGap() => WpfTestThread.RunAsync(() =>
    {
        Panel panel = Create();
        var row = Row("正常出勤");
        panel.Children.Add(row);
        Layout(panel, 220, 160);
        AssertCentered(panel);
        Assert.Equal(20, row.ActualHeight);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AddingVisibleRowsTightensSpacingAndKeepsCompactBalancedInsets() => WpfTestThread.RunAsync(() =>
    {
        Panel panel = Create();
        foreach (string text in new[] { "周二，明天上班", "正常发挥", "正常出勤", "早点回家" }) panel.Children.Add(Row(text));
        Layout(panel, 220, 160);
        double sparseGap = Gap(panel, 0);
        Assert.InRange(TopInset(panel), 6, 18);
        Assert.InRange(BottomInset(panel), 6, 18);
        AssertCentered(panel);
        panel.Children.Add(Row("计划加班：3 小时"));
        Layout(panel, 220, 160);
        Assert.True(Gap(panel, 0) < sparseGap);
        Assert.InRange(TopInset(panel), 5.9, 6.1);
        Assert.InRange(BottomInset(panel), 5.9, 6.1);
        AssertCentered(panel);
        AssertNoOverlap(panel);
        return Task.CompletedTask;
    });

    [Fact]
    public Task MoreWrappedLinesReduceTheGapsWithoutShrinkingTheText() => WpfTestThread.RunAsync(() =>
    {
        Panel panel = Create();
        panel.Children.Add(Row("周二，明天上班"));
        var copy = Row(string.Concat(Enumerable.Repeat("今天也要准时回家。", 5)));
        panel.Children.Add(copy);
        panel.Children.Add(Row("正常出勤"));
        panel.Children.Add(Row("计划加班：3 小时"));
        Layout(panel, 300, 200);
        double wideGap = Gap(panel, 0), wideTextHeight = copy.ActualHeight;
        Layout(panel, 140, 200);
        Assert.True(copy.ActualHeight > wideTextHeight);
        Assert.True(Gap(panel, 0) < wideGap);
        Assert.Equal(14, copy.FontSize);
        AssertCentered(panel);
        AssertNoOverlap(panel);
        return Task.CompletedTask;
    });

    [Fact]
    public Task CollapsedRowsDisappearFromTheRhythmAndHiddenRowsKeepTheirSpace() => WpfTestThread.RunAsync(() =>
    {
        Panel panel = Create();
        foreach (string text in new[] { "第一行", "第二行", "第三行", "第四行" }) panel.Children.Add(Row(text));
        Layout(panel, 220, 160);
        double originalThirdTop = Bounds(panel, Rows(panel)[2]).Top;
        var second = (TextBlock)panel.Children[1];
        second.Visibility = Visibility.Collapsed;
        Layout(panel, 220, 160);
        Assert.Equal(3, Rows(panel).Length);
        Assert.True(Bounds(panel, (FrameworkElement)panel.Children[2]).Top < originalThirdTop);
        Assert.InRange(Gap(panel, 0), 2, 18);
        AssertCentered(panel);
        second.Visibility = Visibility.Hidden;
        Layout(panel, 220, 160);
        Assert.Equal(4, Rows(panel).Length);
        Assert.True(second.DesiredSize.Height > 0);
        Assert.InRange(Math.Abs(originalThirdTop - Bounds(panel, (FrameworkElement)panel.Children[2]).Top), 0, 0.1);
        AssertCentered(panel);
        second.Visibility = Visibility.Visible;
        Layout(panel, 220, 160);
        AssertNoOverlap(panel);
        return Task.CompletedTask;
    });

    [Fact]
    public Task LongCopyExpandsNaturallyWithTightSpacingAndNoClipping() => WpfTestThread.RunAsync(() =>
    {
        Panel panel = Create();
        for (int i = 0; i < 4; i++) panel.Children.Add(Row(string.Concat(Enumerable.Repeat("今天的事情还要做完才能回家。", 5))));
        panel.Measure(new Size(140, double.PositiveInfinity));
        Assert.True(panel.DesiredSize.Height > 160);
        Layout(panel, 140, panel.DesiredSize.Height);
        Assert.False(panel.ClipToBounds);
        Assert.InRange(Gap(panel, 0), 1.9, 2.1);
        Assert.InRange(TopInset(panel), 5.9, 6.1);
        Assert.InRange(BottomInset(panel), 5.9, 6.1);
        AssertCentered(panel);
        AssertNoOverlap(panel);
        return Task.CompletedTask;
    });

    private static Panel Create()
    {
        Type? type = typeof(App).Assembly.GetType("ToolsBox.App.WorkCountdown.AdaptiveCountdownCopyPanel");
        Assert.NotNull(type);
        return Assert.IsAssignableFrom<Panel>(Activator.CreateInstance(type!));
    }

    private static TextBlock Row(string text, Visibility visibility = Visibility.Visible) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20, Visibility = visibility
    };

    private static void Layout(Panel panel, double width, double height)
    {
        panel.InvalidateMeasure();
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, height));
        panel.UpdateLayout();
    }

    private static FrameworkElement[] Rows(Panel panel) => panel.Children.OfType<FrameworkElement>()
        .Where(child => child.Visibility != Visibility.Collapsed).ToArray();
    private static Rect Bounds(Panel panel, FrameworkElement child) => new(child.TranslatePoint(new Point(), panel), child.RenderSize);
    private static double TopInset(Panel panel) => Bounds(panel, Rows(panel)[0]).Top;
    private static double BottomInset(Panel panel) => panel.ActualHeight - Bounds(panel, Rows(panel)[^1]).Bottom;
    private static double Gap(Panel panel, int index) => Bounds(panel, Rows(panel)[index + 1]).Top - Bounds(panel, Rows(panel)[index]).Bottom;

    private static void AssertCentered(Panel panel) => Assert.InRange(Math.Abs(TopInset(panel) - BottomInset(panel)), 0, 1);

    private static void AssertNoOverlap(Panel panel)
    {
        FrameworkElement[] rows = Rows(panel);
        for (int i = 1; i < rows.Length; i++) Assert.True(Bounds(panel, rows[i]).Top >= Bounds(panel, rows[i - 1]).Bottom - 0.1);
        Assert.True(Bounds(panel, rows[0]).Top >= -0.1);
        Assert.True(Bounds(panel, rows[^1]).Bottom <= panel.ActualHeight + 0.1);
    }
}
