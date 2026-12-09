using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using ScreenTime.Core.Tracking;

namespace ScreenTime.Core.Tests;

public sealed class CategoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ScreenTimeDatabase _db;
    private readonly ScreenTimeRepository _repo;

    public CategoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"screentime_cat_{Guid.NewGuid():N}.db");
        _db = new ScreenTimeDatabase(_dbPath);
        _db.Initialize();
        _repo = new ScreenTimeRepository(_db, TimeZoneInfo.Utc);
    }

    [Theory]
    [InlineData("obs64.exe", "OBS Studio", null, AppCategories.MediaAndGames)]
    [InlineData("fl64.exe", "FL Studio 21", null, AppCategories.Design)]
    [InlineData("unknown_clip.exe", "Clip Studio Paint", null, AppCategories.Design)]
    [InlineData("resolve.exe", "DaVinci Resolve Studio", null, AppCategories.Design)]
    [InlineData("calculatorapp.exe", "Calculator", null, AppCategories.Productivity)]
    [InlineData("uwp-calculator.app", "Calculator", null, AppCategories.Productivity)]
    [InlineData("protected-valorant.app", "Valorant", null, AppCategories.MediaAndGames)]
    [InlineData("mygame-win64-shipping.exe", "MyGame", null, AppCategories.MediaAndGames)]
    [InlineData("customgame.exe", "Mystery Title", @"D:\Games\Steam\steamapps\common\MysteryTitle\customgame.exe", AppCategories.MediaAndGames)]
    [InlineData("rider_custom.exe", "Custom IDE", @"C:\Program Files\JetBrains\Custom\bin\rider_custom.exe", AppCategories.Development)]
    [InlineData("custom_adobe.exe", "Creative Tool", @"C:\Program Files\Adobe\Adobe Photoshop 2026\custom_adobe.exe", AppCategories.Design)]
    [InlineData("syshelper.exe", "System Utility", @"C:\Windows\System32\syshelper.exe", AppCategories.System)]
    public void LocalResolver_InfersAccurateCategoriesFromExeDisplayAndPath(
        string exe,
        string display,
        string? path,
        string expectedCategory)
    {
        var resolved = ApplicationCategoryResolver.InferCategory(exe, display, path);
        Assert.Equal(expectedCategory, resolved);
    }

    [Fact]
    public void UpsertApplication_UpgradesAutoOtherWhenPathOrNameImproves_ButPreservesManualOverride()
    {
        var t0 = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);

        // Initially unknown exe with no path -> Other (Auto)
        var app = _repo.UpsertApplication("mysterygame.exe", "MysteryGame", null, t0);
        Assert.Equal(AppCategories.Other, app.Category);
        Assert.Equal(CategorySources.Auto, app.CategorySource);

        // Later seen with a Steam install path -> automatically upgraded to Media & Games!
        var upgraded = _repo.UpsertApplication(
            "mysterygame.exe",
            "MysteryGame",
            @"C:\Program Files (x86)\Steam\steamapps\common\MysteryGame\mysterygame.exe",
            t0.AddMinutes(5));
        Assert.Equal(AppCategories.MediaAndGames, upgraded.Category);
        Assert.Equal(CategorySources.Auto, upgraded.CategorySource);

        // User manually overrides category to Other -> subsequent upserts MUST preserve Manual override!
        _repo.SetApplicationCategory(upgraded.Id, AppCategories.Other, CategorySources.Manual);
        var afterManual = _repo.UpsertApplication(
            "mysterygame.exe",
            "MysteryGame",
            @"C:\Program Files (x86)\Steam\steamapps\common\MysteryGame\mysterygame.exe",
            t0.AddMinutes(10));
        Assert.Equal(AppCategories.Other, afterManual.Category);
        Assert.Equal(CategorySources.Manual, afterManual.CategorySource);

        // Resetting back to Auto re-infers from path cleanly
        var resetCat = _repo.ResetApplicationCategoryToAuto(upgraded.Id);
        Assert.Equal(AppCategories.MediaAndGames, resetCat);
    }

    [Fact]
    public void DatabaseMigration_UpgradesLegacyV2Schema_AndBackfillsUncategorizedApps()
    {
        var legacyDbPath = Path.Combine(Path.GetTempPath(), $"screentime_legacy_v2_{Guid.NewGuid():N}.db");
        try
        {
            // Create a simulated v2 database without CategorySource or CategoryLookupCache
            using (var conn = new SqliteConnection($"Data Source={legacyDbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE Applications (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        ExecutableName TEXT NOT NULL UNIQUE,
                        DisplayName TEXT NOT NULL,
                        ExecutablePath TEXT NULL,
                        FirstSeenUtc TEXT NOT NULL,
                        LastSeenUtc TEXT NOT NULL,
                        IsExcluded INTEGER NOT NULL DEFAULT 0,
                        Category TEXT NOT NULL DEFAULT 'Other'
                    );
                    INSERT INTO Applications (ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category)
                    VALUES ('capcut.exe', 'CapCut', NULL, '2026-06-01T00:00:00Z', '2026-06-01T01:00:00Z', 0, 'Other');
                    INSERT INTO Applications (ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category)
                    VALUES ('totallyunknownapp.exe', 'TotallyUnknownApp', NULL, '2026-06-01T00:00:00Z', '2026-06-01T01:00:00Z', 0, 'Other');
                    PRAGMA user_version = 2;
                    """;
                cmd.ExecuteNonQuery();
            }

            var migratedDb = new ScreenTimeDatabase(legacyDbPath);
            migratedDb.Initialize();
            var migratedRepo = new ScreenTimeRepository(migratedDb, TimeZoneInfo.Utc);

            var apps = migratedRepo.GetAllApplications();
            var capcut = apps.Single(a => a.ExecutableName == "capcut.exe");
            var unknown = apps.Single(a => a.ExecutableName == "totallyunknownapp.exe");

            Assert.Equal(AppCategories.Design, capcut.Category);
            Assert.Equal(CategorySources.Auto, capcut.CategorySource);
            Assert.Equal(AppCategories.Other, unknown.Category);
            Assert.Equal(CategorySources.Auto, unknown.CategorySource);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(legacyDbPath))
            {
                try { File.Delete(legacyDbPath); } catch { }
            }
        }
    }

    [Fact]
    public async Task ApiService_ResolvesViaWikidata_RejectsHomonyms_AndCachesInSqlite()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("wikidata.org", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""
                {
                  "search": [
                    { "label": "AcmeTool", "description": "family name" },
                    { "label": "AcmeTool", "description": "multi-platform database administration software" }
                  ]
                }
                """);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var clock = new FixedClock(new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc));
        using var api = new ApplicationCategoryApiService(_repo, http, clock);

        var first = await api.LookupCategoryAsync("acmetool.exe", "AcmeTool");
        Assert.True(first.Resolved);
        Assert.Equal(AppCategories.Development, first.Category);
        Assert.Equal("Wikidata", first.Provider);
        Assert.False(first.FromCache);
        Assert.Equal(1, handler.CallCount);

        // Second lookup must hit SQLite cache with zero extra HTTP calls!
        var second = await api.LookupCategoryAsync("acmetool.exe", "AcmeTool");
        Assert.True(second.Resolved);
        Assert.Equal(AppCategories.Development, second.Category);
        Assert.True(second.FromCache);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task ApiService_FallsBackToItunesWithStrictMatching_AndSteamForGames()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("wikidata.org", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""{ "search": [] }""");
            }

            if (url.Contains("itunes.apple.com", StringComparison.OrdinalIgnoreCase) &&
                url.Contains("PixelForge", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""
                {
                  "resultCount": 2,
                  "results": [
                    { "trackName": "Guide for PixelForge", "primaryGenreName": "Entertainment" },
                    { "trackName": "PixelForge: Vector Studio", "primaryGenreName": "Graphics & Design" }
                  ]
                }
                """);
            }

            if (url.Contains("itunes.apple.com", StringComparison.OrdinalIgnoreCase) &&
                url.Contains("Hollow", StringComparison.OrdinalIgnoreCase))
            {
                // Unrelated iTunes app must be rejected by strict name matcher!
                return JsonResponse("""
                {
                  "resultCount": 1,
                  "results": [
                    { "trackName": "Unrelated Tool Pro", "primaryGenreName": "Productivity" }
                  ]
                }
                """);
            }

            if (url.Contains("store.steampowered.com", StringComparison.OrdinalIgnoreCase) &&
                url.Contains("Hollow", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""
                {
                  "total": 1,
                  "items": [
                    { "type": "app", "name": "Hollow Knight" }
                  ]
                }
                """);
            }

            return JsonResponse("""{ "resultCount": 0, "results": [], "items": [] }""");
        });

        using var http = new HttpClient(handler);
        using var api = new ApplicationCategoryApiService(_repo, http);

        var designResult = await api.LookupCategoryAsync("pixelforge.exe", "PixelForge");
        Assert.True(designResult.Resolved);
        Assert.Equal(AppCategories.Design, designResult.Category);
        Assert.Equal("App Store API", designResult.Provider);

        var gameResult = await api.LookupCategoryAsync("hollowknight.exe", "Hollow Knight");
        Assert.True(gameResult.Resolved);
        Assert.Equal(AppCategories.MediaAndGames, gameResult.Category);
        Assert.Equal("Steam Store API", gameResult.Provider);
    }

    [Fact]
    public async Task ApiService_BatchCategorize_UpdatesAutoAppsAndPreservesManualAndHandlesOffline()
    {
        var t0 = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var autoApp = _repo.UpsertApplication("novaeditor.exe", "NovaEditor", null, t0);
        var manualApp = _repo.UpsertApplication("manualtool.exe", "ManualTool", null, t0);
        _repo.SetApplicationCategory(manualApp.Id, AppCategories.Other, CategorySources.Manual);

        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("wikidata.org", StringComparison.OrdinalIgnoreCase) &&
                url.Contains("NovaEditor", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""
                {
                  "search": [
                    { "label": "NovaEditor", "description": "video editing software for Windows" }
                  ]
                }
                """);
            }
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });

        using var http = new HttpClient(handler);
        using var api = new ApplicationCategoryApiService(_repo, http);

        var resolvedEvents = new List<CategoryResolvedEventArgs>();
        api.CategoryResolved += (_, e) => resolvedEvents.Add(e);

        var summary = await api.CategorizeUncategorizedApplicationsAsync();

        Assert.Equal(1, summary.ApiUpdatedCount);
        Assert.Single(resolvedEvents);
        Assert.Equal(AppCategories.Design, resolvedEvents[0].Category);

        var updatedAuto = _repo.GetApplicationById(autoApp.Id)!;
        var unchangedManual = _repo.GetApplicationById(manualApp.Id)!;
        Assert.Equal(AppCategories.Design, updatedAuto.Category);
        Assert.Equal(CategorySources.Api, updatedAuto.CategorySource);
        Assert.Equal(AppCategories.Other, unchangedManual.Category);
        Assert.Equal(CategorySources.Manual, unchangedManual.CategorySource);
    }

    [Fact]
    public async Task ApiService_OfflineErrorsDoNotPoisonNegativeCache_AndTimeoutsFallBackToNextProvider()
    {
        bool online = false;
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (!online)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            // Simulate HttpClient timeout on Wikidata (TaskCanceledException without caller cancellation)
            if (url.Contains("wikidata.org", StringComparison.OrdinalIgnoreCase))
            {
                throw new TaskCanceledException("Simulated provider timeout");
            }

            if (url.Contains("itunes.apple.com", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""
                {
                  "resultCount": 1,
                  "results": [
                    { "trackName": "SketchCraft", "primaryGenreName": "Graphics & Design" }
                  ]
                }
                """);
            }

            return JsonResponse("""{ "items": [] }""");
        });

        using var http = new HttpClient(handler);
        using var api = new ApplicationCategoryApiService(_repo, http);

        // 1. Offline attempt must report HadNetworkError and NOT write a negative cache row
        var offlineResult = await api.LookupCategoryAsync("sketchcraft.exe", "SketchCraft");
        Assert.False(offlineResult.Resolved);
        Assert.True(offlineResult.HadNetworkError);
        Assert.Null(_repo.GetCategoryLookupCache("sketchcraft.exe"));

        // 2. Back online: Wikidata times out -> cleanly falls back to App Store API and resolves!
        online = true;
        var recovered = await api.LookupCategoryAsync("sketchcraft.exe", "SketchCraft");
        Assert.True(recovered.Resolved);
        Assert.False(recovered.HadNetworkError);
        Assert.Equal(AppCategories.Design, recovered.Category);
        Assert.Equal("App Store API", recovered.Provider);
    }

    [Fact]
    public void ApiService_QueryBuilderAndMatcher_PreserveGameNumbersHyphensAndSkipPidFallback()
    {
        Assert.Equal("Cyberpunk 2077", ApplicationCategoryApiService.BuildSearchQuery("cyberpunk2077.exe", "Cyberpunk 2077"));
        Assert.Equal("Half-Life", ApplicationCategoryApiService.BuildSearchQuery("hl2.exe", "Half-Life"));
        Assert.Equal("GIMP", ApplicationCategoryApiService.BuildSearchQuery("gimp.exe", "GIMP 2.10"));
        Assert.Null(ApplicationCategoryApiService.BuildSearchQuery("pid-4812.exe", "pid-4812.exe"));

        Assert.False(ApplicationCategoryApiService.IsStrongAppNameMatch("Half", "Half-Life"));
        Assert.True(ApplicationCategoryApiService.IsStrongAppNameMatch("Half-Life", "Half-Life: Alyx"));
        Assert.True(ApplicationCategoryApiService.IsStrongAppNameMatch("CapCut", "CapCut: Video & Photo Editor"));
    }

    [Fact]
    public void Settings_RoundTripsEnableOnlineCategoryLookup()
    {
        var s = _repo.LoadSettings();
        Assert.True(s.EnableOnlineCategoryLookup);

        s.EnableOnlineCategoryLookup = false;
        _repo.SaveSettings(s);

        var reloaded = _repo.LoadSettings();
        Assert.False(reloaded.EnableOnlineCategoryLookup);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; set; } = utcNow;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }
}
