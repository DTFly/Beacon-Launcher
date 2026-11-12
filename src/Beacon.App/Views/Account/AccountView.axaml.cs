using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Beacon.App.Services;
using Beacon.Core.Auth;

namespace Beacon.App.Views.Account;

public partial class AccountView : UserControl
{
    private static readonly IBrush NormalBrush = new SolidColorBrush(Color.Parse("#8A919C"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#B42318"));

    private readonly LauncherContext _context;
    private AccountEntry? _selected;
    private CancellationTokenSource? _microsoftCts;
    private string? _deviceUserCode;
    private string? _verificationUri;

    public AccountView() : this(new LauncherContext())
    {
    }

    public AccountView(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        InitializeComponent();
        Loaded += (_, _) => Reload();
        DetachedFromVisualTree += (_, _) => _microsoftCts?.Cancel();
    }

    public event EventHandler? CloseRequested;

    private void Reload()
    {
        var accounts = _context.Accounts.GetAccounts();
        _selected = _context.SelectedAccount ?? _context.Accounts.GetSelected();
        if (_selected is not null && accounts.All(account => account.Id != _selected.Id))
            _selected = accounts.FirstOrDefault();

        AccountList.Children.Clear();

        if (accounts.Count == 0)
        {
            AccountList.Children.Add(new TextBlock
            {
                Text = "还没有账号。输入用户名后点击添加，或使用微软登录。",
                Classes = { "dialog-hint" },
                Margin = new Avalonia.Thickness(10, 12, 0, 0),
            });
            return;
        }

        foreach (var account in accounts)
            AccountList.Children.Add(CreateAccountRow(account));
    }

    private Button CreateAccountRow(AccountEntry account)
    {
        var name = new TextBlock
        {
            Text = account.Name,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#1F2937")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var type = new TextBlock
        {
            Text = AccountService.IsMicrosoft(account) ? "微软" : "离线",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#8A919C")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { name, type },
        };

        var button = new Button
        {
            Content = content,
            Tag = account,
        };
        button.Classes.Add("dialog-row");
        if (account.Id == _selected?.Id)
            button.Classes.Add("selected");
        button.Click += OnAccountRowClick;
        return button;
    }

    private void OnAccountRowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountEntry account })
            return;

        try
        {
            _context.ApplyAccount(account);
            _selected = account;
            UpdateSelection();
            SetStatus($"已选择账号：{account.Name}");
        }
        catch (Exception ex)
        {
            SetStatus($"切换账号失败：{ex.Message}", isError: true);
        }
    }

    private void UpdateSelection()
    {
        foreach (var button in AccountList.Children.OfType<Button>())
        {
            if (button.Tag is AccountEntry account && account.Id == _selected?.Id)
                button.Classes.Add("selected");
            else
                button.Classes.Remove("selected");
        }
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var account = _context.Accounts.LoginOffline(NameBox.Text ?? string.Empty);
            _context.RefreshAccount();
            NameBox.Text = string.Empty;
            Reload();
            SetStatus($"已添加离线账号：{account.Name}");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    private async void OnMicrosoftLoginClick(object? sender, RoutedEventArgs e)
    {
        if (_microsoftCts is not null)
            return;

        if (!_context.Microsoft.IsConfigured)
        {
            SetStatus("微软登录不可用。", isError: true);
            return;
        }

        _microsoftCts = new CancellationTokenSource();
        var cancellationToken = _microsoftCts.Token;
        MicrosoftLoginButton.IsEnabled = false;
        MicrosoftPanel.IsVisible = true;
        DeviceCodeText.Text = "...";
        DeviceCodeUrlText.Text = string.Empty;
        MicrosoftStatusText.Text = "正在申请设备码...";
        SetStatus("正在申请微软设备码...");

        try
        {
            var code = await _context.Microsoft.StartDeviceCodeAsync(cancellationToken);
            _deviceUserCode = code.UserCode;
            _verificationUri = code.VerificationUri;
            DeviceCodeText.Text = code.UserCode;
            DeviceCodeUrlText.Text = $"验证地址：{code.VerificationUri}";
            MicrosoftStatusText.Text = "等待浏览器授权...";
            SetStatus("请在浏览器中完成微软登录。");

            var progress = new Progress<string>(message => MicrosoftStatusText.Text = message);
            var account = await _context.Microsoft.LoginAsync(code, progress, cancellationToken);

            _context.RefreshAccount();
            _selected = account;
            Reload();
            MicrosoftPanel.IsVisible = false;
            SetStatus($"微软登录成功：{account.Name}");
        }
        catch (OperationCanceledException)
        {
            MicrosoftPanel.IsVisible = false;
            SetStatus("已取消微软登录。");
        }
        catch (Exception ex)
        {
            MicrosoftStatusText.Text = "登录失败。可以点击“微软登录”重试。";
            SetStatus(ex.Message, isError: true);
        }
        finally
        {
            _microsoftCts.Dispose();
            _microsoftCts = null;
            MicrosoftLoginButton.IsEnabled = true;
        }
    }

    private void OnCancelMicrosoftClick(object? sender, RoutedEventArgs e)
        => _microsoftCts?.Cancel();

    private async void OnCopyDeviceCodeClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_deviceUserCode))
            return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            SetStatus("无法访问剪贴板。", isError: true);
            return;
        }

        await clipboard.SetTextAsync(_deviceUserCode);
        SetStatus($"已复制设备码：{_deviceUserCode}");
    }

    private void OnOpenDevicePageClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_verificationUri))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(_verificationUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus($"无法打开浏览器：{ex.Message}", isError: true);
        }
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (_selected is null)
        {
            SetStatus("请先选择一个账号。", isError: true);
            return;
        }

        try
        {
            var name = _selected.Name;
            var id = _selected.Id;
            _context.Accounts.Remove(id.ToString("N"));
            _context.MicrosoftTokens.Remove(id);
            _context.RefreshAccount();
            _selected = null;
            Reload();
            SetStatus($"已删除账号：{name}");
        }
        catch (Exception ex)
        {
            SetStatus($"删除账号失败：{ex.Message}", isError: true);
        }
    }

    private void OnDoneClick(object? sender, RoutedEventArgs e)
    {
        _microsoftCts?.Cancel();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SetStatus(string message, bool isError = false)
    {
        StatusText.Text = message;
        StatusText.Foreground = isError ? ErrorBrush : NormalBrush;
    }
}
