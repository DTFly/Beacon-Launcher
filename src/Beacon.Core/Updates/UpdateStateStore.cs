using System.Text.Json;
using Beacon.Core.Utilities;

namespace Beacon.Core.Updates;

public sealed class UpdateState
{
    public DateTimeOffset? LastCheckUtc { get; set; }
}

/// <summary>自动检查的节流状态，和用户配置分开存放。</summary>
public sealed class UpdateStateStore
{
    public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);

    private readonly string _path;

    public UpdateStateStore(string updateDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(updateDirectory);
        _path = Path.Combine(updateDirectory, "state.json");
    }

    public bool ShouldAutoCheck(DateTimeOffset now)
    {
        var last = Load().LastCheckUtc;
        if (last is null)
            return true;

        var elapsed = now - last.Value;
        return elapsed < TimeSpan.Zero || elapsed >= AutoCheckInterval;
    }

    public UpdateState Load()
    {
        try
        {
            if (!File.Exists(_path))
                return new UpdateState();

            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize(json, UpdateJsonContext.Default.UpdateState)
                ?? new UpdateState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new UpdateState();
        }
    }

    public void Save(UpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var json = JsonSerializer.Serialize(state, UpdateJsonContext.Default.UpdateState);
        AtomicFile.WriteAllText(_path, json);
    }
}
