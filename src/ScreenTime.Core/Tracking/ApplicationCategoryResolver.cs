using System.Collections.Concurrent;
using System.Diagnostics;
using ScreenTime.Core.Data;

namespace ScreenTime.Core.Tracking;

public static class CategorySources
{
    public const string Auto = "Auto";
    public const string Api = "Api";
    public const string Manual = "Manual";

    public static string Normalize(string? source)
    {
        if (string.Equals(source?.Trim(), Manual, StringComparison.OrdinalIgnoreCase)) return Manual;
        if (string.Equals(source?.Trim(), Api, StringComparison.OrdinalIgnoreCase)) return Api;
        return Auto;
    }
}

public static class AppCategories
{
    public const string Development = "Development";
    public const string Productivity = "Productivity";
    public const string Browsing = "Browsing";
    public const string Communication = "Communication";
    public const string Design = "Design";
    public const string MediaAndGames = "Media & Games";
    public const string System = "System";
    public const string Other = "Other";

    public static IReadOnlyList<string> All { get; } =
    [
        Development,
        Productivity,
        Browsing,
        Communication,
        Design,
        MediaAndGames,
        System,
        Other
    ];

    private static readonly Dictionary<string, string> ColorMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [Development] = "#2563EB",
        [Productivity] = "#15803D",
        [Browsing] = "#0F766E",
        [Communication] = "#475569",
        [Design] = "#C2410C",
        [MediaAndGames] = "#B45309",
        [System] = "#52525B",
        [Other] = "#71717A"
    };

    public static string Normalize(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return Other;
        }

        var trimmed = category.Trim();
        var match = All.FirstOrDefault(c => string.Equals(c, trimmed, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return match;
        }

        // Common aliases for external/imported values
        return trimmed.ToLowerInvariant() switch
        {
            "dev" or "developer" or "developer tools" or "coding" or "programming" => Development,
            "browser" or "web" or "web browser" => Browsing,
            "chat" or "messaging" or "social" or "social networking" or "email" => Communication,
            "office" or "notes" or "business" or "finance" or "education" or "reference" => Productivity,
            "creative" or "graphics" or "graphics & design" or "photo & video" or "video editing" => Design,
            "games" or "gaming" or "media" or "entertainment" or "music" or "video" => MediaAndGames,
            "utilities" or "utility" or "os" or "tools" => System,
            _ => Other
        };
    }

    public static string GetColorHex(string? category) =>
        ColorMap.TryGetValue(Normalize(category), out var hex) ? hex : "#94A3B8";
}

public static class ApplicationCategoryResolver
{
    private static readonly ConcurrentDictionary<string, string?> PeCategoryCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> KnownExecutableCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        // Development
        ["code.exe"] = AppCategories.Development,
        ["code - insiders.exe"] = AppCategories.Development,
        ["codium.exe"] = AppCategories.Development,
        ["cursor.exe"] = AppCategories.Development,
        ["windsurf.exe"] = AppCategories.Development,
        ["antigravity.exe"] = AppCategories.Development,
        ["zed.exe"] = AppCategories.Development,
        ["fleet.exe"] = AppCategories.Development,
        ["trae.exe"] = AppCategories.Development,
        ["devenv.exe"] = AppCategories.Development,
        ["rider64.exe"] = AppCategories.Development,
        ["idea64.exe"] = AppCategories.Development,
        ["pycharm64.exe"] = AppCategories.Development,
        ["webstorm64.exe"] = AppCategories.Development,
        ["goland64.exe"] = AppCategories.Development,
        ["clion64.exe"] = AppCategories.Development,
        ["phpstorm64.exe"] = AppCategories.Development,
        ["rubymine64.exe"] = AppCategories.Development,
        ["datagrip64.exe"] = AppCategories.Development,
        ["studio64.exe"] = AppCategories.Development,
        ["eclipse.exe"] = AppCategories.Development,
        ["netbeans64.exe"] = AppCategories.Development,
        ["windowsterminal.exe"] = AppCategories.Development,
        ["wt.exe"] = AppCategories.Development,
        ["powershell.exe"] = AppCategories.Development,
        ["pwsh.exe"] = AppCategories.Development,
        ["cmd.exe"] = AppCategories.Development,
        ["mintty.exe"] = AppCategories.Development,
        ["git-bash.exe"] = AppCategories.Development,
        ["wezterm-gui.exe"] = AppCategories.Development,
        ["alacritty.exe"] = AppCategories.Development,
        ["hyper.exe"] = AppCategories.Development,
        ["tabby.exe"] = AppCategories.Development,
        ["warp.exe"] = AppCategories.Development,
        ["conemu64.exe"] = AppCategories.Development,
        ["cmder.exe"] = AppCategories.Development,
        ["postman.exe"] = AppCategories.Development,
        ["insomnia.exe"] = AppCategories.Development,
        ["bruno.exe"] = AppCategories.Development,
        ["hoppscotch.exe"] = AppCategories.Development,
        ["docker desktop.exe"] = AppCategories.Development,
        ["podman desktop.exe"] = AppCategories.Development,
        ["githubdesktop.exe"] = AppCategories.Development,
        ["gitkraken.exe"] = AppCategories.Development,
        ["sourcetree.exe"] = AppCategories.Development,
        ["fork.exe"] = AppCategories.Development,
        ["sublime_text.exe"] = AppCategories.Development,
        ["sublime_merge.exe"] = AppCategories.Development,
        ["notepad++.exe"] = AppCategories.Development,
        ["neovide.exe"] = AppCategories.Development,
        ["gvim.exe"] = AppCategories.Development,
        ["unity.exe"] = AppCategories.Development,
        ["unity hub.exe"] = AppCategories.Development,
        ["unrealeditor.exe"] = AppCategories.Development,
        ["godot.exe"] = AppCategories.Development,
        ["dbeaver.exe"] = AppCategories.Development,
        ["tableplus.exe"] = AppCategories.Development,
        ["heidisql.exe"] = AppCategories.Development,
        ["pgadmin4.exe"] = AppCategories.Development,
        ["ssms.exe"] = AppCategories.Development,
        ["azuredatastudio.exe"] = AppCategories.Development,
        ["mongodbcompass.exe"] = AppCategories.Development,
        ["mysqlworkbench.exe"] = AppCategories.Development,
        ["filezilla.exe"] = AppCategories.Development,
        ["winscp.exe"] = AppCategories.Development,
        ["putty.exe"] = AppCategories.Development,
        ["mobaxterm.exe"] = AppCategories.Development,
        ["termius.exe"] = AppCategories.Development,
        ["wireshark.exe"] = AppCategories.Development,
        ["fiddler.exe"] = AppCategories.Development,
        ["fiddler everywhere.exe"] = AppCategories.Development,
        ["linqpad8.exe"] = AppCategories.Development,
        ["linqpad7.exe"] = AppCategories.Development,
        ["dotnet.exe"] = AppCategories.Development,
        ["ollama app.exe"] = AppCategories.Development,
        ["lm studio.exe"] = AppCategories.Development,

        // Browsing
        ["chrome.exe"] = AppCategories.Browsing,
        ["chromium.exe"] = AppCategories.Browsing,
        ["msedge.exe"] = AppCategories.Browsing,
        ["firefox.exe"] = AppCategories.Browsing,
        ["brave.exe"] = AppCategories.Browsing,
        ["opera.exe"] = AppCategories.Browsing,
        ["opera_gx.exe"] = AppCategories.Browsing,
        ["vivaldi.exe"] = AppCategories.Browsing,
        ["arc.exe"] = AppCategories.Browsing,
        ["zen.exe"] = AppCategories.Browsing,
        ["floorp.exe"] = AppCategories.Browsing,
        ["waterfox.exe"] = AppCategories.Browsing,
        ["librewolf.exe"] = AppCategories.Browsing,
        ["thorium.exe"] = AppCategories.Browsing,
        ["comet.exe"] = AppCategories.Browsing,
        ["dia.exe"] = AppCategories.Browsing,
        ["tor.exe"] = AppCategories.Browsing,
        ["iexplore.exe"] = AppCategories.Browsing,

        // Communication
        ["discord.exe"] = AppCategories.Communication,
        ["discordptb.exe"] = AppCategories.Communication,
        ["discordcanary.exe"] = AppCategories.Communication,
        ["vesktop.exe"] = AppCategories.Communication,
        ["slack.exe"] = AppCategories.Communication,
        ["teams.exe"] = AppCategories.Communication,
        ["ms-teams.exe"] = AppCategories.Communication,
        ["zoom.exe"] = AppCategories.Communication,
        ["telegram.exe"] = AppCategories.Communication,
        ["whatsapp.exe"] = AppCategories.Communication,
        ["whatsapp.root.exe"] = AppCategories.Communication,
        ["messenger.exe"] = AppCategories.Communication,
        ["signal.exe"] = AppCategories.Communication,
        ["viber.exe"] = AppCategories.Communication,
        ["line.exe"] = AppCategories.Communication,
        ["skype.exe"] = AppCategories.Communication,
        ["wechat.exe"] = AppCategories.Communication,
        ["qq.exe"] = AppCategories.Communication,
        ["lark.exe"] = AppCategories.Communication,
        ["feishu.exe"] = AppCategories.Communication,
        ["dingtalk.exe"] = AppCategories.Communication,
        ["element.exe"] = AppCategories.Communication,
        ["beeper.exe"] = AppCategories.Communication,
        ["guilded.exe"] = AppCategories.Communication,
        ["ts3client_win64.exe"] = AppCategories.Communication,
        ["outlook.exe"] = AppCategories.Communication,
        ["olk.exe"] = AppCategories.Communication,
        ["thunderbird.exe"] = AppCategories.Communication,
        ["mailbird.exe"] = AppCategories.Communication,
        ["mailspring.exe"] = AppCategories.Communication,
        ["hxoutlook.exe"] = AppCategories.Communication,
        ["phoneexperiencehost.exe"] = AppCategories.Communication,

        // Productivity
        ["winword.exe"] = AppCategories.Productivity,
        ["excel.exe"] = AppCategories.Productivity,
        ["powerpnt.exe"] = AppCategories.Productivity,
        ["onenote.exe"] = AppCategories.Productivity,
        ["msaccess.exe"] = AppCategories.Productivity,
        ["mspub.exe"] = AppCategories.Productivity,
        ["visio.exe"] = AppCategories.Productivity,
        ["winproj.exe"] = AppCategories.Productivity,
        ["soffice.bin"] = AppCategories.Productivity,
        ["soffice.exe"] = AppCategories.Productivity,
        ["swriter.exe"] = AppCategories.Productivity,
        ["scalc.exe"] = AppCategories.Productivity,
        ["simpress.exe"] = AppCategories.Productivity,
        ["wps.exe"] = AppCategories.Productivity,
        ["et.exe"] = AppCategories.Productivity,
        ["wpp.exe"] = AppCategories.Productivity,
        ["notion.exe"] = AppCategories.Productivity,
        ["obsidian.exe"] = AppCategories.Productivity,
        ["logseq.exe"] = AppCategories.Productivity,
        ["anytype.exe"] = AppCategories.Productivity,
        ["evernote.exe"] = AppCategories.Productivity,
        ["joplin.exe"] = AppCategories.Productivity,
        ["todoist.exe"] = AppCategories.Productivity,
        ["ticktick.exe"] = AppCategories.Productivity,
        ["todo.exe"] = AppCategories.Productivity,
        ["linear.exe"] = AppCategories.Productivity,
        ["clickup.exe"] = AppCategories.Productivity,
        ["trello.exe"] = AppCategories.Productivity,
        ["asana.exe"] = AppCategories.Productivity,
        ["miro.exe"] = AppCategories.Productivity,
        ["notepad.exe"] = AppCategories.Productivity,
        ["wordpad.exe"] = AppCategories.Productivity,
        ["acrobat.exe"] = AppCategories.Productivity,
        ["acrord32.exe"] = AppCategories.Productivity,
        ["foxitpdfreader.exe"] = AppCategories.Productivity,
        ["foxitpdfeditor.exe"] = AppCategories.Productivity,
        ["sumatrapdf.exe"] = AppCategories.Productivity,
        ["calculatorapp.exe"] = AppCategories.Productivity,
        ["calc.exe"] = AppCategories.Productivity,
        ["anki.exe"] = AppCategories.Productivity,
        ["calibre.exe"] = AppCategories.Productivity,
        ["zotero.exe"] = AppCategories.Productivity,
        ["mendeley desktop.exe"] = AppCategories.Productivity,
        ["1password.exe"] = AppCategories.Productivity,
        ["bitwarden.exe"] = AppCategories.Productivity,
        ["keepass.exe"] = AppCategories.Productivity,
        ["keepassxc.exe"] = AppCategories.Productivity,
        ["claude.exe"] = AppCategories.Productivity,
        ["chatgpt.exe"] = AppCategories.Productivity,

        // Design & Creative
        ["figma.exe"] = AppCategories.Design,
        ["canva.exe"] = AppCategories.Design,
        ["blender.exe"] = AppCategories.Design,
        ["photoshop.exe"] = AppCategories.Design,
        ["illustrator.exe"] = AppCategories.Design,
        ["indesign.exe"] = AppCategories.Design,
        ["lightroom.exe"] = AppCategories.Design,
        ["lightroomcc.exe"] = AppCategories.Design,
        ["premiere pro.exe"] = AppCategories.Design,
        ["adobe premiere pro.exe"] = AppCategories.Design,
        ["afterfx.exe"] = AppCategories.Design,
        ["audition.exe"] = AppCategories.Design,
        ["xd.exe"] = AppCategories.Design,
        ["resolve.exe"] = AppCategories.Design,
        ["capcut.exe"] = AppCategories.Design,
        ["filmora.exe"] = AppCategories.Design,
        ["vegas210.exe"] = AppCategories.Design,
        ["clipstudiopaint.exe"] = AppCategories.Design,
        ["gimp-2.10.exe"] = AppCategories.Design,
        ["gimp-3.0.exe"] = AppCategories.Design,
        ["gimp.exe"] = AppCategories.Design,
        ["inkscape.exe"] = AppCategories.Design,
        ["krita.exe"] = AppCategories.Design,
        ["aseprite.exe"] = AppCategories.Design,
        ["paintdotnet.exe"] = AppCategories.Design,
        ["mspaint.exe"] = AppCategories.Design,
        ["photos.exe"] = AppCategories.Design,
        ["microsoft.photos.exe"] = AppCategories.Design,
        ["photo.exe"] = AppCategories.Design,
        ["designer.exe"] = AppCategories.Design,
        ["publisher.exe"] = AppCategories.Design,
        ["maya.exe"] = AppCategories.Design,
        ["3dsmax.exe"] = AppCategories.Design,
        ["zbrush.exe"] = AppCategories.Design,
        ["cinema 4d.exe"] = AppCategories.Design,
        ["acad.exe"] = AppCategories.Design,
        ["audacity.exe"] = AppCategories.Design,
        ["fl64.exe"] = AppCategories.Design,
        ["fl.exe"] = AppCategories.Design,
        ["ableton live 11 suite.exe"] = AppCategories.Design,
        ["ableton live 12 suite.exe"] = AppCategories.Design,
        ["reaper.exe"] = AppCategories.Design,
        ["handbrake.exe"] = AppCategories.Design,
        ["davinci resolve.exe"] = AppCategories.Design,

        // Media & Games
        ["spotify.exe"] = AppCategories.MediaAndGames,
        ["applemusic.exe"] = AppCategories.MediaAndGames,
        ["itunes.exe"] = AppCategories.MediaAndGames,
        ["tidal.exe"] = AppCategories.MediaAndGames,
        ["foobar2000.exe"] = AppCategories.MediaAndGames,
        ["musicbee.exe"] = AppCategories.MediaAndGames,
        ["winamp.exe"] = AppCategories.MediaAndGames,
        ["vlc.exe"] = AppCategories.MediaAndGames,
        ["mpv.exe"] = AppCategories.MediaAndGames,
        ["mpc-hc64.exe"] = AppCategories.MediaAndGames,
        ["mpc-be64.exe"] = AppCategories.MediaAndGames,
        ["potplayermini64.exe"] = AppCategories.MediaAndGames,
        ["microsoft.media.player.exe"] = AppCategories.MediaAndGames,
        ["wmplayer.exe"] = AppCategories.MediaAndGames,
        ["plex.exe"] = AppCategories.MediaAndGames,
        ["jellyfinmediaplayer.exe"] = AppCategories.MediaAndGames,
        ["kodi.exe"] = AppCategories.MediaAndGames,
        ["stremio.exe"] = AppCategories.MediaAndGames,
        ["obs64.exe"] = AppCategories.MediaAndGames,
        ["obs32.exe"] = AppCategories.MediaAndGames,
        ["streamlabs obs.exe"] = AppCategories.MediaAndGames,
        ["medal.exe"] = AppCategories.MediaAndGames,
        ["steam.exe"] = AppCategories.MediaAndGames,
        ["steamwebhelper.exe"] = AppCategories.MediaAndGames,
        ["epicgameslauncher.exe"] = AppCategories.MediaAndGames,
        ["riotclientux.exe"] = AppCategories.MediaAndGames,
        ["riotclientservices.exe"] = AppCategories.MediaAndGames,
        ["leagueclientux.exe"] = AppCategories.MediaAndGames,
        ["league of legends.exe"] = AppCategories.MediaAndGames,
        ["valorant.exe"] = AppCategories.MediaAndGames,
        ["valorant-win64-shipping.exe"] = AppCategories.MediaAndGames,
        ["battle.net.exe"] = AppCategories.MediaAndGames,
        ["xboxpcapp.exe"] = AppCategories.MediaAndGames,
        ["galaxyclient.exe"] = AppCategories.MediaAndGames,
        ["upc.exe"] = AppCategories.MediaAndGames,
        ["eadesktop.exe"] = AppCategories.MediaAndGames,
        ["playnite.desktopapp.exe"] = AppCategories.MediaAndGames,
        ["curseforge.exe"] = AppCategories.MediaAndGames,
        ["overwolf.exe"] = AppCategories.MediaAndGames,
        ["robloxplayerbeta.exe"] = AppCategories.MediaAndGames,
        ["minecraft.exe"] = AppCategories.MediaAndGames,
        ["minecraftlauncher.exe"] = AppCategories.MediaAndGames,
        ["genshinimpact.exe"] = AppCategories.MediaAndGames,
        ["starrail.exe"] = AppCategories.MediaAndGames,
        ["zenlesszonezero.exe"] = AppCategories.MediaAndGames,
        ["cs2.exe"] = AppCategories.MediaAndGames,
        ["dota2.exe"] = AppCategories.MediaAndGames,
        ["r5apex.exe"] = AppCategories.MediaAndGames,
        ["fortniteclient-win64-shipping.exe"] = AppCategories.MediaAndGames,
        ["overwatch.exe"] = AppCategories.MediaAndGames,
        ["gta5.exe"] = AppCategories.MediaAndGames,
        ["cyberpunk2077.exe"] = AppCategories.MediaAndGames,
        ["eldenring.exe"] = AppCategories.MediaAndGames,
        ["bg3.exe"] = AppCategories.MediaAndGames,
        ["bg3_dx11.exe"] = AppCategories.MediaAndGames,
        ["hades.exe"] = AppCategories.MediaAndGames,
        ["hades2.exe"] = AppCategories.MediaAndGames,
        ["stardew valley.exe"] = AppCategories.MediaAndGames,
        ["terraria.exe"] = AppCategories.MediaAndGames,
        ["osu!.exe"] = AppCategories.MediaAndGames,

        // System & Utilities
        ["explorer.exe"] = AppCategories.System,
        ["systemsettings.exe"] = AppCategories.System,
        ["taskmgr.exe"] = AppCategories.System,
        ["control.exe"] = AppCategories.System,
        ["snippingtool.exe"] = AppCategories.System,
        ["sharex.exe"] = AppCategories.System,
        ["greenshot.exe"] = AppCategories.System,
        ["lightshot.exe"] = AppCategories.System,
        ["winstore.app.exe"] = AppCategories.System,
        ["mmc.exe"] = AppCategories.System,
        ["regedit.exe"] = AppCategories.System,
        ["msconfig.exe"] = AppCategories.System,
        ["perfmon.exe"] = AppCategories.System,
        ["resmon.exe"] = AppCategories.System,
        ["mstsc.exe"] = AppCategories.System,
        ["anydesk.exe"] = AppCategories.System,
        ["teamviewer.exe"] = AppCategories.System,
        ["parsec.exe"] = AppCategories.System,
        ["rustdesk.exe"] = AppCategories.System,
        ["7zfm.exe"] = AppCategories.System,
        ["winrar.exe"] = AppCategories.System,
        ["everything.exe"] = AppCategories.System,
        ["powertoys.settings.exe"] = AppCategories.System,
        ["powertoys.exe"] = AppCategories.System,
        ["procexp64.exe"] = AppCategories.System,
        ["processhacker.exe"] = AppCategories.System,
        ["systeminformer.exe"] = AppCategories.System,
        ["wiztree64.exe"] = AppCategories.System,
        ["treesizefree.exe"] = AppCategories.System,
        ["hwinfo64.exe"] = AppCategories.System,
        ["cpuz.exe"] = AppCategories.System,
        ["msiafterburner.exe"] = AppCategories.System,
        ["rufus.exe"] = AppCategories.System,
        ["onedrive.exe"] = AppCategories.System,
        ["dropbox.exe"] = AppCategories.System,
        ["googledrivefs.exe"] = AppCategories.System,
        ["tailscale-ipn.exe"] = AppCategories.System,
        ["cloudflare warp.exe"] = AppCategories.System,
        ["nordvpn.exe"] = AppCategories.System,
        ["protonvpn.exe"] = AppCategories.System,
        ["wireguard.exe"] = AppCategories.System,
        ["msiexec.exe"] = AppCategories.System,
        ["screentime.exe"] = AppCategories.System
    };

    private static readonly (string Fragment, string Category)[] PathHints =
    [
        // Games & Media paths (check before generic Program Files)
        (@"\steamapps\common\", AppCategories.MediaAndGames),
        (@"\epic games\", AppCategories.MediaAndGames),
        (@"\riot games\", AppCategories.MediaAndGames),
        (@"\gog galaxy\games\", AppCategories.MediaAndGames),
        (@"\gog games\", AppCategories.MediaAndGames),
        (@"\xboxgames\", AppCategories.MediaAndGames),
        (@"\ubisoft game launcher\games\", AppCategories.MediaAndGames),
        (@"\ea games\", AppCategories.MediaAndGames),
        (@"\origin games\", AppCategories.MediaAndGames),
        (@"\battle.net\", AppCategories.MediaAndGames),
        (@"\blizzard\", AppCategories.MediaAndGames),
        (@"\hoyoverse\", AppCategories.MediaAndGames),
        (@"\genshin impact\", AppCategories.MediaAndGames),
        (@"\roblox\", AppCategories.MediaAndGames),
        (@"\minecraft\", AppCategories.MediaAndGames),
        (@"\obs-studio\", AppCategories.MediaAndGames),

        // Development paths
        (@"\jetbrains\", AppCategories.Development),
        (@"\microsoft visual studio\", AppCategories.Development),
        (@"\microsoft vs code\", AppCategories.Development),
        (@"\android\android studio\", AppCategories.Development),
        (@"\docker\", AppCategories.Development),
        (@"\git\", AppCategories.Development),
        (@"\nodejs\", AppCategories.Development),
        (@"\python\", AppCategories.Development),
        (@"\unity\hub\", AppCategories.Development),
        (@"\unity\", AppCategories.Development),
        (@"\unreal engine\", AppCategories.Development),
        (@"\postman\", AppCategories.Development),
        (@"\dbeaver\", AppCategories.Development),

        // Design & Creative paths
        (@"\adobe\adobe photoshop", AppCategories.Design),
        (@"\adobe\adobe illustrator", AppCategories.Design),
        (@"\adobe\adobe premiere", AppCategories.Design),
        (@"\adobe\adobe after effects", AppCategories.Design),
        (@"\adobe\adobe indesign", AppCategories.Design),
        (@"\adobe\adobe lightroom", AppCategories.Design),
        (@"\adobe\adobe audition", AppCategories.Design),
        (@"\blackmagic design\davinci resolve\", AppCategories.Design),
        (@"\blender foundation\", AppCategories.Design),
        (@"\affinity\", AppCategories.Design),
        (@"\autodesk\", AppCategories.Design),
        (@"\image-line\fl studio", AppCategories.Design),
        (@"\ableton\", AppCategories.Design),
        (@"\capcut\", AppCategories.Design),
        (@"\gimp ", AppCategories.Design),
        (@"\krita\", AppCategories.Design),
        (@"\inkscape\", AppCategories.Design),
        (@"\celsys\clip studio", AppCategories.Design),

        // Productivity paths
        (@"\microsoft office\", AppCategories.Productivity),
        (@"\libreoffice\", AppCategories.Productivity),
        (@"\wps office\", AppCategories.Productivity),
        (@"\adobe\acrobat", AppCategories.Productivity),
        (@"\obsidian\", AppCategories.Productivity),
        (@"\notion\", AppCategories.Productivity),

        // Communication paths
        (@"\discord\", AppCategories.Communication),
        (@"\slack\", AppCategories.Communication),
        (@"\zoom\", AppCategories.Communication),
        (@"\telegram desktop\", AppCategories.Communication),
        (@"\mozilla thunderbird\", AppCategories.Communication),

        // Browsing paths
        (@"\google\chrome\", AppCategories.Browsing),
        (@"\microsoft\edge\", AppCategories.Browsing),
        (@"\mozilla firefox\", AppCategories.Browsing),
        (@"\bravesoftware\", AppCategories.Browsing),
        (@"\vivaldi\", AppCategories.Browsing),
        (@"\opera\", AppCategories.Browsing),

        // System paths (checked last so dev tools in System32 like cmd/powershell already matched)
        (@"\windows\system32\", AppCategories.System),
        (@"\windows\syswow64\", AppCategories.System),
        (@"\windows\systemapps\", AppCategories.System),
        (@"\windows\immersivecontrolpanel\", AppCategories.System),
        (@"\powertoys\", AppCategories.System)
    ];

    public static string InferCategory(string? executableName, string? displayName = null, string? executablePath = null)
    {
        if (!string.IsNullOrWhiteSpace(executableName))
        {
            var norm = ScreenTimeRepository.NormalizeExecutable(executableName);
            if (KnownExecutableCategories.TryGetValue(norm, out var category))
            {
                return category;
            }

            // Common Unreal/Unity/game shipping binary suffix conventions
            if (norm.EndsWith("-win64-shipping.exe", StringComparison.OrdinalIgnoreCase) ||
                norm.EndsWith("-win32-shipping.exe", StringComparison.OrdinalIgnoreCase) ||
                norm.EndsWith("_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
                norm.EndsWith("_dx12.exe", StringComparison.OrdinalIgnoreCase))
            {
                return AppCategories.MediaAndGames;
            }
        }

        // Check executable install directory hints (very accurate for Steam/Epic/Riot/JetBrains/Adobe/Office)
        var pathMatch = InferFromPath(executablePath);
        if (pathMatch is not null)
        {
            return pathMatch;
        }

        // Check display name keywords & known product names (covers UWP & protected apps like "Valorant")
        var displayMatch = InferFromDisplayName(displayName);
        if (displayMatch is not null)
        {
            return displayMatch;
        }

        // Inspect PE FileVersionInfo metadata (CompanyName / ProductName / FileDescription) if file exists
        var peMatch = InferFromPeMetadata(executablePath);
        if (peMatch is not null)
        {
            return peMatch;
        }

        return AppCategories.Other;
    }

    public static string? InferFromPath(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        var normalizedPath = executablePath.Replace('/', '\\');
        foreach (var (fragment, category) in PathHints)
        {
            if (normalizedPath.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return category;
            }
        }

        return null;
    }

    public static string? InferFromDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var d = displayName.Trim();

        // Specific creative/media "Studio" exceptions MUST be checked before generic dev "Studio"
        if (ContainsAny(d, "OBS Studio", "Streamlabs", "FL Studio", "Clip Studio", "DaVinci Resolve", "Adobe ", "Photoshop", "Illustrator", "Premiere", "After Effects", "Lightroom", "Blender", "Figma", "Canva", "CapCut", "Krita", "GIMP", "Inkscape", "Aseprite", "Audacity", "Ableton", "Reaper", "Affinity "))
        {
            return ContainsAny(d, "OBS Studio", "Streamlabs")
                ? AppCategories.MediaAndGames
                : AppCategories.Design;
        }

        // Well-known games / media titles (helpful for protected-title.app and UWP apps)
        if (ContainsAny(d, "Valorant", "League of Legends", "Counter-Strike", "Minecraft", "Roblox", "Genshin Impact", "Honkai", "Fortnite", "Apex Legends", "Overwatch", "Elden Ring", "Baldur's Gate", "Cyberpunk", "Grand Theft Auto", "Steam", "Epic Games", "Xbox", "Spotify", "Apple Music", "YouTube Music", "Netflix", "Prime Video", "Twitch", "Media Player", "Movies & TV", "VLC"))
        {
            return AppCategories.MediaAndGames;
        }

        // Browsers
        if (ContainsAny(d, "Browser", "Google Chrome", "Microsoft Edge", "Firefox", "Brave", "Vivaldi", "Opera", "Arc ", "Zen "))
        {
            return AppCategories.Browsing;
        }

        // Communication
        if (ContainsAny(d, "Discord", "Slack", "Microsoft Teams", "Zoom", "Telegram", "WhatsApp", "Messenger", "Signal", "Skype", "Outlook", "Thunderbird", "Mail", "Phone Link"))
        {
            return AppCategories.Communication;
        }

        // Development (specific IDE / dev terms — NOT bare "Studio")
        if (ContainsAny(d, "Visual Studio", "VS Code", "Android Studio", "IntelliJ", "PyCharm", "WebStorm", "Rider", "GoLand", "CLion", "DataGrip", "PhpStorm", "RubyMine", "Terminal", "PowerShell", "Command Prompt", "GitHub", "GitKraken", "Git Bash", "Docker", "Postman", "Insomnia", "DBeaver", "Sublime Text", "Notepad++", "Unity", "Unreal Editor", "Godot", "Wireshark", "FileZilla", "WinSCP", "PuTTY", "SQL Server", "Azure Data Studio"))
        {
            return AppCategories.Development;
        }

        // Productivity
        if (ContainsAny(d, "Microsoft Word", "Microsoft Excel", "Microsoft PowerPoint", "OneNote", "LibreOffice", "WPS Office", "Notion", "Obsidian", "Evernote", "Todoist", "TickTick", "To Do", "Calendar", "Notepad", "Calculator", "Acrobat", "PDF", "1Password", "Bitwarden", "KeePass", "Anki", "Clock"))
        {
            return AppCategories.Productivity;
        }

        // System & Utilities
        if (ContainsAny(d, "Windows Settings", "Settings", "Task Manager", "File Explorer", "Control Panel", "Registry Editor", "Device Manager", "Snipping Tool", "Microsoft Store", "PowerToys", "Windows Security", "Remote Desktop", "ShareX", "7-Zip", "WinRAR", "ScreenTime"))
        {
            return AppCategories.System;
        }

        return null;
    }

    private static string? InferFromPeMetadata(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        return PeCategoryCache.GetOrAdd(executablePath, path =>
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var info = FileVersionInfo.GetVersionInfo(path);
                var combined = $"{info.CompanyName} {info.ProductName} {info.FileDescription}".Trim();
                if (string.IsNullOrWhiteSpace(combined))
                {
                    return null;
                }

                // Check company/product clues
                if (ContainsAny(combined, "Riot Games", "Valve", "Epic Games", "Blizzard", "Electronic Arts", "Ubisoft", "miHoYo", "HoYoverse", "Mojang", "Roblox", "Unity Technologies", "Unreal Engine"))
                {
                    // Unity/Unreal *Editor* already matched earlier; runtime game binaries map to Media & Games
                    return ContainsAny(combined, "Editor", "Hub") ? AppCategories.Development : AppCategories.MediaAndGames;
                }

                if (ContainsAny(combined, "JetBrains", "GitHub", "Docker", "Postman", "Sublime HQ"))
                {
                    return AppCategories.Development;
                }

                if (ContainsAny(combined, "Adobe", "Blackmagic Design", "Serif", "Autodesk", "Blender", "Figma", "Canva", "Image-Line", "Ableton"))
                {
                    return ContainsAny(combined, "Acrobat", "Reader") ? AppCategories.Productivity : AppCategories.Design;
                }

                if (ContainsAny(combined, "Mozilla", "Brave Software", "Vivaldi", "Opera Software"))
                {
                    return ContainsAny(combined, "Thunderbird") ? AppCategories.Communication : AppCategories.Browsing;
                }

                if (ContainsAny(combined, "Discord", "Slack", "Zoom Video", "Telegram", "WhatsApp"))
                {
                    return AppCategories.Communication;
                }

                if (ContainsAny(combined, "Spotify", "VideoLAN"))
                {
                    return AppCategories.MediaAndGames;
                }

                return InferFromDisplayName(info.ProductName) ?? InferFromDisplayName(info.FileDescription);
            }
            catch
            {
                return null;
            }
        });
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
}
