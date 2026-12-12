using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using CpuPowerTempOverlay.Core;
using Forms = System.Windows.Forms;
using Media = System.Windows.Media;

namespace CpuPowerTempOverlay;

public partial class MainWindow : Window
{
    private const double CompactWidth = 260;
    private const double CompactHeight = 180;
    private const double CompactMinWidth = 68;
    private const double CompactMinHeight = 72;
    private const double NumericOnlyWidthThreshold = 170;
    private const double NumericOnlyHeightThreshold = 145;
    private const double ExpandedWidth = 430;
    private const double ExpandedHeight = 365;
    private const double ExpandedMinWidth = 360;
    private const double ExpandedMinHeight = 280;
    private const int ExtendedStyleIndex = -20;
    private const int TransparentStyle = 0x00000020;
    private const int ToolWindowStyle = 0x00000080;
    private const int NoActivateStyle = 0x08000000;

    private readonly LibreHardwareSensorReader _sensorReader = new();
    private readonly CancellationTokenSource _monitorCancellation = new();
    private readonly FastRiseTemperatureFilter _temperatureFilter = new();
    private readonly SensorHistoryBuffer _sensorHistory = new(TimeSpan.FromMinutes(5));
    private Forms.NotifyIcon? _notifyIcon;
    private Forms.ToolStripMenuItem? _trayClickThroughItem;
    private Forms.ToolStripMenuItem? _trayPowerItem;
    private Forms.ToolStripMenuItem? _trayTemperatureItem;
    private Forms.ToolStripMenuItem? _trayFanItem;
    private Forms.ToolStripMenuItem? _traySeparateFansItem;
    private Forms.ToolStripMenuItem? _trayInstallDriverItem;
    private Forms.ToolStripMenuItem? _trayHistoryItem;
    private bool _clickThrough;
    private bool _driverInstallInProgress;
    private bool _historyVisible;
    private bool _numericOnlyMode;
    private bool _showPower = true;
    private bool _showTemperature = true;
    private bool _showFan = true;
    private bool _showSeparateFans;
    private FanSensorSnapshot _latestFans = FanSensorSnapshot.DriverUnavailable;
    private string? _driverStatusOverride;
    private TimeSpan _refreshInterval = TimeSpan.FromSeconds(1);
    private long _lastTemperatureUpdateTimestamp;
    private double? _widthBeforeHistory;
    private double? _heightBeforeHistory;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        ResetWindowPosition();
        InitializeNotifyIcon();
        ApplyExtendedWindowStyle();
        _ = MonitorAsync(_monitorCancellation.Token);
    }

    private void Window_OnClosed(object? sender, EventArgs e)
    {
        _monitorCancellation.Cancel();
        _notifyIcon?.Dispose();
    }

    private void Window_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_clickThrough
            && !HistoryToggleButton.IsMouseOver
            && !WindowResizeGrip.IsMouseOver
            && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        SetNumericOnlyMode(
            !_historyVisible
            && (e.NewSize.Width <= NumericOnlyWidthThreshold
                || e.NewSize.Height <= NumericOnlyHeightThreshold));
    }

    private void ClickThroughMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        SetClickThrough(ClickThroughMenuItem.IsChecked);
    }

    private void RefreshMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem menuItem
            || !int.TryParse(menuItem.Tag?.ToString(), out var milliseconds))
        {
            return;
        }

        SetRefreshInterval(milliseconds);
    }

    private void DisplayMetricMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem menuItem
            && Enum.TryParse<DisplayMetric>(menuItem.Tag?.ToString(), out var metric))
        {
            SetMetricVisible(metric, menuItem.IsChecked);
        }
    }

    private void HistoryMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        SetHistoryVisible(HistoryMenuItem.IsChecked);
    }

    private void ShowSeparateFansMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        SetSeparateFanDisplay(ShowSeparateFansMenuItem.IsChecked);
    }

    private void HistoryToggleButton_OnChecked(object sender, RoutedEventArgs e)
    {
        SetHistoryVisible(true);
    }

    private void HistoryToggleButton_OnUnchecked(object sender, RoutedEventArgs e)
    {
        SetHistoryVisible(false);
    }

    private void ResetPositionMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        ResetWindowPosition();
    }

    private void ExitMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async void InstallDriverMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        await InstallDriverAsync();
    }

    private async Task MonitorAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (_driverInstallInProgress)
                {
                    await Task.Delay(_refreshInterval, cancellationToken);
                    continue;
                }

                CpuSensorReadResult? result = null;
                string? error = null;
                try
                {
                    result = await Task.Run(_sensorReader.ReadSnapshot, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    error = exception.Message;
                }

                if (!cancellationToken.IsCancellationRequested)
                {
                    UpdateDisplay(result, error);
                    await Task.Delay(_refreshInterval, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            _sensorReader.Dispose();
        }
    }

    private void UpdateDisplay(CpuSensorReadResult? result, string? error)
    {
        var snapshot = result?.Snapshot;
        if (_driverStatusOverride == "驱动已安装，正在读取传感器..."
            && result?.DriverState == PawnIoDriverState.Ready)
        {
            _driverStatusOverride = null;
        }

        var displayedTemperature = FilterTemperature(snapshot?.MaxCoreTemperatureCelsius);
        var historyTimestamp = DateTimeOffset.UtcNow;
        var historyPoints = _sensorHistory.Add(new SensorHistoryPoint(
            historyTimestamp,
            snapshot?.MaxCoreTemperatureCelsius,
            snapshot?.CpuPackagePowerWatts));
        PowerValueText.Text = FormatValue(snapshot?.CpuPackagePowerWatts);
        TemperatureValueText.Text = FormatValue(displayedTemperature);
        TemperatureValueText.Foreground = TemperatureBrush(displayedTemperature);
        _latestFans = result?.Fans ?? FanSensorSnapshot.DriverUnavailable;
        UpdateFanValues();
        if (_historyVisible)
        {
            HistoryChart.SetHistory(historyPoints, historyTimestamp);
        }

        var driverNeedsInstall = result?.DriverState is PawnIoDriverState.Missing or PawnIoDriverState.Outdated
            || result?.Fans.State == FanReadState.ModuleRejected;
        SetDriverInstallEnabled(driverNeedsInstall && !_driverInstallInProgress);

        var status = error ?? _driverStatusOverride ?? MissingSensorStatus(result);
        StatusText.Text = status;
        StatusText.ToolTip = status;
        StatusText.Visibility = _numericOnlyMode || string.IsNullOrWhiteSpace(status)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private static string FormatValue(double? value, string format = "0.0")
    {
        return value.HasValue ? value.Value.ToString(format) : "--";
    }

    private void UpdateFanValues()
    {
        FanLabelText.Text = _showSeparateFans ? "左风扇" : "风扇转速";
        FanValueText.Text = FormatRpm(
            _showSeparateFans ? _latestFans.LeftRpm : _latestFans.MaximumRpm);
        RightFanValueText.Text = FormatRpm(_latestFans.RightRpm);
        var toolTip = FanToolTip(_latestFans, _showSeparateFans);
        FanValueText.ToolTip = toolTip;
        RightFanValueText.ToolTip = toolTip;
    }

    private static string FormatRpm(int? rpm)
    {
        return rpm?.ToString("0") ?? "--";
    }

    private static string FanToolTip(FanSensorSnapshot fans, bool separate)
    {
        if (fans.State != FanReadState.Ready)
        {
            return fans.Detail ?? "未读取到风扇转速";
        }

        var layoutHint = separate ? "左右风扇分开显示" : "悬浮窗显示较高的一侧，右键可分开显示";
        return $"左风扇：{fans.LeftRpm ?? 0} RPM\n右风扇：{fans.RightRpm ?? 0} RPM\n{layoutHint}";
    }

    private double? FilterTemperature(double? measuredTemperature)
    {
        var currentTimestamp = Stopwatch.GetTimestamp();
        var elapsed = _lastTemperatureUpdateTimestamp == 0
            ? _refreshInterval
            : Stopwatch.GetElapsedTime(_lastTemperatureUpdateTimestamp, currentTimestamp);
        _lastTemperatureUpdateTimestamp = currentTimestamp;
        return _temperatureFilter.Update(measuredTemperature, elapsed);
    }

    private static Media.Brush TemperatureBrush(double? temperature)
    {
        return temperature switch
        {
            >= 90 => new Media.SolidColorBrush(Media.Color.FromRgb(255, 92, 92)),
            >= 80 => new Media.SolidColorBrush(Media.Color.FromRgb(255, 184, 77)),
            _ => new Media.SolidColorBrush(Media.Color.FromRgb(100, 230, 165)),
        };
    }

    private string? MissingSensorStatus(CpuSensorReadResult? result)
    {
        if (result?.DriverState == PawnIoDriverState.Missing)
        {
            return "缺少 PawnIO 驱动（右键安装）";
        }

        if (result?.DriverState == PawnIoDriverState.Outdated)
        {
            return "PawnIO 驱动过旧（右键更新）";
        }

        var snapshot = result?.Snapshot;
        if (snapshot is null)
        {
            return "驱动已安装，但未读取到 CPU 传感器";
        }

        var missing = new List<string>();
        if (_showPower && snapshot.CpuPackagePowerWatts is null)
        {
            missing.Add("CPU 功耗");
        }

        if (_showTemperature && snapshot.MaxCoreTemperatureCelsius is null)
        {
            missing.Add("核心温度");
        }

        if (_showFan && result!.Fans.State != FanReadState.Ready)
        {
            missing.Add(result.Fans.State switch
            {
                FanReadState.ModuleRejected => "风扇转速（模块加载失败）",
                FanReadState.UnsupportedMachine => "风扇转速（仅支持 TM2424）",
                FanReadState.DriverUnavailable => "风扇转速（PawnIO 不可用）",
                _ => "风扇转速",
            });
        }

        return missing.Count == 0 ? null : $"未读取到：{string.Join("、", missing)}";
    }

    private void InitializeNotifyIcon()
    {
        _trayClickThroughItem = new Forms.ToolStripMenuItem("鼠标点击穿透")
        {
            CheckOnClick = true,
        };
        _trayClickThroughItem.CheckedChanged += (_, _) =>
            Dispatcher.Invoke(() => SetClickThrough(_trayClickThroughItem.Checked));

        _trayPowerItem = CreateTrayMetricItem("CPU 功耗", DisplayMetric.Power, _showPower);
        _trayTemperatureItem = CreateTrayMetricItem("最高温度", DisplayMetric.Temperature, _showTemperature);
        _trayFanItem = CreateTrayMetricItem("风扇转速", DisplayMetric.Fan, _showFan);
        _traySeparateFansItem = new Forms.ToolStripMenuItem("分别显示左右风扇转速")
        {
            CheckOnClick = true,
            Checked = _showSeparateFans,
        };
        _traySeparateFansItem.CheckedChanged += (_, _) =>
            Dispatcher.Invoke(() => SetSeparateFanDisplay(_traySeparateFansItem.Checked));
        var trayMetricsItem = new Forms.ToolStripMenuItem("显示内容");
        trayMetricsItem.DropDownItems.Add(_trayPowerItem);
        trayMetricsItem.DropDownItems.Add(_trayTemperatureItem);
        trayMetricsItem.DropDownItems.Add(_trayFanItem);
        trayMetricsItem.DropDownItems.Add(new Forms.ToolStripSeparator());
        trayMetricsItem.DropDownItems.Add(_traySeparateFansItem);

        _trayInstallDriverItem = new Forms.ToolStripMenuItem("安装 PawnIO 传感器驱动...");
        _trayInstallDriverItem.Click += (_, _) => Dispatcher.Invoke(() => _ = InstallDriverAsync());

        _trayHistoryItem = new Forms.ToolStripMenuItem("显示最近 5 分钟曲线")
        {
            CheckOnClick = true,
        };
        _trayHistoryItem.CheckedChanged += (_, _) =>
            Dispatcher.Invoke(() => SetHistoryVisible(_trayHistoryItem.Checked));

        var resetPositionItem = new Forms.ToolStripMenuItem("重置窗口位置");
        resetPositionItem.Click += (_, _) => Dispatcher.Invoke(ResetWindowPosition);

        var exitItem = new Forms.ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => Dispatcher.Invoke(Close);

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(_trayClickThroughItem);
        menu.Items.Add(trayMetricsItem);
        menu.Items.Add(_trayHistoryItem);
        menu.Items.Add(_trayInstallDriverItem);
        menu.Items.Add(resetPositionItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Information,
            Text = "CPU 与风扇传感器悬浮窗（双击隐藏/显示）",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ToggleWindowVisibility);
    }

    private Forms.ToolStripMenuItem CreateTrayMetricItem(
        string text,
        DisplayMetric metric,
        bool isChecked)
    {
        var item = new Forms.ToolStripMenuItem(text)
        {
            CheckOnClick = true,
            Checked = isChecked,
        };
        item.CheckedChanged += (_, _) =>
            Dispatcher.Invoke(() => SetMetricVisible(metric, item.Checked));
        return item;
    }

    private async Task InstallDriverAsync()
    {
        if (_driverInstallInProgress)
        {
            return;
        }

        var confirmation = System.Windows.MessageBox.Show(
            this,
            "读取 CPU 核心温度、封装功耗和风扇转速需要安装 PawnIO 内核驱动。\n\n"
            + "安装器来自 PawnIO 官方 2.2.0 版本，并经过 SHA-256 校验。是否继续？",
            "安装 CPU 传感器驱动",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        _driverInstallInProgress = true;
        _driverStatusOverride = "正在安装 PawnIO 驱动...";
        SetDriverInstallEnabled(false);
        ShowStatus(_driverStatusOverride);

        var result = await PawnIoDriverInstaller.InstallAsync();
        _driverInstallInProgress = false;
        _driverStatusOverride = result.Succeeded
            ? result.RestartRequired ? "驱动已安装，请重启 Windows" : "驱动已安装，正在读取传感器..."
            : null;

        System.Windows.MessageBox.Show(
            this,
            result.Message,
            result.Succeeded ? "PawnIO 驱动" : "PawnIO 安装失败",
            MessageBoxButton.OK,
            result.Succeeded ? MessageBoxImage.Information : MessageBoxImage.Error);

        if (!result.Succeeded)
        {
            SetDriverInstallEnabled(true);
        }
    }

    private void SetDriverInstallEnabled(bool enabled)
    {
        InstallDriverMenuItem.IsEnabled = enabled;
        if (_trayInstallDriverItem is not null)
        {
            _trayInstallDriverItem.Enabled = enabled;
        }
    }

    private void ShowStatus(string? status)
    {
        StatusText.Text = status;
        StatusText.ToolTip = status;
        StatusText.Visibility = _numericOnlyMode || string.IsNullOrWhiteSpace(status)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void SetNumericOnlyMode(bool enabled)
    {
        if (_numericOnlyMode == enabled)
        {
            return;
        }

        _numericOnlyMode = enabled;
        var detailVisibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        HeaderPanel.Visibility = detailVisibility;
        HeaderSpacerRow.Height = enabled ? new GridLength(0) : new GridLength(8);
        PowerLabelText.Visibility = detailVisibility;
        PowerUnitText.Visibility = detailVisibility;
        TemperatureLabelText.Visibility = detailVisibility;
        TemperatureUnitText.Visibility = detailVisibility;
        FanLabelText.Visibility = detailVisibility;
        FanUnitText.Visibility = detailVisibility;
        RightFanLabelText.Visibility = detailVisibility;
        RightFanUnitText.Visibility = detailVisibility;
        SetValuePanelLayout(PowerValuePanel, enabled);
        SetValuePanelLayout(TemperatureValuePanel, enabled);
        SetValuePanelLayout(FanValuePanel, enabled);
        SetValuePanelLayout(RightFanValuePanel, enabled);
        PowerMetricRow.Margin = enabled ? new Thickness(0) : new Thickness(0, 0, 0, 5);
        TemperatureMetricRow.Margin = enabled ? new Thickness(0) : new Thickness(0, 0, 0, 5);
        FanMetricRow.Margin = enabled ? new Thickness(0) : new Thickness(0, 0, 0, 5);
        RightFanMetricRow.Margin = enabled ? new Thickness(0) : new Thickness(0, 0, 0, 5);
        UpdateNumericValueFontSize();
        WindowResizeGrip.Opacity = enabled ? 0 : 1;
        MainBorder.Margin = enabled ? new Thickness(2) : new Thickness(8);
        MainBorder.Padding = enabled ? new Thickness(5, 3, 5, 3) : new Thickness(15, 11, 15, 12);
        StatusText.Visibility = enabled || string.IsNullOrWhiteSpace(StatusText.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private static void SetValuePanelLayout(System.Windows.Controls.StackPanel panel, bool numericOnly)
    {
        System.Windows.Controls.Grid.SetColumn(panel, numericOnly ? 0 : 1);
        System.Windows.Controls.Grid.SetColumnSpan(panel, numericOnly ? 2 : 1);
        panel.HorizontalAlignment = numericOnly
            ? System.Windows.HorizontalAlignment.Center
            : System.Windows.HorizontalAlignment.Right;
    }

    private void UpdateNumericValueFontSize()
    {
        var fanRowCount = _showFan ? (_showSeparateFans ? 2 : 1) : 0;
        var visibleCount = (_showPower ? 1 : 0)
            + (_showTemperature ? 1 : 0)
            + fanRowCount;
        var fontSize = _numericOnlyMode
            ? visibleCount switch
            {
                >= 4 => 15,
                3 => 17,
                2 => 20,
                _ => 23,
            }
            : 23;

        PowerValueText.FontSize = fontSize;
        TemperatureValueText.FontSize = fontSize;
        FanValueText.FontSize = fontSize;
        RightFanValueText.FontSize = fontSize;
    }

    private void ToggleWindowVisibility()
    {
        if (IsVisible)
        {
            Hide();
        }
        else if (AnyMetricVisible)
        {
            Show();
            Topmost = true;
        }
    }

    private bool AnyMetricVisible => _showPower || _showTemperature || _showFan;

    private void SetMetricVisible(DisplayMetric metric, bool visible)
    {
        var hadVisibleMetric = AnyMetricVisible;
        switch (metric)
        {
            case DisplayMetric.Power:
                _showPower = visible;
                break;
            case DisplayMetric.Temperature:
                _showTemperature = visible;
                break;
            case DisplayMetric.Fan:
                _showFan = visible;
                break;
        }

        PowerMetricRow.Visibility = _showPower ? Visibility.Visible : Visibility.Collapsed;
        TemperatureMetricRow.Visibility = _showTemperature ? Visibility.Visible : Visibility.Collapsed;
        UpdateFanRowVisibility();
        UpdateNumericValueFontSize();
        SyncMetricControls();

        if (metric == DisplayMetric.Fan && visible && _showSeparateFans && !_historyVisible)
        {
            GrowWindowToFitContent();
        }

        if (!AnyMetricVisible)
        {
            Hide();
        }
        else if (!hadVisibleMetric && !IsVisible)
        {
            Show();
            Topmost = true;
        }
    }

    private void UpdateFanRowVisibility()
    {
        FanMetricRow.Visibility = _showFan ? Visibility.Visible : Visibility.Collapsed;
        RightFanMetricRow.Visibility = _showFan && _showSeparateFans
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SetSeparateFanDisplay(bool enabled)
    {
        if (_showSeparateFans == enabled)
        {
            SyncSeparateFanControls();
            return;
        }

        var heightBefore = _historyVisible ? 0 : MeasureRequiredContentHeight();
        var separateRowHeight = RightFanMetricRow.ActualHeight + RightFanMetricRow.Margin.Bottom;
        _showSeparateFans = enabled;
        UpdateFanRowVisibility();
        UpdateFanValues();
        UpdateNumericValueFontSize();
        SyncSeparateFanControls();

        if (_historyVisible)
        {
            UpdateLayout();
            var fanRowHeight = enabled
                ? RightFanMetricRow.ActualHeight + RightFanMetricRow.Margin.Bottom
                : separateRowHeight;
            if (_heightBeforeHistory is double compactHeight && fanRowHeight > 0)
            {
                _heightBeforeHistory = enabled
                    ? compactHeight + fanRowHeight
                    : Math.Max(CompactMinHeight, compactHeight - fanRowHeight);
            }

            return;
        }

        if (enabled)
        {
            GrowWindowToFitContent();
            return;
        }

        UpdateLayout();
        var requiredHeightAfter = MeasureRequiredContentHeight();
        var removedHeight = heightBefore - requiredHeightAfter;
        if (removedHeight > 0.5 && Height >= heightBefore - 0.5)
        {
            ResizeWindowBy(-removedHeight);
        }
        else
        {
            GrowWindowToFitContent();
        }
    }

    private void GrowWindowToFitContent()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            UpdateLayout();
            var requiredHeight = MeasureRequiredContentHeight();
            if (requiredHeight <= Height + 0.5)
            {
                return;
            }

            ResizeWindowBy(requiredHeight - Height);
        }
    }

    private double MeasureRequiredContentHeight()
    {
        var contentWidth = Math.Max(0, ActualWidth - MainBorder.Margin.Left - MainBorder.Margin.Right);
        MainBorder.Measure(new System.Windows.Size(contentWidth, double.PositiveInfinity));
        var requiredHeight = MainBorder.DesiredSize.Height;
        if (requiredHeight > 0)
        {
            return requiredHeight;
        }

        return ActualHeight > 0 ? ActualHeight : CompactHeight;
    }

    private void ResizeWindowBy(double delta)
    {
        var workArea = SystemParameters.WorkArea;
        var maxHeight = Math.Max(MinHeight, workArea.Height);
        var newHeight = Math.Clamp(Height + delta, MinHeight, maxHeight);
        if (delta > 0 && Top + newHeight > workArea.Bottom)
        {
            Top = Math.Max(workArea.Top, workArea.Bottom - newHeight);
        }

        Height = newHeight;
    }

    private void SyncSeparateFanControls()
    {
        SetChecked(ShowSeparateFansMenuItem, _showSeparateFans);
        SetChecked(_traySeparateFansItem, _showSeparateFans);
    }

    private void SyncMetricControls()
    {
        SetChecked(ShowPowerMenuItem, _showPower);
        SetChecked(ShowTemperatureMenuItem, _showTemperature);
        SetChecked(ShowFanMenuItem, _showFan);
        SetChecked(_trayPowerItem, _showPower);
        SetChecked(_trayTemperatureItem, _showTemperature);
        SetChecked(_trayFanItem, _showFan);
    }

    private static void SetChecked(System.Windows.Controls.MenuItem item, bool value)
    {
        if (item.IsChecked != value)
        {
            item.IsChecked = value;
        }
    }

    private static void SetChecked(Forms.ToolStripMenuItem? item, bool value)
    {
        if (item is not null && item.Checked != value)
        {
            item.Checked = value;
        }
    }

    private void SetClickThrough(bool enabled)
    {
        _clickThrough = enabled;
        ClickThroughMenuItem.IsChecked = enabled;
        if (_trayClickThroughItem is not null && _trayClickThroughItem.Checked != enabled)
        {
            _trayClickThroughItem.Checked = enabled;
        }

        ApplyExtendedWindowStyle();
    }

    private void SetHistoryVisible(bool visible)
    {
        if (_historyVisible == visible)
        {
            SyncHistoryControls(visible);
            return;
        }

        var rightEdge = Left + ActualWidth;
        _historyVisible = visible;
        HistoryPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible)
        {
            _widthBeforeHistory = ActualWidth > 0 ? ActualWidth : Width;
            _heightBeforeHistory = ActualHeight > 0 ? ActualHeight : Height;
            MinWidth = ExpandedMinWidth;
            MinHeight = ExpandedMinHeight;
            Width = Math.Max(_widthBeforeHistory.Value, ExpandedWidth);
            Height = Math.Max(_heightBeforeHistory.Value, ExpandedHeight);
        }
        else
        {
            MinWidth = CompactMinWidth;
            MinHeight = CompactMinHeight;
            Width = Math.Max(_widthBeforeHistory ?? CompactWidth, CompactMinWidth);
            Height = Math.Max(_heightBeforeHistory ?? CompactHeight, CompactMinHeight);
            _widthBeforeHistory = null;
            _heightBeforeHistory = null;
        }

        var workArea = SystemParameters.WorkArea;
        Left = Math.Clamp(rightEdge - Width, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
        Top = Math.Clamp(Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - Height));
        SyncHistoryControls(visible);

        if (visible)
        {
            var now = DateTimeOffset.UtcNow;
            HistoryChart.SetHistory(_sensorHistory.Snapshot(now), now);
        }
        else
        {
            GrowWindowToFitContent();
        }
    }

    private void SyncHistoryControls(bool visible)
    {
        if (HistoryToggleButton.IsChecked != visible)
        {
            HistoryToggleButton.IsChecked = visible;
        }

        if (HistoryMenuItem.IsChecked != visible)
        {
            HistoryMenuItem.IsChecked = visible;
        }

        if (_trayHistoryItem is not null && _trayHistoryItem.Checked != visible)
        {
            _trayHistoryItem.Checked = visible;
        }
    }

    private void SetRefreshInterval(int milliseconds)
    {
        _refreshInterval = TimeSpan.FromMilliseconds(milliseconds);
        RefreshHalfSecondMenuItem.IsChecked = milliseconds == 500;
        RefreshOneSecondMenuItem.IsChecked = milliseconds == 1000;
        RefreshTwoSecondsMenuItem.IsChecked = milliseconds == 2000;
    }

    private void ResetWindowPosition()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 24;
        Top = workArea.Top + 24;
    }

    private void ApplyExtendedWindowStyle()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(handle, ExtendedStyleIndex).ToInt64();
        style |= ToolWindowStyle | NoActivateStyle;
        if (_clickThrough)
        {
            style |= TransparentStyle;
        }
        else
        {
            style &= ~TransparentStyle;
        }

        SetWindowLongPtr(handle, ExtendedStyleIndex, new IntPtr(style));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr windowHandle, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr windowHandle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr windowHandle, int index, IntPtr newValue);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr windowHandle, int index, int newValue);

    private static IntPtr GetWindowLongPtr(IntPtr windowHandle, int index)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(windowHandle, index)
            : new IntPtr(GetWindowLong32(windowHandle, index));
    }

    private static void SetWindowLongPtr(IntPtr windowHandle, int index, IntPtr newValue)
    {
        if (IntPtr.Size == 8)
        {
            _ = SetWindowLongPtr64(windowHandle, index, newValue);
        }
        else
        {
            _ = SetWindowLong32(windowHandle, index, newValue.ToInt32());
        }
    }

    private enum DisplayMetric
    {
        Power,
        Temperature,
        Fan,
    }
}
