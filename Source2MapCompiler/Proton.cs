using System.Diagnostics;
using System.IO;
using System.Linq;
using ValveKeyValue;
using ValveResourceFormat.IO;

namespace Source2MapCompiler;

internal sealed record ProtonInstall(string Name, string Path);
internal sealed record ProtonSetup(string Proton, string Prefix, string SteamFolder, string Environment);

internal static class Proton
{
    private static readonly Dictionary<Game, int> AppIds = new()
    {
        [Game.Cs2] = 730,
        [Game.Dota2] = 570,
        [Game.HalfLifeAlyx] = 546560,
        [Game.Deadlock] = 1422450,
        [Game.SteamVrHome] = 250820,
        [Game.SteamVR] = 250820,
    };

    // bandaid for OIDN
    public const string DefaultEnvironment = "PROTON_NVIDIA_NVCUDA=1 OIDN_DEFAULT_DEVICE=cpu OIDN_DEVICE_CUDA=0";
    public const string RenderArguments = "-vulkan -gpuraytracing";

    public static int? AppId(Game game)
    {
        return AppIds.TryGetValue(game, out var id) ? id : null;
    }

    // Every proton found
    public static List<ProtonInstall> Installed()
    {
        List<ProtonInstall> found = [];

        try
        {
            found.AddRange(GameFolderLocator.FindAllSteamGames()
                .Select(app => new ProtonInstall(app.AppName, Path.Combine(app.GamePath, "proton")))
                .Where(proton => File.Exists(proton.Path)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // no steam i guess
        }

        string[] toolFolders =
        [
            Path.Combine(SteamFolder() ?? "", "compatibilitytools.d"),
            "/usr/share/steam/compatibilitytools.d",
        ];

        foreach (var folder in toolFolders.Where(Directory.Exists))
        {
            found.AddRange(Directory.GetDirectories(folder)
                .Where(tool => File.Exists(Path.Combine(tool, "proton")))
                .Select(tool => new ProtonInstall(DisplayName(tool), Path.Combine(tool, "proton"))));
        }

        return
        [
            .. found
                .DistinctBy(proton => proton.Path, StringComparer.Ordinal)
                .OrderBy(proton => proton.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    // from compatibilitytool.vdf or folders name when it has nothing
    private static string DisplayName(string tool)
    {
        var folderName = Path.GetFileName(tool);
        var definition = Path.Combine(tool, "compatibilitytool.vdf");

        if (!File.Exists(definition))
        {
            return folderName;
        }

        try
        {
            using var stream = File.OpenRead(definition);
            var root = KVSerializer.Create(KVSerializationFormat.KeyValues1Text).Deserialize(stream, KVSerializerOptions.DefaultOptions).Root;

            if (root.TryGetValue("compat_tools", out var tools) && tools.IsCollection)
            {
                foreach (var (_, compatTool) in tools.Children)
                {
                    if (compatTool.IsCollection && compatTool.TryGetValue("display_name", out var name) && (string)name is { Length: > 0 } displayName)
                    {
                        return displayName;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or KeyValueException)
        {}

        return folderName;
    }

    // This might be a bit wonky
    public static ProtonInstall? Default()
    {
        var installed = Installed();

        return installed.FirstOrDefault(proton => proton.Name == "Proton - Experimental")
            ?? installed.OrderByDescending(proton => proton.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    public static string? SteamFolder()
    {
        try
        {
            return GameFolderLocator.SteamPath is { Length: > 0 } steam && Directory.Exists(steam) ? steam : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string? DefaultPrefix(string toolsFolder, Game game)
    {
        if (AppId(game) is not { } appId)
        {
            return null;
        }

        for (var folder = new DirectoryInfo(toolsFolder); folder != null; folder = folder.Parent)
        {
            if (folder.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(folder.FullName, "compatdata", appId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return null;
    }

    private static string InstallFolder(string toolsFolder)
    {
        return Directory.GetParent(toolsFolder)?.Parent?.Parent?.FullName ?? toolsFolder;
    }

    //Z: drive
    public static string WinePath(string path)
    {
        return "Z:" + Path.GetFullPath(path).Replace('/', '\\');
    }

    public static string WinePathIfLinux(string path)
    {
        return path.StartsWith('/') ? WinePath(path) : path;
    }

    public static string WineMapList(string list)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Source2MapCompiler");
        var wineList = Path.Combine(folder, Path.GetFileName(list));

        Directory.CreateDirectory(folder);
        File.WriteAllLines(wineList, MapList.Read(list).Select(WinePathIfLinux));

        return wineList;
    }

    // runinprefix wont do the first time prefix setup like starting the game from steam does
    public static bool IsPrefixReady(string prefix)
    {
        return Directory.Exists(Path.Combine(prefix, "pfx", "drive_c"));
    }

    // Runs resourcecompiler through Proton in the prefix
    public static ProcessStartInfo StartInfo(ProtonSetup setup, string resourcecompiler, string arguments, Game game)
    {
        var toolsFolder = Path.GetDirectoryName(resourcecompiler)!;

        var info = new ProcessStartInfo(setup.Proton)
        {
            Arguments = $"runinprefix \"{resourcecompiler}\" {arguments}",
            WorkingDirectory = toolsFolder,
        };

        info.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = setup.SteamFolder;
        info.Environment["STEAM_COMPAT_DATA_PATH"] = setup.Prefix;
        info.Environment["STEAM_COMPAT_INSTALL_PATH"] = InstallFolder(toolsFolder);

        if (AppId(game) is { } appId)
        {
            var id = appId.ToString(System.Globalization.CultureInfo.InvariantCulture);

            info.Environment["SteamAppId"] = id;
            info.Environment["SteamGameId"] = id;
        }

        foreach (var (name, value) in EnvironmentVariables(setup.Environment))
        {
            info.Environment[name] = value;
        }

        return info;
    }

    // "PROTON_NVIDIA_NVCUDA=1 OIDN_DEFAULT_DEVICE=cpu"
    public static IEnumerable<(string Name, string Value)> EnvironmentVariables(string variables)
    {
        foreach (var variable in variables.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = variable.IndexOf('=', StringComparison.Ordinal);

            if (equals > 0)
            {
                yield return (variable[..equals], variable[(equals + 1)..]);
            }
        }
    }
}
