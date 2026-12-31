using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace ToolsBox.App.Tests.Startup;

public sealed class ComfortTrayMenuTests
{
    [Fact]
    public Task OpeningMenu_UsesCurrentThemeRatherThanAnOutdatedSavedPreference() => WpfTestThread.RunAsync(() =>
    {
        Type type = typeof(App).Assembly.GetType("ToolsBox.App.Infrastructure.TrayIcon")!;
        var constructor = type.GetConstructor([typeof(Action), typeof(Action), typeof(bool), typeof(Func<bool>)]);
        Assert.NotNull(constructor);
        bool dark = false;
        using var tray = (IDisposable)constructor!.Invoke([new Action(() => { }), new Action(() => { }), false, new Func<bool>(() => dark)]);
        var menu = (ContextMenuStrip)type.GetField("_menu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;
        dark = true;
        typeof(ToolStripDropDown).GetMethod("OnOpening", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(menu, [new System.ComponentModel.CancelEventArgs()]);
        Assert.Equal(Color.FromArgb(32, 38, 50), menu.BackColor);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false, 255, 255, 255, 24, 37, 54)]
    [InlineData(true, 32, 38, 50, 236, 240, 246)]
    public Task TrayMenu_UsesThemeColorsWithoutChangingActions(bool dark,
        int red, int green, int blue, int textRed, int textGreen, int textBlue) => WpfTestThread.RunAsync(() =>
    {
        Type type = typeof(App).Assembly.GetType("ToolsBox.App.Infrastructure.TrayIcon")!;
        int opened = 0, exited = 0;
        using var tray = (IDisposable)Activator.CreateInstance(type, new Action(() => opened++),
            new Action(() => exited++), false, new Func<bool>(() => dark))!;
        var menu = (ContextMenuStrip)type.GetField("_menu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;
        Assert.Equal(Color.FromArgb(red, green, blue).ToArgb(), menu.BackColor.ToArgb());
        Assert.Equal(Color.FromArgb(textRed, textGreen, textBlue).ToArgb(), menu.ForeColor.ToArgb());
        Assert.IsAssignableFrom<ToolStripProfessionalRenderer>(menu.Renderer);
        Assert.False(menu.ShowImageMargin);
        Assert.Equal(new[] { "打开", "退出" }, menu.Items.Cast<ToolStripItem>().Select(item => item.Text));
        Assert.Equal(menu.ForeColor, menu.Items[0].ForeColor);
        ((ToolStripMenuItem)menu.Items[0]).PerformClick();
        Assert.Equal(1, opened);
        Assert.Equal(0, exited);
        ((ToolStripMenuItem)menu.Items[1]).PerformClick();
        Assert.Equal(1, exited);
        return Task.CompletedTask;
    });
}
