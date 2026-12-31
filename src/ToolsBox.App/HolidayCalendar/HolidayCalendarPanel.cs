using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ToolsBox.App.HolidayCalendar;

/// <summary>Local calendar management; network access starts only after an explicit update.</summary>
public sealed class HolidayCalendarPanel : UserControl
{
    private readonly IHolidayCalendarService _service;
    private readonly Func<string?> _pickFile;
    private readonly bool _sharedService;
    private readonly TextBox _year = new() { Width = 88, MinHeight = 38, MaxLength = 4,
        VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 8) };
    private readonly Button _update = new() { Content = "联网更新", Margin = new Thickness(0, 0, 8, 8), MinHeight = 38 };
    private readonly Button _import = new() { Content = "导入日历 JSON", Margin = new Thickness(0, 0, 0, 8), MinHeight = 38 };
    private readonly TextBlock _available = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _sources = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, LineHeight = 19, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly ProgressBar _progress = new() { Height = 3, IsIndeterminate = true,
        Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private CancellationTokenSource? _cancellation;
    private bool _busy;
    private bool _attached;
    private int _operationId;

    public HolidayCalendarPanel() : this(null, null, null) { }

    public HolidayCalendarPanel(IHolidayCalendarService? service, Func<string?>? pickFile = null, Func<DateTime>? now = null)
    {
        _sharedService = service is null;
        _service = service ?? HolidayCalendarRuntime.Service;
        _pickFile = pickFile ?? SelectFile;
        _year.Text = (now ?? (() => DateTime.Now))().Year.ToString(CultureInfo.InvariantCulture);
        SetResourceReference(ForegroundProperty, "ToolboxTextBrush");
        SetResourceReference(BackgroundProperty, "ToolboxSurfaceBrush");
        _available.SetResourceReference(TextBlock.ForegroundProperty, "ToolboxAccentBrush");
        _sources.SetResourceReference(TextBlock.ForegroundProperty, "ToolboxMutedBrush");
        _progress.SetResourceReference(ProgressBar.ForegroundProperty, "ToolboxAccentBrush");
        AutomationProperties.SetName(_year, "要联网更新的日历年份");
        AutomationProperties.SetLiveSetting(_result, AutomationLiveSetting.Polite);
        NameScope.SetNameScope(this, new NameScope());
        RegisterName("HolidayCalendarYear", _year);
        RegisterName("HolidayCalendarUpdate", _update);
        RegisterName("HolidayCalendarImport", _import);
        RegisterName("HolidayCalendarAvailable", _available);
        RegisterName("HolidayCalendarSources", _sources);
        RegisterName("HolidayCalendarResult", _result);
        RegisterName("HolidayCalendarProgress", _progress);

        var content = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var title = new TextBlock { Text = "节假日日历" };
        title.SetResourceReference(StyleProperty, "ToolboxSectionTitleStyle");
        header.Children.Add(title);
        header.Children.Add(_available);
        content.Children.Add(header);
        content.Children.Add(_sources);
        var actions = new WrapPanel();
        actions.Children.Add(new TextBlock { Text = "更新年份", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 8) });
        actions.Children.Add(_year);
        actions.Children.Add(_update);
        actions.Children.Add(_import);
        content.Children.Add(actions);
        content.Children.Add(_progress);
        content.Children.Add(_result);
        var hint = new TextBlock { Text = "更新后可离线使用。导入时自动识别年份。正在计时的计划需重新计算才会应用新日历，也可按公司安排手动调整。",
            FontSize = 12, LineHeight = 19, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "ToolboxMutedBrush");
        content.Children.Add(hint);
        var separator = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 16, 0, 0), Child = content };
        separator.SetResourceReference(Border.BorderBrushProperty, "ToolboxBorderBrush");
        Content = separator;
        _update.Click += (_, _) => UpdateYear();
        _import.Click += (_, _) => ImportFile();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public Task CurrentOperation { get; private set; } = Task.CompletedTask;

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _attached = true;
        if (_sharedService) HolidayCalendarRuntime.Changed += OnCalendarChanged;
        Reload();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _attached = false;
        if (_sharedService) HolidayCalendarRuntime.Changed -= OnCalendarChanged;
        _operationId++;
        CancellationTokenSource? cancellation = _cancellation;
        _cancellation = null;
        cancellation?.Cancel();
        SetBusy(false);
    }

    private void OnCalendarChanged(object? sender, EventArgs args)
    {
        if (!_attached || Dispatcher.HasShutdownStarted) return;
        if (Dispatcher.CheckAccess()) Reload();
        else Dispatcher.BeginInvoke(() => { if (_attached) Reload(); });
    }

    private void Reload()
    {
        try { ShowStatus(_service.LoadLocal()); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { ShowResult("无法读取本地日历，请检查文件权限后重试。", true); }
    }

    private void UpdateYear()
    {
        if (_busy) return;
        if (!int.TryParse(_year.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int year) || year is < 1900 or > 9998)
        { ShowResult("请输入 1900—9998 之间的四位年份。", true); return; }
        BeginOperation(token => _service.UpdateYearAsync(year, token), $"正在下载并校验 {year} 年日历…", $"{year} 年日历更新成功，已保存，可离线使用。");
    }

    private void ImportFile()
    {
        if (_busy) return;
        try
        {
            string? path = _pickFile();
            if (path is null) return;
            BeginOperation(token => _service.ImportAsync(path, token), "正在校验并导入日历…", "日历导入成功，已保存，可离线使用。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { ShowResult("无法打开所选文件，请重新选择日历 JSON。", true); }
    }

    private void BeginOperation(Func<CancellationToken, Task<HolidayCalendarStatus>> operation, string pending, string success)
    {
        int id = ++_operationId;
        _cancellation = new CancellationTokenSource();
        SetBusy(true);
        ShowResult(pending, false);
        CurrentOperation = RunOperationAsync(operation, success, id, _cancellation);
    }

    private async Task RunOperationAsync(Func<CancellationToken, Task<HolidayCalendarStatus>> operation, string success, int id, CancellationTokenSource cancellation)
    {
        try
        {
            HolidayCalendarStatus status = await operation(cancellation.Token);
            if (id != _operationId || cancellation.IsCancellationRequested) return;
            ShowStatus(status);
            ShowResult(success + (status.Warnings.Count == 0 ? "" : "\n" + string.Join("\n", status.Warnings)), status.Warnings.Count > 0);
        }
        catch (OperationCanceledException) { if (id == _operationId) ShowResult("操作已取消，原日历保留。", false); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Net.Http.HttpRequestException or ArgumentException)
        { if (id == _operationId) ShowResult(error.Message + "\n原有日历继续可用。", true); }
        finally
        {
            if (id == _operationId) SetBusy(false);
            if (ReferenceEquals(_cancellation, cancellation)) _cancellation = null;
            cancellation.Dispose();
        }
    }

    private void ShowStatus(HolidayCalendarStatus status)
    {
        _available.Text = "可用年份：" + string.Join("、", status.Calendar.SupportedYears);
        _sources.Text = string.Join("\n", status.Entries.OrderBy(entry => entry.Year).Select(entry =>
            $"{entry.Year} · {entry.SourceKind} · {entry.Source}" +
            (entry.UpdatedAt is DateTimeOffset updated ? $" · {updated.ToLocalTime():yyyy-MM-dd HH:mm}" : "")));
        if (status.Warnings.Count > 0) ShowResult(string.Join("\n", status.Warnings), true);
    }

    private void ShowResult(string message, bool error)
    {
        _result.Text = message;
        _result.Visibility = Visibility.Visible;
        _result.SetResourceReference(TextBlock.ForegroundProperty, error ? "ToolboxWarningTextBrush" : "ToolboxMutedBrush");
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _year.IsEnabled = _update.IsEnabled = _import.IsEnabled = !busy;
        _progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private string? SelectFile()
    {
        var dialog = new OpenFileDialog { Title = "导入节假日日历", Filter = "节假日日历 JSON|*.json", CheckFileExists = true, Multiselect = false };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }
}
