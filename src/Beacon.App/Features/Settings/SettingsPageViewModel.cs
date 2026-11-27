using System;
using Beacon.App.Services;
using Beacon.App.Services.Updates;

namespace Beacon.App.Features.Settings;

public sealed class SettingsPageViewModel
{
    public SettingsPageViewModel(LauncherContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Updates = context.Updates;
    }

    public UpdateCoordinator Updates { get; }
}
