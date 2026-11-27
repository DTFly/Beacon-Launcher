using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Labs.AnimatedImage;
using Avalonia.Threading;
using Beacon.App.Services;
using Beacon.App.Services.Icons;
using Beacon.App.ViewModels;
using Beacon.Core.Auth;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.App.Features.Home;

/// <summary>主页的账号、实例和启动状态。所有交互都留在主窗口内。</summary>
public sealed class HomePageViewModel : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly RelayCommand _startGameCommand;
    private readonly RelayCommand _closeGameCommand;
    private readonly RelayCommand _toggleAccountPanelCommand;
    private readonly RelayCommand _toggleInstancePanelCommand;
    private readonly RelayCommand _closeAccountPanelCommand;
    private readonly RelayCommand _closeInstancePanelCommand;
    private readonly RelayCommand _showAddAccountFormCommand;
    private readonly RelayCommand _showAccountListCommand;
    private readonly RelayCommand _openVerificationUriCommand;
    private readonly AsyncRelayCommand _addOfflineAccountCommand;
    private readonly AsyncRelayCommand _microsoftLoginCommand;
    private readonly List<RunningGame> _runningGames = [];

    private AccountEntry? _selectedAccount;
    private VersionSummary? _selectedInstance;
    private CancellationTokenSource? _microsoftCts;
    private bool _initialized;
    private bool _isInitializing = true;
    private bool _isSwitchingAccount;
    private bool _isAddingAccount;
    private bool _isMicrosoftLoginBusy;
    private bool _isAccountPanelOpen;
    private bool _isInstancePanelOpen;
    private bool _isAddAccountFormVisible;
    private bool _isAccountStatusError;
    private string _newOfflineName = string.Empty;
    private string _accountStatus = string.Empty;
    private string _microsoftStatus = string.Empty;
    private string _deviceCode = string.Empty;
    private string _verificationUri = string.Empty;
    private string? _errorMessage;

    public HomePageViewModel(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));

        _startGameCommand = new RelayCommand(() => _ = StartGameAsync(), CanStartGame);
        _closeGameCommand = new RelayCommand(CloseGame, CanCloseGame);
        _toggleAccountPanelCommand = new RelayCommand(ToggleAccountPanel, CanToggleAccountPanel);
        _toggleInstancePanelCommand = new RelayCommand(ToggleInstancePanel, CanToggleInstancePanel);
        _closeAccountPanelCommand = new RelayCommand(CloseAccountPanel);
        _closeInstancePanelCommand = new RelayCommand(CloseInstancePanel);
        _showAddAccountFormCommand = new RelayCommand(ShowAddAccountForm);
        _showAccountListCommand = new RelayCommand(ReturnToAccountList, () => HasAccounts);
        _openVerificationUriCommand = new RelayCommand(OpenVerificationUri, () => HasVerificationUri);
        _addOfflineAccountCommand = new AsyncRelayCommand(AddOfflineAccountAsync, CanAddOfflineAccount);
        _microsoftLoginCommand = new AsyncRelayCommand(MicrosoftLoginAsync, CanMicrosoftLogin);

        Accounts.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasAccounts));
            OnPropertyChanged(nameof(ShowAccountList));
            RefreshCommands();
        };
        Instances.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasInstances));
            OnPropertyChanged(nameof(HasInstance));
            OnPropertyChanged(nameof(InstanceName));
            OnPropertyChanged(nameof(LaunchHint));
            OnPropertyChanged(nameof(HasLaunchHint));
            RefreshCommands();
        };
    }

    public ObservableCollection<AccountItem> Accounts { get; } = [];

    public ObservableCollection<InstanceItem> Instances { get; } = [];

    public ICommand StartGameCommand => _startGameCommand;

    public ICommand CloseGameCommand => _closeGameCommand;

    public ICommand ToggleAccountPanelCommand => _toggleAccountPanelCommand;

    public ICommand ToggleInstancePanelCommand => _toggleInstancePanelCommand;

    public ICommand CloseAccountPanelCommand => _closeAccountPanelCommand;

    public ICommand CloseInstancePanelCommand => _closeInstancePanelCommand;

    public ICommand ShowAddAccountFormCommand => _showAddAccountFormCommand;

    public ICommand ShowAccountListCommand => _showAccountListCommand;

    public ICommand OpenVerificationUriCommand => _openVerificationUriCommand;

    public ICommand AddOfflineAccountCommand => _addOfflineAccountCommand;

    public ICommand MicrosoftLoginCommand => _microsoftLoginCommand;

    public bool IsInitializing
    {
        get => _isInitializing;
        private set
        {
            if (_isInitializing == value)
                return;

            _isInitializing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAccountBusy));
            NotifyAccountPresentation();
            RefreshCommands();
        }
    }

    public bool IsSwitchingAccount
    {
        get => _isSwitchingAccount;
        private set
        {
            if (_isSwitchingAccount == value)
                return;

            _isSwitchingAccount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAccountBusy));
            NotifyAccountPresentation();
            RefreshCommands();
        }
    }

    public bool IsAddingAccount
    {
        get => _isAddingAccount;
        private set
        {
            if (_isAddingAccount == value)
                return;

            _isAddingAccount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAccountBusy));
            NotifyAccountPresentation();
            RefreshCommands();
        }
    }

    public bool IsMicrosoftLoginBusy
    {
        get => _isMicrosoftLoginBusy;
        private set
        {
            if (_isMicrosoftLoginBusy == value)
                return;

            _isMicrosoftLoginBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAccountBusy));
            NotifyAccountPresentation();
            RefreshCommands();
        }
    }

    public bool IsAccountBusy =>
        IsInitializing || IsSwitchingAccount || IsAddingAccount || IsMicrosoftLoginBusy;

    public bool IsLaunching => _runningGames.Any(game => !game.Started && !game.Finished);

    public bool IsGameRunning => _runningGames.Any(game => game.Started && !game.Finished);

    public bool IsClosingGame =>
        _runningGames.Any(game => game.Started && !game.Finished && game.StopRequested);

    public bool HasAccount => _selectedAccount is not null;

    public string AccountName => _selectedAccount?.Name ?? string.Empty;

    public string AccountInitial => AccountDisplayText.Initial(AccountName);

    public string AccountTypeLabel => _selectedAccount is null
        ? string.Empty
        : AccountService.IsMicrosoft(_selectedAccount)
            ? "微软"
            : string.Equals(_selectedAccount.Type, "offline", StringComparison.OrdinalIgnoreCase)
                ? "离线"
                : "第三方";

    public bool ShowAccountContent => HasAccount && !IsAccountBusy;

    public bool ShowAddAccountPrompt => !HasAccount && !IsAccountBusy;

    public bool ShowAccountLoading => IsAccountBusy;

    public string AccountLoadingText => IsInitializing ? "正在读取…" : "切换中…";

    public bool HasInstance => _selectedInstance is not null;

    public string InstanceName => _selectedInstance?.FolderName ?? "未选择实例";

    public bool HasInstances => Instances.Count > 0;

    public bool HasAccounts => Accounts.Count > 0;

    public bool IsAccountPanelOpen
    {
        get => _isAccountPanelOpen;
        private set
        {
            if (_isAccountPanelOpen == value)
                return;

            _isAccountPanelOpen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowAccountList));
        }
    }

    public bool IsInstancePanelOpen
    {
        get => _isInstancePanelOpen;
        private set
        {
            if (_isInstancePanelOpen == value)
                return;

            _isInstancePanelOpen = value;
            OnPropertyChanged();

            foreach (var item in Instances)
                item.IsIconPlaying = value;
        }
    }

    public bool IsAddAccountFormVisible
    {
        get => _isAddAccountFormVisible;
        private set
        {
            if (_isAddAccountFormVisible == value)
                return;

            _isAddAccountFormVisible = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowAccountList));
            RefreshCommands();
        }
    }

    public bool ShowAccountList => IsAccountPanelOpen && !IsAddAccountFormVisible;

    public bool NewOfflineNameIsEmpty => string.IsNullOrWhiteSpace(_newOfflineName);

    public string NewOfflineName
    {
        get => _newOfflineName;
        set
        {
            if (_newOfflineName == value)
                return;

            _newOfflineName = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NewOfflineNameIsEmpty));
            _addOfflineAccountCommand.RaiseCanExecuteChanged();
        }
    }

    public string AccountStatus
    {
        get => _accountStatus;
        private set
        {
            if (_accountStatus == value)
                return;

            _accountStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasAccountStatus));
        }
    }

    public bool HasAccountStatus => !string.IsNullOrWhiteSpace(AccountStatus);

    public bool IsAccountStatusError
    {
        get => _isAccountStatusError;
        private set
        {
            if (_isAccountStatusError == value)
                return;

            _isAccountStatusError = value;
            OnPropertyChanged();
        }
    }

    public bool MicrosoftConfigured => _context.Microsoft.IsConfigured;

    public bool MicrosoftUnavailable => !MicrosoftConfigured;

    public bool HasDeviceCode => !string.IsNullOrWhiteSpace(_deviceCode);

    public string DeviceCode
    {
        get => _deviceCode;
        private set
        {
            if (_deviceCode == value)
                return;

            _deviceCode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasDeviceCode));
            RefreshCommands();
        }
    }

    public bool HasVerificationUri => !string.IsNullOrWhiteSpace(_verificationUri);

    public string VerificationUri
    {
        get => _verificationUri;
        private set
        {
            if (_verificationUri == value)
                return;

            _verificationUri = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasVerificationUri));
            RefreshCommands();
        }
    }

    public string MicrosoftStatus
    {
        get => _microsoftStatus;
        private set
        {
            if (_microsoftStatus == value)
                return;

            _microsoftStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasMicrosoftStatus));
        }
    }

    public bool HasMicrosoftStatus => !string.IsNullOrWhiteSpace(MicrosoftStatus);

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (_errorMessage == value)
                return;

            _errorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string LaunchButtonText => IsLaunching ? "启动中" : "开始游戏";

    public bool ShowLaunchLoading => IsLaunching;

    public bool ShowCloseGameButton => IsGameRunning;

    public string LaunchHint
    {
        get
        {
            if (IsLaunching)
                return string.Empty;

            if (IsInitializing)
                return "正在读取…";

            if (IsSwitchingAccount)
                return "正在切换账号…";

            if (IsAddingAccount || IsMicrosoftLoginBusy)
                return "正在处理账号…";

            if (!HasAccount)
                return "请先添加账号";

            if (!HasInstance)
                return "请先选择实例";

            return string.Empty;
        }
    }

    public bool HasLaunchHint => !string.IsNullOrEmpty(LaunchHint);

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;

        _initialized = true;

        try
        {
            await _context.InitializeAsync();

            var accounts = await Task.Run(() => _context.Accounts.GetAccounts());
            _selectedAccount = _context.SelectedAccount ?? accounts.FirstOrDefault();
            RebuildAccounts(accounts);

            await LoadInstancesAsync();
            RaiseAccountProperties();
            RaiseInstanceProperties();
        }
        catch (Exception ex)
        {
            ErrorMessage = ToSingleLine($"读取启动器状态失败：{ex.Message}");
        }
        finally
        {
            IsInitializing = false;
        }
    }

    private async Task LoadInstancesAsync()
    {
        Instances.Clear();
        _selectedInstance = null;

        var folder = _context.SelectedFolder;
        if (folder is null)
        {
            RaiseInstanceProperties();
            return;
        }

        var versions = await Task.Run(() => _context.Instances.List(folder));
        var selectedName = _context.SelectedVersion?.FolderName;

        _selectedInstance = versions.FirstOrDefault(version =>
                               string.Equals(version.FolderName, selectedName, StringComparison.OrdinalIgnoreCase))
                           ?? versions.FirstOrDefault();
        RebuildInstances(versions);

        if (_selectedInstance is not null &&
            !string.Equals(_selectedInstance.FolderName, selectedName, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                _context.ApplySelection(folder, _selectedInstance);
            }
            catch (Exception ex)
            {
                ErrorMessage = ToSingleLine($"保存实例选择失败：{ex.Message}");
            }
        }

        RaiseInstanceProperties();
    }

    private void RebuildAccounts(IReadOnlyList<AccountEntry> accounts)
    {
        Accounts.Clear();

        foreach (var account in accounts)
        {
            Accounts.Add(new AccountItem(
                account,
                account.Id == _selectedAccount?.Id,
                SelectAccountAsync));
        }
    }

    private void RebuildInstances(IReadOnlyList<VersionSummary> versions)
    {
        Instances.Clear();

        foreach (var version in versions)
        {
            Instances.Add(new InstanceItem(
                version,
                string.Equals(version.FolderName, _selectedInstance?.FolderName, StringComparison.OrdinalIgnoreCase),
                SelectInstance)
            {
                IsIconPlaying = IsInstancePanelOpen,
            });
        }
    }

    private async Task SelectAccountAsync(AccountItem item)
    {
        if (IsAccountBusy || IsLaunching)
            return;

        if (_selectedAccount?.Id == item.Account.Id)
        {
            CloseAccountPanel();
            return;
        }

        IsSwitchingAccount = true;
        AccountStatus = string.Empty;
        IsAccountStatusError = false;

        try
        {
            // 让账号卡片的轻量加载态至少完成一次可见绘制。
            await Task.WhenAll(
                Task.Run(() => _context.ApplyAccount(item.Account)),
                Task.Delay(120));

            _context.RefreshAccount();
            _selectedAccount = _context.SelectedAccount ?? item.Account;
            UpdateAccountSelection();
            RaiseAccountProperties();
            ErrorMessage = null;
            CloseAccountPanel();
        }
        catch (Exception ex)
        {
            AccountStatus = $"切换账号失败：{ex.Message}";
            IsAccountStatusError = true;
        }
        finally
        {
            IsSwitchingAccount = false;
        }
    }

    private void SelectInstance(InstanceItem item)
    {
        if (IsAccountBusy || IsLaunching)
            return;

        if (string.Equals(_selectedInstance?.FolderName, item.Version.FolderName, StringComparison.OrdinalIgnoreCase))
        {
            CloseInstancePanel();
            return;
        }

        var folder = _context.SelectedFolder;
        if (folder is null)
            return;

        try
        {
            _context.ApplySelection(folder, item.Version);
            _selectedInstance = item.Version;
            UpdateInstanceSelection();
            RaiseInstanceProperties();
            ErrorMessage = null;
            CloseInstancePanel();
        }
        catch (Exception ex)
        {
            ErrorMessage = ToSingleLine($"切换实例失败：{ex.Message}");
        }
    }

    private async Task StartGameAsync()
    {
        if (!CanStartGame())
            return;

        var account = _selectedAccount;
        var instance = _selectedInstance;
        var folder = _context.SelectedFolder;
        if (account is null || instance is null || folder is null)
            return;

        ErrorMessage = null;
        CloseAccountPanel();
        CloseInstancePanel();

        var game = new RunningGame();
        _runningGames.Add(game);
        RefreshRunningState();

        try
        {
            LaunchSession session;
            if (AccountService.IsMicrosoft(account))
            {
                session = await _context.Microsoft.RefreshSessionAsync(account);
                _context.RefreshAccount();
                SyncSelectedAccount();
            }
            else
            {
                session = AccountService.CreateSession(account);
            }

            var options = new LaunchOptions(
                AccountIdOrName: account.Id.ToString("N"),
                Session: session);
            var plan = await Task.Run(() =>
                _context.PlanBuilder.Build(folder.Id, instance.FolderName, options));

            var launcher = _context.GameLauncher;
            var result = await Task.Run(() =>
            {
                var logPath = launcher.CreateLogPath(plan);
                return launcher.LaunchAsync(
                    plan,
                    logPath,
                    output: null,
                    cancellationToken: game.Cancellation.Token,
                    onStarted: () => Dispatcher.UIThread.Post(() =>
                    {
                        game.Started = true;
                        RefreshRunningState();
                    }));
            });

            if (!result.Succeeded && !game.StopRequested)
            {
                ErrorMessage = result.CrashReportPath is null
                    ? $"游戏已退出（退出码 {result.ExitCode}）。"
                    : $"游戏发生崩溃（退出码 {result.ExitCode}）。";
            }
        }
        catch (OperationCanceledException)
        {
            if (!game.StopRequested)
                ErrorMessage = "启动已取消。";
        }
        catch (Exception ex)
        {
            ErrorMessage = ToSingleLine(ex.Message);
        }
        finally
        {
            game.Finished = true;
            _runningGames.Remove(game);
            game.Cancellation.Dispose();
            RefreshRunningState();
        }
    }

    private void CloseGame()
    {
        var game = _runningGames.LastOrDefault(item =>
            item.Started && !item.Finished && !item.StopRequested);
        if (game is null)
            return;

        game.StopRequested = true;
        RefreshRunningState();

        try
        {
            game.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 游戏进程刚好在这时结束。
        }
    }

    private void ToggleAccountPanel()
    {
        if (IsAccountPanelOpen)
        {
            CloseAccountPanel();
            return;
        }

        CloseInstancePanel();
        IsAccountStatusError = false;
        AccountStatus = string.Empty;
        MicrosoftStatus = string.Empty;
        DeviceCode = string.Empty;
        VerificationUri = string.Empty;

        ReloadAccountsFromDisk();

        IsAddAccountFormVisible = !HasAccount;
        IsAccountPanelOpen = true;
        OnPropertyChanged(nameof(ShowAccountList));
    }

    private void ReloadAccountsFromDisk()
    {
        try
        {
            var accounts = _context.Accounts.GetAccounts();
            _selectedAccount = accounts.FirstOrDefault(account => account.Id == _selectedAccount?.Id)
                               ?? _context.Accounts.GetSelected()
                               ?? accounts.FirstOrDefault();
            RebuildAccounts(accounts);
            RaiseAccountProperties();
        }
        catch (Exception ex)
        {
            AccountStatus = $"读取账号失败：{ex.Message}";
            IsAccountStatusError = true;
        }
    }

    private void ToggleInstancePanel()
    {
        if (IsInstancePanelOpen)
        {
            CloseInstancePanel();
            return;
        }

        CloseAccountPanel();
        IsInstancePanelOpen = true;
    }

    private void CloseAccountPanel()
    {
        _microsoftCts?.Cancel();
        IsAccountPanelOpen = false;
        IsAddAccountFormVisible = false;
        AccountStatus = string.Empty;
        IsAccountStatusError = false;
        OnPropertyChanged(nameof(ShowAccountList));
    }

    private void CloseInstancePanel()
    {
        if (!IsInstancePanelOpen)
            return;

        IsInstancePanelOpen = false;
    }

    private void ShowAddAccountForm()
    {
        AccountStatus = string.Empty;
        IsAccountStatusError = false;
        IsAddAccountFormVisible = true;
        OnPropertyChanged(nameof(ShowAccountList));
    }

    private void ReturnToAccountList()
    {
        IsAddAccountFormVisible = false;
        AccountStatus = string.Empty;
        IsAccountStatusError = false;
        OnPropertyChanged(nameof(ShowAccountList));
    }

    private async Task AddOfflineAccountAsync()
    {
        if (!CanAddOfflineAccount())
            return;

        IsAddingAccount = true;
        AccountStatus = string.Empty;
        IsAccountStatusError = false;

        try
        {
            var name = NewOfflineName;
            var account = await Task.Run(() => _context.Accounts.LoginOffline(name));
            _context.RefreshAccount();
            _selectedAccount = account;
            var accounts = await Task.Run(() => _context.Accounts.GetAccounts());
            RebuildAccounts(accounts);
            RaiseAccountProperties();
            NewOfflineName = string.Empty;
            ErrorMessage = null;
            CloseAccountPanel();
        }
        catch (Exception ex)
        {
            AccountStatus = ex.Message;
            IsAccountStatusError = true;
        }
        finally
        {
            IsAddingAccount = false;
        }
    }

    private async Task MicrosoftLoginAsync()
    {
        if (!CanMicrosoftLogin())
            return;

        if (!_context.Microsoft.IsConfigured)
        {
            AccountStatus = "微软登录未配置。";
            IsAccountStatusError = true;
            return;
        }

        _microsoftCts?.Cancel();
        _microsoftCts?.Dispose();
        _microsoftCts = new CancellationTokenSource();
        var cancellationToken = _microsoftCts.Token;

        IsMicrosoftLoginBusy = true;
        AccountStatus = string.Empty;
        IsAccountStatusError = false;
        DeviceCode = string.Empty;
        VerificationUri = string.Empty;
        MicrosoftStatus = "正在申请设备码…";

        try
        {
            var code = await _context.Microsoft.StartDeviceCodeAsync(cancellationToken);
            DeviceCode = code.UserCode;
            VerificationUri = code.VerificationUri;
            MicrosoftStatus = "请在浏览器中完成登录…";

            var progress = new Progress<string>(message => MicrosoftStatus = message);
            var account = await _context.Microsoft.LoginAsync(code, progress, cancellationToken);

            _context.RefreshAccount();
            _selectedAccount = account;
            var accounts = await Task.Run(() => _context.Accounts.GetAccounts());
            RebuildAccounts(accounts);
            RaiseAccountProperties();
            ErrorMessage = null;
            CloseAccountPanel();
        }
        catch (OperationCanceledException)
        {
            MicrosoftStatus = "已取消登录。";
        }
        catch (Exception ex)
        {
            AccountStatus = ex.Message;
            IsAccountStatusError = true;
            MicrosoftStatus = "登录失败，可重试。";
        }
        finally
        {
            IsMicrosoftLoginBusy = false;
            _microsoftCts?.Dispose();
            _microsoftCts = null;
        }
    }

    private void OpenVerificationUri()
    {
        if (!HasVerificationUri)
            return;

        if (ShellLauncher.TryOpenUrl(_verificationUri, out var error))
            return;

        AccountStatus = $"无法打开浏览器：{error}";
        IsAccountStatusError = true;
    }

    private void SyncSelectedAccount()
    {
        var selected = _context.SelectedAccount;
        if (selected is null)
            return;

        _selectedAccount = selected;
        UpdateAccountSelection();
        RaiseAccountProperties();
    }

    private void UpdateAccountSelection()
    {
        foreach (var item in Accounts)
            item.IsSelected = item.Account.Id == _selectedAccount?.Id;
    }

    private void UpdateInstanceSelection()
    {
        foreach (var item in Instances)
        {
            item.IsSelected = string.Equals(
                item.Version.FolderName,
                _selectedInstance?.FolderName,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    private bool CanStartGame() =>
        !IsInitializing &&
        !IsLaunching &&
        HasAccount &&
        HasInstance &&
        !IsAccountBusy;

    private bool CanCloseGame() => IsGameRunning && !IsClosingGame;

    private bool CanToggleAccountPanel() => !IsAccountBusy && !IsLaunching;

    private bool CanToggleInstancePanel() =>
        HasInstances && !IsAccountBusy && !IsLaunching;

    private bool CanAddOfflineAccount() =>
        IsAddAccountFormVisible &&
        !IsAccountBusy &&
        !string.IsNullOrWhiteSpace(NewOfflineName);

    private bool CanMicrosoftLogin() =>
        IsAddAccountFormVisible &&
        MicrosoftConfigured &&
        !IsAccountBusy;

    private void RefreshRunningState()
    {
        OnPropertyChanged(nameof(IsLaunching));
        OnPropertyChanged(nameof(IsGameRunning));
        OnPropertyChanged(nameof(IsClosingGame));
        OnPropertyChanged(nameof(LaunchButtonText));
        OnPropertyChanged(nameof(ShowLaunchLoading));
        OnPropertyChanged(nameof(ShowCloseGameButton));
        OnPropertyChanged(nameof(LaunchHint));
        OnPropertyChanged(nameof(HasLaunchHint));
        RefreshCommands();
    }

    private void NotifyAccountPresentation()
    {
        OnPropertyChanged(nameof(ShowAccountContent));
        OnPropertyChanged(nameof(ShowAddAccountPrompt));
        OnPropertyChanged(nameof(ShowAccountLoading));
        OnPropertyChanged(nameof(AccountLoadingText));
        OnPropertyChanged(nameof(LaunchHint));
        OnPropertyChanged(nameof(HasLaunchHint));
    }

    private void RaiseAccountProperties()
    {
        OnPropertyChanged(nameof(HasAccount));
        OnPropertyChanged(nameof(AccountName));
        OnPropertyChanged(nameof(AccountInitial));
        OnPropertyChanged(nameof(AccountTypeLabel));
        OnPropertyChanged(nameof(HasAccounts));
        NotifyAccountPresentation();
        RefreshCommands();
    }

    private void RaiseInstanceProperties()
    {
        OnPropertyChanged(nameof(HasInstance));
        OnPropertyChanged(nameof(InstanceName));
        OnPropertyChanged(nameof(HasInstances));
        OnPropertyChanged(nameof(LaunchHint));
        OnPropertyChanged(nameof(HasLaunchHint));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        _startGameCommand.RaiseCanExecuteChanged();
        _closeGameCommand.RaiseCanExecuteChanged();
        _toggleAccountPanelCommand.RaiseCanExecuteChanged();
        _toggleInstancePanelCommand.RaiseCanExecuteChanged();
        _addOfflineAccountCommand.RaiseCanExecuteChanged();
        _microsoftLoginCommand.RaiseCanExecuteChanged();
        _showAccountListCommand.RaiseCanExecuteChanged();
        _openVerificationUriCommand.RaiseCanExecuteChanged();
    }

    private static string ToSingleLine(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "启动失败。";

        var firstLine = message
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?
            .Trim();

        if (string.IsNullOrEmpty(firstLine))
            return "启动失败。";

        return firstLine.Length > 160
            ? firstLine[..160] + "…"
            : firstLine;
    }

    private sealed class RunningGame
    {
        public CancellationTokenSource Cancellation { get; } = new();

        public bool Started { get; set; }

        public bool Finished { get; set; }

        public bool StopRequested { get; set; }
    }
}

public sealed class AccountItem : ObservableObject
{
    private bool _isSelected;

    public AccountItem(AccountEntry account, bool isSelected, Func<AccountItem, Task> select)
    {
        Account = account ?? throw new ArgumentNullException(nameof(account));
        _isSelected = isSelected;
        SelectCommand = new AsyncRelayCommand(() => select(this));
    }

    public AccountEntry Account { get; }

    public string Name => Account.Name;

    public string TypeLabel => AccountService.IsMicrosoft(Account)
        ? "微软"
        : string.Equals(Account.Type, "offline", StringComparison.OrdinalIgnoreCase)
            ? "离线"
            : "第三方";

    public string Initial => AccountDisplayText.Initial(Name);

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public ICommand SelectCommand { get; }
}

internal static class AccountDisplayText
{
    public static string Initial(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed)
            ? "?"
            : StringInfo.GetNextTextElement(trimmed).ToUpperInvariant();
    }
}

public sealed class InstanceItem : ObservableObject
{
    private bool _isSelected;
    private bool _isIconPlaying;

    public InstanceItem(VersionSummary version, bool isSelected, Action<InstanceItem> select)
    {
        Version = version ?? throw new ArgumentNullException(nameof(version));
        Icon = AssetIconLoader.LoadLoader(version.Loader);
        _isSelected = isSelected;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public VersionSummary Version { get; }

    public IAnimatedBitmap? Icon { get; }

    public bool HasIcon => Icon is not null;

    /// <summary>实例列表在面板关闭时停止 GIF/WebP 动图，避免后台持续渲染。</summary>
    public bool IsIconPlaying
    {
        get => _isIconPlaying;
        set => SetProperty(ref _isIconPlaying, value);
    }

    public string Name => Version.FolderName;

    public string DetailText
    {
        get
        {
            var loader = Version.Format();
            return string.IsNullOrWhiteSpace(Version.BaseVersion)
                ? loader
                : $"{Version.BaseVersion} · {loader}";
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public ICommand SelectCommand { get; }
}
