using System.IO;

namespace AnimTesterLauncher.Services;

internal static class ModInstaller
{
    public static string GetBundledModFolder()
        => Path.Combine(AppContext.BaseDirectory, "mods", "anim-tester");

    public static string GetInstalledModFolder(string userDataFolder)
        => Path.Combine(userDataFolder, "mods", "anim-tester");

    public static bool IsBundledModReady()
        => File.Exists(Path.Combine(GetBundledModFolder(), "main.lua"));

    public static bool IsInstalled(string userDataFolder)
        => File.Exists(Path.Combine(GetInstalledModFolder(userDataFolder), "main.lua"));

    public static void InstallOrUpdate(string userDataFolder)
    {
        string source = GetBundledModFolder();
        string mainLua = Path.Combine(source, "main.lua");
        if (!File.Exists(mainLua))
        {
            throw new FileNotFoundException(
                "O pacote não contém mods\\anim-tester\\main.lua. Adicione o código original completo do Anim-Tester ao repositório antes de instalar.",
                mainLua);
        }

        string destination = GetInstalledModFolder(userDataFolder);
        Directory.CreateDirectory(destination);
        CopyFilesWithoutFollowingLinks(source, destination);
    }

    private static void CopyFilesWithoutFollowingLinks(string source, string destination)
    {
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly))
        {
            string target = Path.Combine(destination, Path.GetFileName(file));
            File.Copy(file, target, overwrite: true);
        }

        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.TopDirectoryOnly))
        {
            FileAttributes attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            string targetDirectory = Path.Combine(destination, Path.GetFileName(directory));
            Directory.CreateDirectory(targetDirectory);
            CopyFilesWithoutFollowingLinks(directory, targetDirectory);
        }
    }
}
