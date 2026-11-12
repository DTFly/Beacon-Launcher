using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Beacon.App.Services;
using Beacon.Core.Configuration;
using Beacon.Core.Java;

namespace Beacon.App.Views.Settings;

public partial class SettingsView : UserControl
{
    private static readonly IBrush NormalBrush = new SolidColorBrush(Color.Parse("#8A919C"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#B42318"));

    private readonly LauncherContext _context;
    private string _javaMode = "auto";
    private string _isolation = IsolationPolicy.Modded;
    private string _mirror = "auto";
    private bool _loaded;

    public SettingsView() : this(new LauncherContext())
    {
    }

    public SettingsView(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public void ShowSection(SettingsSection section)
    {
        LauncherSettingsPanel.IsVisible = section == SettingsSection.Launcher;
        InstanceSettingsPanel.IsVisible = section == SettingsSection.Instance;
        DownloadSettingsPanel.IsVisible = section == SettingsSection.Download;

        (SectionTitle.Text, SectionHint.Text) = section switch
        {
            SettingsSection.Instance => (
                "全局实例设置",
                "内存、JVM 参数、默认版本隔离策略和游戏窗口的默认值。"),
            SettingsSection.Download => (
                "下载设置",
                "修复缺失文件时使用的下载镜像。"),
            _ => (
                "启动器设置",
                "设置启动器使用的 Java。修改会保存到 Beacon 自己的配置目录，不影响其他程序。"),
        };
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_loaded)
            return;

        _loaded = true;

        try
        {
            LoadSettings();
        }
        catch (Exception ex)
        {
            SetStatus($"读取设置失败：{ex.Message}", isError: true);
        }
    }

    private void LoadSettings()
    {
        var settings = _context.Settings.Get();
        GlobalSettingsService.Normalize(settings);

        MinMemoryBox.Text = settings.MinMemoryMb.ToString(CultureInfo.InvariantCulture);
        MaxMemoryBox.Text = settings.MaxMemoryMb.ToString(CultureInfo.InvariantCulture);
        JavaPathBox.Text = settings.JavaPath ?? string.Empty;
        JvmArgsBox.Text = string.Join(Environment.NewLine, settings.JvmArgs);
        WindowWidthBox.Text = settings.WindowWidth.ToString(CultureInfo.InvariantCulture);
        WindowHeightBox.Text = settings.WindowHeight.ToString(CultureInfo.InvariantCulture);
        FullScreenCheck.IsChecked = settings.FullScreen;

        SetJavaMode(settings.JavaMode);
        SetIsolation(settings.IsolationMode);
        SetMirror(settings.Mirror);
    }

    private void OnJavaAutoClick(object? sender, RoutedEventArgs e)
        => SetJavaMode("auto");

    private void OnJavaManualClick(object? sender, RoutedEventArgs e)
        => SetJavaMode("manual");

    private void OnIsolationAlwaysClick(object? sender, RoutedEventArgs e)
        => SetIsolation(IsolationPolicy.Always);

    private void OnIsolationModdedClick(object? sender, RoutedEventArgs e)
        => SetIsolation(IsolationPolicy.Modded);

    private void OnIsolationNeverClick(object? sender, RoutedEventArgs e)
        => SetIsolation(IsolationPolicy.Never);

    private void OnMirrorAutoClick(object? sender, RoutedEventArgs e)
        => SetMirror("auto");

    private void OnMirrorOfficialClick(object? sender, RoutedEventArgs e)
        => SetMirror("official");

    private void OnMirrorBmclapiClick(object? sender, RoutedEventArgs e)
        => SetMirror("bmclapi");

    private void SetJavaMode(string mode)
    {
        _javaMode = GlobalSettingsService.NormalizeJavaMode(mode);
        SetToggle(JavaAutoButton, _javaMode == "auto");
        SetToggle(JavaManualButton, _javaMode == "manual");
        JavaModeHint.Text = _javaMode == "manual" ? "使用指定路径" : "自动选择兼容版本";
    }

    private void SetIsolation(string mode)
    {
        _isolation = GlobalSettingsService.NormalizeIsolationMode(mode);
        SetToggle(IsolationAlwaysButton, _isolation == IsolationPolicy.Always);
        SetToggle(IsolationModdedButton, _isolation == IsolationPolicy.Modded);
        SetToggle(IsolationNeverButton, _isolation == IsolationPolicy.Never);
        IsolationHint.Text = _isolation switch
        {
            IsolationPolicy.Always => "为所有新安装的实例自动开启版本隔离",
            IsolationPolicy.Never => "不自动为新安装的实例开启版本隔离",
            _ => "为可安装模组的实例自动开启版本隔离",
        };
    }

    private void SetMirror(string mirror)
    {
        _mirror = GlobalSettingsService.NormalizeMirror(mirror);
        SetToggle(MirrorAutoButton, _mirror == "auto");
        SetToggle(MirrorOfficialButton, _mirror == "official");
        SetToggle(MirrorBmclapiButton, _mirror == "bmclapi");
    }

    private static void SetToggle(Button button, bool selected)
    {
        if (selected)
            button.Classes.Add("selected");
        else
            button.Classes.Remove("selected");
    }

    private async void OnDetectJavaClick(object? sender, RoutedEventArgs e)
    {
        JavaStatusText.Text = "正在检测 Java...";
        try
        {
            var result = await Task.Run(() =>
                new JavaScanner(_context.Paths.RuntimeDirectory).Scan());

            JavaList.Children.Clear();
            foreach (var java in result.Javas)
                JavaList.Children.Add(CreateJavaRow(java));

            JavaListHost.IsVisible = result.Javas.Count > 0;
            JavaStatusText.Text = result.Javas.Count == 0
                ? result.Warnings.FirstOrDefault() ?? "没有检测到 Java。"
                : $"检测到 {result.Javas.Count} 个 Java，点击一项填入路径。";
        }
        catch (Exception ex)
        {
            JavaStatusText.Text = $"检测 Java 失败：{ex.Message}";
        }
    }

    private Button CreateJavaRow(JavaInfo java)
    {
        var title = new TextBlock
        {
            Text = java.DisplayName,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#1F2937")),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var path = new TextBlock
        {
            Text = $"{java.VersionString} · {java.Path}",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#8A919C")),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var content = new StackPanel
        {
            Spacing = 1,
            Children = { title, path },
        };

        var button = new Button
        {
            Content = content,
            Tag = java,
        };
        button.Classes.Add("dialog-row");
        button.Click += OnJavaRowClick;
        return button;
    }

    private void OnJavaRowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: JavaInfo java })
            return;

        JavaPathBox.Text = java.Path;
        SetJavaMode("manual");
        JavaStatusText.Text = $"已选择：{java.DisplayName}";
    }

    private async void OnBrowseJavaClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null)
                return;

            var results = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择 java.exe",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Java 可执行文件")
                    {
                        Patterns = ["java.exe"],
                    },
                ],
            });

            var path = results.Count > 0 ? results[0].TryGetLocalPath() : null;
            if (string.IsNullOrWhiteSpace(path))
                return;

            JavaPathBox.Text = path;
            SetJavaMode("manual");
            JavaStatusText.Text = "正在识别 Java...";

            var info = await Task.Run(() => JavaScanner.Probe(path, "手动选择"));
            if (info is null)
            {
                JavaStatusText.Text = "无法识别该文件为 Java。";
                return;
            }

            JavaPathBox.Text = info.Path;
            JavaStatusText.Text = $"已选择：{info.DisplayName} · {info.VersionString}";
        }
        catch (Exception ex)
        {
            JavaStatusText.Text = $"选择 Java 失败：{ex.Message}";
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var settings = new GlobalSettings
            {
                MinMemoryMb = ParseInt(MinMemoryBox.Text, "最小内存"),
                MaxMemoryMb = ParseInt(MaxMemoryBox.Text, "最大内存"),
                JavaMode = _javaMode,
                JavaPath = string.IsNullOrWhiteSpace(JavaPathBox.Text)
                    ? null
                    : JavaPathBox.Text.Trim(),
                JvmArgs = (JvmArgsBox.Text ?? string.Empty)
                    .Split(
                        ['\r', '\n'],
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToList(),
                IsolationMode = _isolation,
                Mirror = _mirror,
                WindowWidth = ParseInt(WindowWidthBox.Text, "窗口宽度"),
                WindowHeight = ParseInt(WindowHeightBox.Text, "窗口高度"),
                FullScreen = FullScreenCheck.IsChecked == true,
            };

            _context.Settings.Save(settings);
            SetStatus("设置已保存。");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    private static int ParseInt(string? text, string name)
    {
        if (!int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new SettingsException($"{name}必须是整数。");

        return value;
    }

    private void SetStatus(string message, bool isError = false)
    {
        StatusText.Text = message;
        StatusText.Foreground = isError ? ErrorBrush : NormalBrush;
    }
}
