using System;
using System.IO;
using System.Linq;

namespace AnimTesterLauncher.Services;

internal static class Sm64CoopDxPaths
{
    public static string GetNativeUserDataFolder()
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(roaming))
        {
            throw new InvalidOperationException("O Windows não retornou a pasta AppData\\Roaming.");
        }

        string modernFolder = Path.Combine(roaming, "sm64coopdx");
        string legacyFolder = Path.Combine(roaming, "sm64ex-coop");

        // Mirrors the Windows lookup used by SM64CoopDX.
        if (DirectoryHasEntries(modernFolder))
        {
            return Path.GetFullPath(modernFolder);
        }

        if (DirectoryHasEntries(legacyFolder))
        {
            return Path.GetFullPath(legacyFolder);
        }

        return Path.GetFullPath(modernFolder);
    }

    public static bool IsNativeUserDataFolder(string? selectedFolder, out string expectedFolder)
    {
        expectedFolder = GetNativeUserDataFolder();
        if (string.IsNullOrWhiteSpace(selectedFolder))
        {
            return false;
        }

        try
        {
            return PathsEqual(selectedFolder, expectedFolder);
        }
        catch
        {
            return false;
        }
    }

    public static bool PathsEqual(string left, string right)
    {
        string normalizedLeft = Path.TrimEndingDirectorySeparator(Path.GetFullPath(left));
        string normalizedRight = Path.TrimEndingDirectorySeparator(Path.GetFullPath(right));
        return string.Equals(normalizedLeft, normalizedRight, StringComparison.OrdinalIgnoreCase);
    }

    public static string? FindGameExecutable(string? gameFolder)
    {
        if (string.IsNullOrWhiteSpace(gameFolder) || !Directory.Exists(gameFolder))
        {
            return null;
        }

        try
        {
            return Directory.EnumerateFiles(gameFolder, "*.exe", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(path => string.Equals(
                    Path.GetFileName(path), "sm64coopdx.exe", StringComparison.OrdinalIgnoreCase));
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool DirectoryHasEntries(string path)
    {
        try
        {
            return Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
