using System.Text.Json;
using System.Text.Json.Serialization;
using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace DormHub.Infrastructure.Caching;

/// <summary>
/// Caches vacant room listings in <see cref="IDistributedCache"/> (Redis in production,
/// in-memory fallback when Redis is not configured). Uses a version key so invalidation
/// clears all per-building slices atomically without scanning Redis keys.
/// </summary>
public class VacantRoomCache : IVacantRoomCache
{
    private const string VersionKey = "dormhub:vacant-rooms:version";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VersionTtl = TimeSpan.FromHours(12);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IDistributedCache _cache;
    private readonly ILogger<VacantRoomCache> _logger;
    private readonly IClock? _clock;

    public VacantRoomCache(IDistributedCache cache, ILogger<VacantRoomCache> logger, IClock? clock = null)
    {
        _cache = cache;
        _logger = logger;
        _clock = clock;
    }

    private string CurrentVietnamDateKey =>
        (_clock?.Today ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7))).ToString("yyyyMMdd");

    public async Task<List<RoomDto>?> GetAsync(Guid? buildingId, CancellationToken ct = default)
    {
        try
        {
            var version = await GetVersionAsync(ct);
            if (string.IsNullOrEmpty(version))
                return null;
            var json = await _cache.GetStringAsync(BuildKey(version, buildingId), ct);
            if (string.IsNullOrEmpty(json))
                return null;

            return JsonSerializer.Deserialize<List<RoomDto>>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vacant room cache read failed; falling back to database.");
            return null;
        }
    }

    public async Task SetAsync(Guid? buildingId, List<RoomDto> rooms, CancellationToken ct = default) =>
        await SetWithVersionAsync(buildingId, await GetVersionAsync(ct), rooms, ct);

    public async Task<string?> GetVersionAsync(CancellationToken ct = default)
    {
        try
        {
            var version = await _cache.GetStringAsync(VersionKey, ct);
            if (!string.IsNullOrEmpty(version))
                return version;

            version = Guid.NewGuid().ToString("N");
            await _cache.SetStringAsync(
                VersionKey,
                version,
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = VersionTtl },
                ct);
            return version;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vacant room cache version read failed; falling back to database.");
            return null;
        }
    }

    public async Task SetWithVersionAsync(Guid? buildingId, string? version, List<RoomDto> rooms, CancellationToken ct = default)
    {
        try
        {
            var effectiveVersion = string.IsNullOrEmpty(version) ? await GetVersionAsync(ct) : version;
            if (string.IsNullOrEmpty(effectiveVersion))
                return;

            var json = JsonSerializer.Serialize(rooms, JsonOptions);
            await _cache.SetStringAsync(
                BuildKey(effectiveVersion, buildingId),
                json,
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheTtl },
                ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vacant room cache write failed; continuing without cache.");
        }
    }

    public async Task InvalidateAsync(CancellationToken ct = default)
    {
        try
        {
            var newVersion = Guid.NewGuid().ToString("N");
            await _cache.SetStringAsync(
                VersionKey,
                newVersion,
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = VersionTtl },
                ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vacant room cache invalidation failed.");
        }
    }

    private string BuildKey(string version, Guid? buildingId) =>
        buildingId is null
            ? $"dormhub:vacant-rooms:{CurrentVietnamDateKey}:{version}:all"
            : $"dormhub:vacant-rooms:{CurrentVietnamDateKey}:{version}:{buildingId:N}";
}
