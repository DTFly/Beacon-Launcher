using System;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Beacon.App.Features.Home;

public partial class HomePage : UserControl
{
    private bool _initialized;

    public HomePage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;

        if (DataContext is HomePageViewModel viewModel)
            await viewModel.InitializeAsync();
    }
}
