using System.Diagnostics;
using System.IO;

namespace AnimTesterLauncher.Services;

internal static class GameLauncher
{
    public static Process StartOriginalGame(string executablePath, params string[] enabledMods)
    {
        if (!File.Exists(executablePath))
        {
            throw new FileNotFoundException("O executável do SM64CoopDX não foi encontrado.", executablePath);
        }

        string gameFolder = Path.GetDirectoryName(Path.GetFullPath(executablePath))
            ?? throw new InvalidOperationException("Não foi possível determinar a pasta do jogo.");

        var startInfo = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(executablePath),
            WorkingDirectory = gameFolder,
            UseShellExecute = false
        };

        // Use SM64CoopDX's native mod activation argument. The values are the
        // real relative folder names discovered by the game's normal mod loader.
        foreach (string modName in enabledMods)
        {
            if (string.IsNullOrWhiteSpace(modName))
            {
                continue;
            }

            foreach (char character in modName)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_')
                {
                    throw new ArgumentException("Nome de mod inválido para --enable-mod.", nameof(enabledMods));
                }
            }

            startInfo.ArgumentList.Add("--enable-mod");
            startInfo.ArgumentList.Add(modName);
        }

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("O Windows não conseguiu iniciar o SM64CoopDX.");
    }
}
