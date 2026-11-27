using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Beacon.App.Features.Download;
using Beacon.App.Features.Home;
using Beacon.App.Features.Instance;
using Beacon.App.Features.More;
using Beacon.App.Features.Settings;
using Beacon.App.Services;
using Beacon.App.Services.Updates;

namespace Beacon.App.ViewModels;

public enum NavSection
{
    Home,
    Instance,
    Download,
    More,
    Settings,
}

public sealed class MainWindowViewModel : ObservableObject
{
    private UserControl _currentPage;

    public MainWindowViewModel(LauncherContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Updates = context.Updates;
        HomePageViewModel = new HomePageViewModel(context);
        HomePage = new HomePage { DataContext = HomePageViewModel };
        DownloadPageViewModel = new DownloadPageViewModel(context);
        DownloadPage = new DownloadPage { DataContext = DownloadPageViewModel };
        InstancePage = new InstancePage();
        MorePage = new MorePage();
        SettingsPageViewModel = new SettingsPageViewModel(context);
        SettingsPage = new SettingsPage { DataContext = SettingsPageViewModel };
        _currentPage = HomePage;
    }

    public UpdateCoordinator Updates { get; }
    public HomePageViewModel HomePageViewModel { get; }
    public HomePage HomePage { get; }
    public DownloadPageViewModel DownloadPageViewModel { get; }
    public InstancePage InstancePage { get; }
    public DownloadPage DownloadPage { get; }
    public MorePage MorePage { get; }
    public SettingsPageViewModel SettingsPageViewModel { get; }
    public SettingsPage SettingsPage { get; }

    public UserControl CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (ReferenceEquals(_currentPage, value))
                return;

            _currentPage = value;
            OnPropertyChanged();
        }
    }

    public void Navigate(NavSection section)
    {
        CurrentPage = section switch
        {
            NavSection.Home => HomePage,
            NavSection.Instance => InstancePage,
            NavSection.Download => DownloadPage,
            NavSection.More => MorePage,
            NavSection.Settings => SettingsPage,
            _ => HomePage,
        };
    }

}
