using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Beacon.Core.Mods;

/// <summary>
/// Mod 元数据的内存 + 磁盘缓存。磁盘缓存可在启动器重启后继续使用。
/// </summary>
public sealed class ModCache
{
    private const int MaxMemoryEntries = 256;
    private const int MaxMemoryPayloadBytes = 512 * 1024;
    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web);

    private readonly string? _directory;
    private readonly ConcurrentDictionary<string, MemoryEntry> _memory =
        new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _diskGate = new(4, 4);

    public ModCache(string? directory = null)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return;

        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
        _ = Task.Run(PruneOldFiles);
    }

    public async Task<T?> GetAsync<T>(
        string key,
        CancellationToken cancellationToken = default)
        where T : class
    {
        var now = DateTimeOffset.UtcNow;
        if (_memory.TryGetValue(key, out var cached))
        {
            if (cached.ExpiresAt > now)
                return Deserialize<T>(cached.Payload);

            _memory.TryRemove(key, out _);
        }

        if (_directory is null)
            return null;

        var path = PathFor(key);
        try
        {
            if (!File.Exists(path))
                return null;

            await _diskGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var bytes = await File
                    .ReadAllBytesAsync(path, cancellationToken)
                    .ConfigureAwait(false);
                if (!TryReadEnvelope(bytes, out var expiresAt, out var payload) ||
                    expiresAt <= now)
                {
                    TryDelete(path);
                    return null;
                }

                if (payload.Length <= MaxMemoryPayloadBytes)
                {
                    _memory[key] = new MemoryEntry(expiresAt, payload);
                    TrimMemory();
                }

                return Deserialize<T>(payload);
            }
            finally
            {
                _diskGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task SetAsync<T>(
        string key,
        T value,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default)
        where T : class
    {
        if (lifetime <= TimeSpan.Zero)
            return;

        byte[] payload;
        try
        {
            payload = JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions);
        }
        catch
        {
            return;
        }

        var expiresAt = DateTimeOffset.UtcNow.Add(lifetime);
        if (payload.Length <= MaxMemoryPayloadBytes)
        {
            _memory[key] = new MemoryEntry(expiresAt, payload);
            TrimMemory();
        }

        if (_directory is null)
            return;

        var bytes = BuildEnvelope(expiresAt, payload);
        var path = PathFor(key);
        try
        {
            await _diskGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var temp = path + ".tmp";
                await File
                    .WriteAllBytesAsync(temp, bytes, cancellationToken)
                    .ConfigureAwait(false);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                _diskGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 缓存失败不影响正常请求。
        }
    }

    private static T? Deserialize<T>(byte[] payload) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, SerializerOptions);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] BuildEnvelope(DateTimeOffset expiresAt, byte[] payload)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("expiresAt", expiresAt.ToUnixTimeSeconds());
            writer.WriteBase64String("payload", payload);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static bool TryReadEnvelope(
        byte[] bytes,
        out DateTimeOffset expiresAt,
        out byte[] payload)
    {
        expiresAt = default;
        payload = [];
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (!root.TryGetProperty("expiresAt", out var expiresElement) ||
                !expiresElement.TryGetInt64(out var unixSeconds) ||
                !root.TryGetProperty("payload", out var payloadElement))
            {
                return false;
            }

            expiresAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            payload = payloadElement.GetBytesFromBase64();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private string PathFor(string key)
    {
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var prefix = new string(
            key.TakeWhile(char.IsLetterOrDigit).Take(12).ToArray());
        if (prefix.Length == 0)
            prefix = "cache";
        return Path.Combine(_directory!, prefix + "-" + hash + ".json");
    }

    private void TrimMemory()
    {
        if (_memory.Count <= MaxMemoryEntries)
            return;

        var now = DateTimeOffset.UtcNow;
        foreach (var pair in _memory)
        {
            if (pair.Value.ExpiresAt <= now)
                _memory.TryRemove(pair.Key, out _);
        }

        if (_memory.Count <= MaxMemoryEntries)
            return;

        foreach (var key in _memory.Keys.Take(_memory.Count - MaxMemoryEntries / 2))
            _memory.TryRemove(key, out _);
    }

    private void PruneOldFiles()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var path in Directory.EnumerateFiles(_directory!, "*.json"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(path) < cutoff)
                        File.Delete(path);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
        }
    }

    private sealed record MemoryEntry(DateTimeOffset ExpiresAt, byte[] Payload);
}
