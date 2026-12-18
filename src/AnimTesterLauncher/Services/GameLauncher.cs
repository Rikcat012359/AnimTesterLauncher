using System.Diagnostics;
using System.IO;

namespace AnimTesterLauncher.Services;

internal static class GameLauncher
{
    public static Process StartOriginalGame(string executablePath)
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
            UseShellExecute = true
        };

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("O Windows não conseguiu iniciar o SM64CoopDX.");
    }
}
