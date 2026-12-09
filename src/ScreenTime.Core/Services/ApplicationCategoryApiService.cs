using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Tracking;

namespace ScreenTime.Core.Services;

public sealed class CategoryLookupResult
{
    public string? Category { get; init; }
    public string? Provider { get; init; }
    public string? Description { get; init; }
    public bool FromCache { get; init; }
    public bool Updated { get; init; }
    public bool HadNetworkError { get; init; }
    public bool Resolved => !string.IsNullOrWhiteSpace(Category) && !string.Equals(Category, AppCategories.Other, StringComparison.OrdinalIgnoreCase);
}

public sealed class BatchCategorizeResult
{
    public int LocalUpdatedCount { get; init; }
    public int ApiUpdatedCount { get; init; }
    public int CheckedCount { get; init; }
    public int UnresolvedCount { get; init; }
    public int NetworkErrorCount { get; init; }
    public int TotalUpdatedCount => LocalUpdatedCount + ApiUpdatedCount;
}

public sealed class CategoryResolvedEventArgs : EventArgs
{
    public required long ApplicationId { get; init; }
    public required string ExecutableName { get; init; }
    public required string Category { get; init; }
    public required string Provider { get; init; }
}

/// <summary>
/// Resolves application categories using free public APIs (Wikidata, Apple iTunes/App Store Search,
/// and Steam Store Search) with persistent SQLite caching, strict title matching, and offline resilience.
/// Only application names are sent; no usage metrics, paths, or window titles ever leave the machine.
/// </summary>
public sealed partial class ApplicationCategoryApiService : IDisposable
{
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromDays(7);

    private static readonly HashSet<string> GenericIgnoredTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup", "installer", "uninstall", "uninstaller", "updater", "update", "launcher",
        "helper", "host", "service", "bootstrapper", "runtime", "application", "app", "client",
        "windows", "system", "unknown", "crashhandler", "crashreporter", "webview", "rundll32"
    };

    private static readonly string[] NonSoftwareDisqualifiers =
    [
        "family name", "given name", "surname", "municipality", "commune in", "village in",
        "city in", "town in", "river in", "mountain", "politician", "actor", "actress",
        "singer", "musician", "footballer", "player born", "film directed", "television series",
        "tv series", "studio album", "song by", "novel by", "book by", "chemical compound",
        "genus of", "species of", "esports", "championship", "tournament", "league",
        "file format", "online course", "disambiguation", "wikimedia", "american band", "british band"
    ];

    private static readonly string[] SoftwareConfirmKeywords =
    [
        "software", "application", "program", "video game", "computer game", "game",
        "browser", "editor", "ide", "client", "utility", "tool", "player", "messenger",
        "messaging", "suite", "viewer", "reader", "manager", "emulator", "platform",
        "engine", "framework", "daw", "workstation", "synthesizer", "launcher", "store",
        "service", "app", "freeware", "open-source", "open source", "cross-platform",
        "microsoft windows", "desktop", "virtualization", "vpn", "antivirus"
    ];

    private static readonly string[] SpamGuidePrefixes =
    [
        "guide for ", "tips for ", "cheats for ", "walkthrough for ", "companion for ",
        "wallpapers for ", "mobile guide for ", "unofficial ", "fan app"
    ];

    private readonly ScreenTimeRepository _repository;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly IClock _clock;
    private readonly Action<string, Exception>? _onError;
    private readonly SemaphoreSlim _concurrencyGate = new(3, 3);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private int _disposed;

    public event EventHandler<CategoryResolvedEventArgs>? CategoryResolved;

    public ApplicationCategoryApiService(
        ScreenTimeRepository repository,
        HttpClient? httpClient = null,
        IClock? clock = null,
        Action<string, Exception>? onError = null)
    {
        _repository = repository;
        _clock = clock ?? new SystemClock();
        _onError = onError;

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ScreenTime", "1.4"));
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            _ownsHttpClient = true;
        }
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public async Task<CategoryLookupResult> LookupCategoryAsync(
        string executableName,
        string? displayName,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        if (IsDisposed)
        {
            return new CategoryLookupResult();
        }

        var normExe = ScreenTimeRepository.NormalizeExecutable(executableName);
        if (!forceRefresh)
        {
            var cached = _repository.GetCategoryLookupCache(normExe);
            if (cached is not null)
            {
                if (!string.IsNullOrWhiteSpace(cached.ResolvedCategory))
                {
                    return new CategoryLookupResult
                    {
                        Category = AppCategories.Normalize(cached.ResolvedCategory),
                        Provider = cached.Provider ?? "Cache",
                        Description = cached.Description,
                        FromCache = true
                    };
                }

                if ((_clock.UtcNow - cached.CheckedUtc) < NegativeCacheTtl)
                {
                    return new CategoryLookupResult
                    {
                        Provider = cached.Provider,
                        Description = cached.Description,
                        FromCache = true
                    };
                }
            }
        }

        var query = BuildSearchQuery(normExe, displayName);
        if (string.IsNullOrWhiteSpace(query))
        {
            return new CategoryLookupResult();
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
        var linkedToken = linkedCts.Token;

        var gateAcquired = false;
        try
        {
            await _concurrencyGate.WaitAsync(linkedToken).ConfigureAwait(false);
            gateAcquired = true;

            bool anyProviderFailed = false;

            // 1. Primary: Wikidata Entity Search API (best breadth for Windows desktop apps & games)
            var wd = await QueryWikidataAsync(query, linkedToken).ConfigureAwait(false);
            anyProviderFailed |= !wd.Succeeded;
            var result = wd.Result;

            // 2. Secondary: Apple iTunes / App Store Search API (structured genres with strict name match)
            if (result is null || !result.Resolved)
            {
                var itunes = await QueryItunesAsync(query, linkedToken).ConfigureAwait(false);
                anyProviderFailed |= !itunes.Succeeded;
                result = itunes.Result;
            }

            // 3. Tertiary: Steam Store Search API (PC games confirmation)
            if (result is null || !result.Resolved)
            {
                var steam = await QuerySteamAsync(query, linkedToken).ConfigureAwait(false);
                anyProviderFailed |= !steam.Succeeded;
                result = steam.Result;
            }

            if (result is not null && result.Resolved)
            {
                _repository.SaveCategoryLookupCache(new CategoryLookupCacheEntry
                {
                    ExecutableName = normExe,
                    QueryTerm = query,
                    ResolvedCategory = result.Category,
                    Provider = result.Provider,
                    Description = result.Description,
                    CheckedUtc = _clock.UtcNow
                });
                return result;
            }

            // Only persist a negative cache entry when ALL providers responded cleanly (HTTP 2xx + valid JSON).
            // Never poison the 7-day cache due to offline state, timeouts, or 429/503 responses!
            if (!anyProviderFailed)
            {
                _repository.SaveCategoryLookupCache(new CategoryLookupCacheEntry
                {
                    ExecutableName = normExe,
                    QueryTerm = query,
                    ResolvedCategory = null,
                    Provider = null,
                    Description = null,
                    CheckedUtc = _clock.UtcNow
                });
            }

            return new CategoryLookupResult { HadNetworkError = anyProviderFailed };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Service is disposing; return quietly.
            return new CategoryLookupResult();
        }
        catch (ObjectDisposedException)
        {
            return new CategoryLookupResult();
        }
        catch (Exception ex)
        {
            _onError?.Invoke("ApplicationCategoryApiService.LookupCategoryAsync", ex);
            return new CategoryLookupResult { HadNetworkError = true };
        }
        finally
        {
            if (gateAcquired)
            {
                try { _concurrencyGate.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    public async Task<CategoryLookupResult> ResolveAndApplyForApplicationAsync(
        long applicationId,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var app = _repository.GetApplicationById(applicationId);
        if (app is null)
        {
            return new CategoryLookupResult();
        }

        // First try local rules unless user explicitly forced an online refresh
        if (!forceRefresh)
        {
            var local = ApplicationCategoryResolver.InferCategory(app.ExecutableName, app.DisplayName, app.ExecutablePath);
            if (!string.Equals(local, AppCategories.Other, StringComparison.OrdinalIgnoreCase))
            {
                var changed = !string.Equals(app.Category, local, StringComparison.OrdinalIgnoreCase);
                _repository.SetApplicationCategory(app.Id, local, CategorySources.Auto);
                if (changed)
                {
                    RaiseCategoryResolved(app.Id, app.ExecutableName, local, "Local");
                }
                return new CategoryLookupResult
                {
                    Category = local,
                    Provider = "Local Rules",
                    Updated = changed
                };
            }
        }

        var apiResult = await LookupCategoryAsync(app.ExecutableName, app.DisplayName, forceRefresh, cancellationToken)
            .ConfigureAwait(false);

        if (apiResult.Resolved && !string.IsNullOrWhiteSpace(apiResult.Category))
        {
            var changed = !string.Equals(app.Category, apiResult.Category, StringComparison.OrdinalIgnoreCase)
                          || !string.Equals(app.CategorySource, CategorySources.Api, StringComparison.OrdinalIgnoreCase);
            _repository.SetApplicationCategory(app.Id, apiResult.Category, CategorySources.Api);
            RaiseCategoryResolved(app.Id, app.ExecutableName, apiResult.Category, apiResult.Provider ?? "API");
            return new CategoryLookupResult
            {
                Category = apiResult.Category,
                Provider = apiResult.Provider,
                Description = apiResult.Description,
                FromCache = apiResult.FromCache,
                Updated = changed
            };
        }

        // Fall back to local rules even on forced refresh if API didn't know it
        if (forceRefresh)
        {
            var local = ApplicationCategoryResolver.InferCategory(app.ExecutableName, app.DisplayName, app.ExecutablePath);
            if (!string.Equals(local, AppCategories.Other, StringComparison.OrdinalIgnoreCase))
            {
                var changed = !string.Equals(app.Category, local, StringComparison.OrdinalIgnoreCase);
                _repository.SetApplicationCategory(app.Id, local, CategorySources.Auto);
                if (changed)
                {
                    RaiseCategoryResolved(app.Id, app.ExecutableName, local, "Local");
                }
                return new CategoryLookupResult
                {
                    Category = local,
                    Provider = "Local Rules",
                    Updated = changed
                };
            }
        }

        return apiResult;
    }

    public async Task<BatchCategorizeResult> CategorizeUncategorizedApplicationsAsync(
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        if (IsDisposed)
        {
            return new BatchCategorizeResult();
        }

        var localUpdated = _repository.ReapplyLocalCategories();
        var settings = _repository.LoadSettings();
        if (!settings.EnableOnlineCategoryLookup && !forceRefresh)
        {
            var remaining = _repository.GetUncategorizedApplications().Count;
            return new BatchCategorizeResult
            {
                LocalUpdatedCount = localUpdated,
                UnresolvedCount = remaining
            };
        }

        var candidates = _repository.GetUncategorizedApplications();
        int apiUpdated = 0;
        int checkedCount = 0;
        int unresolved = 0;
        int networkErrors = 0;

        foreach (var app in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDisposed)
            {
                break;
            }

            checkedCount++;

            var lookup = await LookupCategoryAsync(app.ExecutableName, app.DisplayName, forceRefresh, cancellationToken)
                .ConfigureAwait(false);

            if (lookup.Resolved && !string.IsNullOrWhiteSpace(lookup.Category))
            {
                // Re-check DB to make sure user didn't manually categorize it while HTTP request was in flight
                var latest = _repository.GetApplicationById(app.Id);
                if (latest is not null &&
                    !string.Equals(latest.CategorySource, CategorySources.Manual, StringComparison.OrdinalIgnoreCase))
                {
                    _repository.SetApplicationCategory(app.Id, lookup.Category, CategorySources.Api);
                    apiUpdated++;
                    RaiseCategoryResolved(app.Id, app.ExecutableName, lookup.Category, lookup.Provider ?? "API");
                }
            }
            else
            {
                unresolved++;
                if (lookup.HadNetworkError)
                {
                    networkErrors++;
                }
            }
        }

        return new BatchCategorizeResult
        {
            LocalUpdatedCount = localUpdated,
            ApiUpdatedCount = apiUpdated,
            CheckedCount = checkedCount,
            UnresolvedCount = unresolved,
            NetworkErrorCount = networkErrors
        };
    }

    public void QueueBackgroundLookupIfNeeded(ApplicationInfo app)
    {
        if (IsDisposed || app.IsExcluded)
        {
            return;
        }

        if (string.Equals(app.CategorySource, CategorySources.Manual, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(app.Category, AppCategories.Other, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var settings = _repository.LoadSettings();
        if (!settings.EnableOnlineCategoryLookup)
        {
            return;
        }

        var key = ScreenTimeRepository.NormalizeExecutable(app.ExecutableName);
        if (!_inFlight.TryAdd(key, 0))
        {
            return;
        }

        var disposeToken = _disposeCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                var lookup = await LookupCategoryAsync(app.ExecutableName, app.DisplayName, forceRefresh: false, disposeToken)
                    .ConfigureAwait(false);
                if (lookup.Resolved && !string.IsNullOrWhiteSpace(lookup.Category) && !IsDisposed)
                {
                    var latest = _repository.GetApplicationById(app.Id);
                    if (latest is not null &&
                        !string.Equals(latest.CategorySource, CategorySources.Manual, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(latest.Category, AppCategories.Other, StringComparison.OrdinalIgnoreCase))
                    {
                        _repository.SetApplicationCategory(app.Id, lookup.Category, CategorySources.Api);
                        RaiseCategoryResolved(app.Id, app.ExecutableName, lookup.Category, lookup.Provider ?? "API");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Shutdown cancellation — ignore.
            }
            catch (Exception ex)
            {
                _onError?.Invoke("ApplicationCategoryApiService.QueueBackgroundLookup", ex);
            }
            finally
            {
                _inFlight.TryRemove(key, out _);
            }
        });
    }

    private readonly record struct ProviderAttempt(CategoryLookupResult? Result, bool Succeeded);

    private async Task<ProviderAttempt> QueryWikidataAsync(string query, CancellationToken ct)
    {
        try
        {
            var url = $"https://www.wikidata.org/w/api.php?action=wbsearchentities&search={Uri.EscapeDataString(query)}&language=en&limit=6&format=json";
            using var response = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ProviderAttempt(null, Succeeded: false);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("search", out var searchEl) ||
                searchEl.ValueKind != JsonValueKind.Array)
            {
                return new ProviderAttempt(null, Succeeded: false);
            }

            CategoryLookupResult? bestMatch = null;
            int bestScore = 0;

            foreach (var item in searchEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var label = TryGetString(item, "label");
                var description = TryGetString(item, "description");
                if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(description))
                {
                    continue;
                }

                if (!IsStrongAppNameMatch(query, label))
                {
                    continue;
                }

                if (ContainsAny(description, NonSoftwareDisqualifiers) && !ContainsAny(description, "video game", "software", "application"))
                {
                    continue;
                }

                if (!ContainsAny(description, SoftwareConfirmKeywords))
                {
                    continue;
                }

                var mapped = MapDescriptionToCategory(description);
                if (mapped is null)
                {
                    continue;
                }

                var score = ComputeMatchScore(query, label, description);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestMatch = new CategoryLookupResult
                    {
                        Category = mapped,
                        Provider = "Wikidata",
                        Description = description
                    };
                }
            }

            return new ProviderAttempt(bestMatch, Succeeded: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Includes HttpClient.Timeout TaskCanceledException when caller did not cancel -> fall through to next provider
            _onError?.Invoke("ApplicationCategoryApiService.QueryWikidataAsync", ex);
            return new ProviderAttempt(null, Succeeded: false);
        }
    }

    private async Task<ProviderAttempt> QueryItunesAsync(string query, CancellationToken ct)
    {
        var macAttempt = await QueryItunesEntityAsync(query, "macSoftware", ct).ConfigureAwait(false);
        if (macAttempt.Result is not null && macAttempt.Result.Resolved)
        {
            return macAttempt;
        }

        var generalAttempt = await QueryItunesEntityAsync(query, "software", ct).ConfigureAwait(false);
        if (generalAttempt.Result is not null && generalAttempt.Result.Resolved)
        {
            return generalAttempt;
        }

        return new ProviderAttempt(null, Succeeded: macAttempt.Succeeded && generalAttempt.Succeeded);
    }

    private async Task<ProviderAttempt> QueryItunesEntityAsync(string query, string entity, CancellationToken ct)
    {
        try
        {
            var url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(query)}&entity={entity}&limit=5";
            using var response = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ProviderAttempt(null, Succeeded: false);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("results", out var resultsEl) ||
                resultsEl.ValueKind != JsonValueKind.Array)
            {
                return new ProviderAttempt(null, Succeeded: false);
            }

            CategoryLookupResult? bestMatch = null;
            int bestScore = 0;
            var qNorm = NormalizeForComparison(query);

            foreach (var item in resultsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var trackName = TryGetString(item, "trackName");
                var primaryGenre = TryGetString(item, "primaryGenreName");

                if (string.IsNullOrWhiteSpace(trackName) || string.IsNullOrWhiteSpace(primaryGenre))
                {
                    continue;
                }

                if (SpamGuidePrefixes.Any(p => trackName.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (!IsStrongAppNameMatch(query, trackName))
                {
                    continue;
                }

                var mapped = MapItunesGenreToCategory(primaryGenre);
                if (mapped is null)
                {
                    continue;
                }

                var primaryTitle = NormalizeForComparison(ExtractPrimarySegment(trackName));
                var score = string.Equals(qNorm, NormalizeForComparison(trackName), StringComparison.Ordinal)
                    ? 100
                    : string.Equals(qNorm, primaryTitle, StringComparison.Ordinal)
                        ? 80
                        : 50;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestMatch = new CategoryLookupResult
                    {
                        Category = mapped,
                        Provider = "App Store API",
                        Description = $"{trackName} ({primaryGenre})"
                    };
                }
            }

            return new ProviderAttempt(bestMatch, Succeeded: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _onError?.Invoke("ApplicationCategoryApiService.QueryItunesAsync", ex);
            return new ProviderAttempt(null, Succeeded: false);
        }
    }

    private async Task<ProviderAttempt> QuerySteamAsync(string query, CancellationToken ct)
    {
        try
        {
            var url = $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(query)}&l=english&cc=US";
            using var response = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ProviderAttempt(null, Succeeded: false);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("items", out var itemsEl) ||
                itemsEl.ValueKind != JsonValueKind.Array)
            {
                return new ProviderAttempt(null, Succeeded: false);
            }

            foreach (var item in itemsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var type = TryGetString(item, "type");
                var name = TryGetString(item, "name");
                if (!string.Equals(type, "app", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (!IsExactOrPrefixAppNameMatch(query, name))
                {
                    continue;
                }

                return new ProviderAttempt(new CategoryLookupResult
                {
                    Category = AppCategories.MediaAndGames,
                    Provider = "Steam Store API",
                    Description = $"Steam title: {name}"
                }, Succeeded: true);
            }

            return new ProviderAttempt(null, Succeeded: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _onError?.Invoke("ApplicationCategoryApiService.QuerySteamAsync", ex);
            return new ProviderAttempt(null, Succeeded: false);
        }
    }

    public static string? BuildSearchQuery(string executableName, string? displayName)
    {
        var candidate = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim() : string.Empty;

        // If displayName is just the raw executable filename, clean the executable instead.
        if (string.IsNullOrWhiteSpace(candidate) ||
            candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            var rawExeBase = Path.GetFileNameWithoutExtension(executableName ?? string.Empty);
            // Skip synthetic fallback PID names like "pid-4812.exe" when no real window title exists
            if (PidFallbackRegex().IsMatch(rawExeBase))
            {
                return null;
            }
            candidate = rawExeBase;
        }

        // Strip internal synthetic prefixes & build suffixes while preserving game numbers like "Cyberpunk 2077" / "Hades 2"
        candidate = SyntheticPrefixRegex().Replace(candidate, string.Empty);
        candidate = ShippingSuffixRegex().Replace(candidate, string.Empty);
        candidate = VersionSuffixRegex().Replace(candidate, string.Empty);
        candidate = candidate.Replace('_', ' ');
        candidate = MultiSpaceRegex().Replace(candidate, " ").Trim(' ', '-');

        if (candidate.Length < 2 || candidate.All(char.IsDigit) || GenericIgnoredTerms.Contains(candidate))
        {
            return null;
        }

        return candidate;
    }

    public static string? MapDescriptionToCategory(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var d = description.Trim();

        if (ContainsAny(d, "web browser", "internet browser"))
        {
            return AppCategories.Browsing;
        }

        if (ContainsAny(d, "game engine", "game development", "software development kit"))
        {
            return AppCategories.Development;
        }

        if (ContainsAny(d, "screenshot", "screen capture"))
        {
            return AppCategories.System;
        }

        if (ContainsAny(d,
            "video game", "computer game", "first-person shooter", "third-person shooter",
            "role-playing game", "mmorpg", "sandbox game", "strategy game", "battle royale",
            "action-adventure", "simulation game", "racing game", "fighting game", "rhythm game",
            "game launcher", "digital distribution service for video games", "game store",
            "media player", "video player", "audio player", "music player", "music streaming",
            "video streaming", "streaming service", "streaming software",
            "broadcasting software", "live streaming", "entertainment"))
        {
            return AppCategories.MediaAndGames;
        }

        if (ContainsAny(d,
            "integrated development environment", "source-code editor", "source code editor",
            "code editor", "programming", "compiler", "debugger", "version control", "git client",
            "database administration", "database management", "sql client", "api client",
            "api platform", "terminal emulator", "command-line", "command line", "containerization",
            "virtualization", "ftp software", "ftp client", "ssh client", "packet analyzer",
            "network protocol analyzer", "software development", "developer tool",
            "hex editor", "reverse engineering", "decompiler", "diff tool"))
        {
            return AppCategories.Development;
        }

        if (ContainsAny(d,
            "instant messaging", "voip", "chat client", "chat application", "messaging app",
            "messaging software", "email client", "e-mail client", "video conferencing",
            "videoconferencing", "video telephony", "team communication", "social networking",
            "social media", "voice chat"))
        {
            return AppCategories.Communication;
        }

        if (ContainsAny(d,
            "video editing", "video editor", "raster graphics", "vector graphics", "graphics editor",
            "image editor", "photo editor", "photo editing", "photo management", "3d computer graphics",
            "3d modeling", "3d animation", "cad software", "computer-aided design",
            "digital audio workstation", "audio editor", "audio editing", "graphic design",
            "interface design", "ui design", "prototyping", "digital painting", "illustration",
            "pixel art", "desktop publishing", "visual effects", "compositing", "motion graphics",
            "video transcoder"))
        {
            return AppCategories.Design;
        }

        if (ContainsAny(d,
            "office suite", "word processor", "spreadsheet", "presentation software", "presentation program",
            "note-taking", "note taking", "knowledge base", "personal knowledge", "markdown",
            "task management", "project management", "issue tracking", "to-do", "todo",
            "pdf reader", "pdf viewer", "pdf editor", "document viewer", "e-book", "ebook",
            "password manager", "calendar", "flashcard", "spaced repetition", "reference management",
            "accounting", "diagramming", "mind mapping", "whiteboard", "productivity", "text editor",
            "chatbot", "ai assistant"))
        {
            return AppCategories.Productivity;
        }

        if (ContainsAny(d,
            "file manager", "file archiver", "archive manager", "system utility",
            "disk utility", "disk analyzer", "remote desktop", "vpn", "virtual private network",
            "antivirus", "security software", "backup software", "cloud storage", "file synchronization",
            "package manager", "benchmark", "hardware monitor", "system monitor", "process monitor",
            "utility software", "utility for microsoft windows", "windows utility", "launcher utility",
            "clipboard manager", "window manager"))
        {
            return AppCategories.System;
        }

        return null;
    }

    public static string? MapItunesGenreToCategory(string primaryGenre)
    {
        var g = primaryGenre.Trim();
        if (string.Equals(g, "Developer Tools", StringComparison.OrdinalIgnoreCase)) return AppCategories.Development;
        if (string.Equals(g, "Games", StringComparison.OrdinalIgnoreCase)) return AppCategories.MediaAndGames;
        if (string.Equals(g, "Entertainment", StringComparison.OrdinalIgnoreCase)) return AppCategories.MediaAndGames;
        if (string.Equals(g, "Music", StringComparison.OrdinalIgnoreCase)) return AppCategories.MediaAndGames;
        if (string.Equals(g, "Graphics & Design", StringComparison.OrdinalIgnoreCase)) return AppCategories.Design;
        if (string.Equals(g, "Photo & Video", StringComparison.OrdinalIgnoreCase)) return AppCategories.Design;
        if (string.Equals(g, "Social Networking", StringComparison.OrdinalIgnoreCase)) return AppCategories.Communication;

        if (string.Equals(g, "Productivity", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g, "Business", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g, "Finance", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g, "Education", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g, "Reference", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g, "Books", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g, "News", StringComparison.OrdinalIgnoreCase))
        {
            return AppCategories.Productivity;
        }

        if (string.Equals(g, "Utilities", StringComparison.OrdinalIgnoreCase))
        {
            return AppCategories.System;
        }

        return null;
    }

    public static bool IsStrongAppNameMatch(string query, string candidateName)
    {
        var qNorm = NormalizeForComparison(query);
        var cNorm = NormalizeForComparison(candidateName);
        if (string.IsNullOrWhiteSpace(qNorm) || string.IsNullOrWhiteSpace(cNorm))
        {
            return false;
        }

        if (string.Equals(qNorm, cNorm, StringComparison.Ordinal))
        {
            return true;
        }

        // Handle App Store titles like "CapCut: Video & Photo Editor" or "Slack - Team Chat"
        // without breaking hyphenated names like "Half-Life" or "Counter-Strike".
        var primaryNorm = NormalizeForComparison(ExtractPrimarySegment(candidateName));
        if (string.Equals(qNorm, primaryNorm, StringComparison.Ordinal))
        {
            return true;
        }

        // Allow clean prefix match when query is specific enough (>= 5 chars) and not splitting a hyphenated compound like "Half-Life"
        if (qNorm.Length >= 5 &&
            !candidateName.StartsWith(query + "-", StringComparison.OrdinalIgnoreCase) &&
            (cNorm.StartsWith(qNorm + " ", StringComparison.Ordinal) ||
             (qNorm.StartsWith(cNorm + " ", StringComparison.Ordinal) && cNorm.Length >= 5)))
        {
            return true;
        }

        // Token overlap check for multi-word names
        var qTokens = qNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cTokens = primaryNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (qTokens.Length >= 2 && cTokens.Length >= 2)
        {
            var overlap = qTokens.Intersect(cTokens, StringComparer.Ordinal).Count();
            return overlap >= Math.Min(qTokens.Length, cTokens.Length) &&
                   (double)overlap / Math.Max(qTokens.Length, cTokens.Length) >= 0.65;
        }

        return false;
    }

    private static bool IsExactOrPrefixAppNameMatch(string query, string candidateName)
    {
        var qNorm = NormalizeForComparison(query);
        var cNorm = NormalizeForComparison(candidateName);
        if (string.IsNullOrWhiteSpace(qNorm) || string.IsNullOrWhiteSpace(cNorm))
        {
            return false;
        }

        if (string.Equals(qNorm, cNorm, StringComparison.Ordinal))
        {
            return true;
        }

        var primaryNorm = NormalizeForComparison(ExtractPrimarySegment(candidateName));
        return string.Equals(qNorm, primaryNorm, StringComparison.Ordinal) && qNorm.Length >= 4;
    }

    private static string ExtractPrimarySegment(string title)
    {
        var parts = title.Split([":", " — ", " – ", " - ", " | "], 2, StringSplitOptions.None);
        return parts[0];
    }

    private static int ComputeMatchScore(string query, string label, string description)
    {
        var score = 10;
        var qNorm = NormalizeForComparison(query);
        var lNorm = NormalizeForComparison(label);
        if (string.Equals(qNorm, lNorm, StringComparison.Ordinal))
        {
            score += 50;
        }
        if (ContainsAny(description, "software", "application", "video game", "program", "utility"))
        {
            score += 20;
        }
        if (ContainsAny(description, "windows", "cross-platform", "desktop"))
        {
            score += 10;
        }
        return score;
    }

    private static string NormalizeForComparison(string text)
    {
        var cleaned = NonLetterDigitSpaceRegex().Replace(text.ToLowerInvariant(), " ");
        return MultiSpaceRegex().Replace(cleaned, " ").Trim();
    }

    private static string? TryGetString(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (text.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private void RaiseCategoryResolved(long appId, string exe, string category, string provider)
    {
        CategoryResolved?.Invoke(this, new CategoryResolvedEventArgs
        {
            ApplicationId = appId,
            ExecutableName = exe,
            Category = category,
            Provider = provider
        });
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try { _disposeCts.Cancel(); } catch (ObjectDisposedException) { }
        _disposeCts.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    [GeneratedRegex(@"^pid-\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex PidFallbackRegex();

    [GeneratedRegex(@"^(uwp-|protected-)", RegexOptions.IgnoreCase)]
    private static partial Regex SyntheticPrefixRegex();

    [GeneratedRegex(@"(-win64-shipping|-win32-shipping|_dx11|_dx12|win64|x64|x86_64|64-bit|32-bit)$", RegexOptions.IgnoreCase)]
    private static partial Regex ShippingSuffixRegex();

    [GeneratedRegex(@"\s+(v\d+(\.\d+)*|\d+\.\d+(\.\d+)*|\(64-bit\)|\(32-bit\))$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSuffixRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}\s]+")]
    private static partial Regex NonLetterDigitSpaceRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();
}
