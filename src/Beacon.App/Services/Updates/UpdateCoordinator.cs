using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Beacon.App.ViewModels;
using Beacon.Core.Build;
using Beacon.Core.Updates;
using Beacon.Core.Utilities;

namespace Beacon.App.Services.Updates;

/// <summary>
/// 更新检查、下载与安装的界面状态。设置页和启动提示共用同一份状态。
/// </summary>
public sealed class UpdateCoordinator : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly HttpClient _http;
    private readonly UpdateDownloader _downloader;
    private readonly UpdateStateStore _stateStore;

    private UpdateCheckResult? _checkResult;
    private bool _isChecking;
    private bool _isDownloading;
    private bool _isInstalling;
    private bool _isPromptOpen;
    private bool _startupCheckStarted;
    private string _statusText = "尚未检查更新。";
    private string? _errorText;
    private double _progressPercent;
    private string _progressText = string.Empty;

    public UpdateCoordinator(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _http = HttpClients.CreateUpdateClient();
        _downloader = new UpdateDownloader(_http);
        _stateStore = new UpdateStateStore(context.Paths.UpdateDirectory);

        CheckCommand = new AsyncRelayCommand(
            CheckFromUiAsync,
            () => CanCheck);
        DownloadAndInstallCommand = new AsyncRelayCommand(
            DownloadAndInstallAsync,
            () => CanDownload);
        DismissPromptCommand = new RelayCommand(
            () => IsPromptOpen = false,
            () => CanDismissPrompt);
    }

    public string CurrentVersionText => BuildInfo.Version;

    public bool IsSupported => UpdateSupport.IsPortableExecutable;

    public bool ShowSupportHint => !IsSupported;

    public string SupportHint =>
        "当前是通过 dotnet 宿主运行的开发版本，检查更新可用，但不能自动替换和重启。";

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (SetProperty(ref _isChecking, value))
                NotifyBusyChanged();
        }
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        private set
        {
            if (SetProperty(ref _isDownloading, value))
                NotifyBusyChanged();
        }
    }

    public bool IsInstalling
    {
        get => _isInstalling;
        private set
        {
            if (SetProperty(ref _isInstalling, value))
                NotifyBusyChanged();
        }
    }

    public bool IsPromptOpen
    {
        get => _isPromptOpen;
        private set => SetProperty(ref _isPromptOpen, value);
    }

    public bool IsBusy => IsChecking || IsDownloading || IsInstalling;

    public bool CanCheck => !IsBusy;

    public bool CanDownload => HasAvailableUpdate && !IsBusy && IsSupported;

    public bool CanDismissPrompt => !IsDownloading && !IsInstalling;

    public bool HasAvailableUpdate => _checkResult?.IsUpdateAvailable == true;

    public string? LatestVersionText => _checkResult?.LatestVersion.ToString();

    public string? ReleaseNotes => string.IsNullOrWhiteSpace(_checkResult?.Notes)
        ? null
        : _checkResult.Notes.Trim();

    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);

    public string PromptVersionText => HasAvailableUpdate
        ? $"最新版本 {LatestVersionText}，当前版本 {CurrentVersionText}"
        : string.Empty;

    public string PromptMessage =>
        IsInstalling
            ? "下载完成，正在安装并重启启动器…"
            : IsDownloading
                ? ProgressText
                : "下载完成后会自动安装并重启启动器。";

    public bool ShowPromptProgress => IsDownloading || IsInstalling;

    public string DownloadButtonText =>
        IsInstalling ? "正在安装…" : IsDownloading ? "正在下载…" : "下载并更新";

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string? ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetProperty(ref _errorText, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public double ProgressPercent
    {
        get => _progressPercent;
        private set => SetProperty(ref _progressPercent, value);
    }

    public string ProgressText
    {
        get => _progressText;
        private set
        {
            if (SetProperty(ref _progressText, value))
                OnPropertyChanged(nameof(PromptMessage));
        }
    }

    public AsyncRelayCommand CheckCommand { get; }

    public AsyncRelayCommand DownloadAndInstallCommand { get; }

    public RelayCommand DismissPromptCommand { get; }

    /// <summary>主窗口打开后调用。三秒后静默检查，24 小时内只自动检查一次。</summary>
    public async Task CheckOnStartupAsync()
    {
        if (_startupCheckStarted)
            return;

        _startupCheckStarted = true;
        await Task.Delay(TimeSpan.FromSeconds(3));

        if (IsBusy || !_stateStore.ShouldAutoCheck(DateTimeOffset.UtcNow))
            return;

        await CheckCoreAsync(userInitiated: false);
    }

    private async Task CheckFromUiAsync()
    {
        if (IsBusy)
            return;

        IsPromptOpen = false;
        await CheckCoreAsync(userInitiated: true);
    }

    private async Task CheckCoreAsync(bool userInitiated)
    {
        IsChecking = true;
        ErrorText = null;
        StatusText = "正在检查更新…";

        try
        {
            var service = new UpdateService(
                _http,
                UpdateTrust.GetManifestUri(),
                UpdateTrust.PublicKeyBase64,
                BuildInfo.Version);

            var result = await service.CheckAsync();
            _checkResult = result;
            NotifyResultChanged();

            switch (result.Status)
            {
                case UpdateCheckStatus.Available:
                    StatusText = $"发现新版本 {result.LatestVersion}。";
                    if (!userInitiated)
                        IsPromptOpen = true;
                    break;
                case UpdateCheckStatus.NoCompatibleAsset:
                    StatusText = $"发现新版本 {result.LatestVersion}，但没有适用于当前平台的更新包。";
                    break;
                default:
                    StatusText = "当前已是最新版本。";
                    break;
            }

            SaveLastCheck();
        }
        catch (UpdateException ex)
        {
            StatusText = userInitiated ? "检查更新失败。" : _statusText;
            if (userInitiated)
                ErrorText = ex.Message;
            Log("检查更新失败：" + ex.Message);
        }
        catch (Exception ex)
        {
            StatusText = userInitiated ? "检查更新失败。" : _statusText;
            if (userInitiated)
                ErrorText = "检查更新失败，请稍后再试。";
            Log("检查更新异常：" + ex);
        }
        finally
        {
            IsChecking = false;
        }
    }

    private async Task DownloadAndInstallAsync()
    {
        if (_checkResult is not { IsUpdateAvailable: true, Asset: { } asset })
            return;

        if (!UpdateSupport.TryGetExecutablePath(out var targetExe))
        {
            ErrorText = "当前运行方式不支持自动安装更新。";
            return;
        }

        IsDownloading = true;
        IsPromptOpen = true;
        ErrorText = null;
        ProgressPercent = 0;
        ProgressText = "正在准备下载…";
        StatusText = "正在下载更新…";

        try
        {
            var version = _checkResult.LatestVersion.ToString();
            var destination = Path.Combine(
                _context.Paths.UpdateDirectory,
                version,
                $"BeaconLauncher-{version}-win-x64.exe");

            var progress = new Progress<UpdateDownloadProgress>(value =>
            {
                ProgressPercent = value.Fraction * 100;
                ProgressText =
                    $"{FormatBytes(value.BytesReceived)} / {FormatBytes(value.TotalBytes)}" +
                    $"（{value.Fraction:P0}）";
            });

            var downloaded = await _downloader.DownloadAsync(asset, destination, progress);

            ProgressPercent = 100;
            ProgressText = "下载完成，正在安装…";
            StatusText = "正在安装更新…";
            IsInstalling = true;

            // 留出一帧让提示界面显示“正在安装”。
            await Task.Delay(300);

            StartUpdater(targetExe, downloaded);
            ShutdownApplication();
        }
        catch (UpdateException ex)
        {
            ErrorText = ex.Message;
            StatusText = "更新失败。";
            Log("更新失败：" + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorText = "更新失败：" + ex.Message;
            StatusText = "更新失败。";
            Log("更新异常：" + ex);
        }
        catch (Exception ex) when (
            ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ErrorText = "无法启动更新程序：" + ex.Message;
            StatusText = "更新失败。";
            Log("启动更新程序失败：" + ex);
        }
        finally
        {
            IsDownloading = false;
            IsInstalling = false;
        }
    }

    private void StartUpdater(string targetExe, string downloaded)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = targetExe,
            WorkingDirectory = Path.GetDirectoryName(targetExe) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add(UpdateApplier.Verb);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(targetExe);
        startInfo.ArgumentList.Add(downloaded);
        startInfo.ArgumentList.Add(Path.Combine(_context.Paths.LogsDirectory, "update.log"));

        Process.Start(startInfo);
    }

    private static void ShutdownApplication()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
            return;
        }

        throw new UpdateException("无法关闭当前启动器以完成更新。");
    }

    private void SaveLastCheck()
    {
        try
        {
            _stateStore.Save(new UpdateState { LastCheckUtc = DateTimeOffset.UtcNow });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log("保存更新检查状态失败：" + ex.Message);
        }
    }

    private void NotifyResultChanged()
    {
        OnPropertyChanged(nameof(HasAvailableUpdate));
        OnPropertyChanged(nameof(LatestVersionText));
        OnPropertyChanged(nameof(ReleaseNotes));
        OnPropertyChanged(nameof(HasReleaseNotes));
        OnPropertyChanged(nameof(PromptVersionText));
        NotifyBusyChanged();
    }

    private void NotifyBusyChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanDismissPrompt));
        OnPropertyChanged(nameof(PromptMessage));
        OnPropertyChanged(nameof(ShowPromptProgress));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(SupportHint));

        CheckCommand.RaiseCanExecuteChanged();
        DownloadAndInstallCommand.RaiseCanExecuteChanged();
        DismissPromptCommand.RaiseCanExecuteChanged();
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1024L * 1024
            ? $"{bytes / 1024d / 1024d:0.0} MB"
            : bytes >= 1024
                ? $"{bytes / 1024d:0.0} KB"
                : $"{bytes} B";

    private void Log(string message)
    {
        try
        {
            var path = Path.Combine(_context.Paths.LogsDirectory, "update.log");
            Directory.CreateDirectory(_context.Paths.LogsDirectory);
            File.AppendAllText(
                path,
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 日志失败不能影响界面。
        }
    }
}
