using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimTesterLauncher.Services;

internal sealed class PreparedLuaScript
{
    public string FilePath { get; }
    public string ChatCommand { get; }

    public PreparedLuaScript(string filePath, string chatCommand)
    {
        FilePath = filePath;
        ChatCommand = chatCommand;
    }
}

internal static class LuaRuntimeExecutor
{
    private const string NativeCommandMarker = "/luaf ";
    private const int MaxChatCommandLength = 450;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetShortPathNameW")]
    private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint bufferLength);

    public static bool SupportsNativeFileExecution(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            return false;

        byte[] marker = Encoding.ASCII.GetBytes(NativeCommandMarker);
        byte[] buffer = new byte[64 * 1024];
        int matched = 0;

        try
        {
            using var stream = new FileStream(executablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    byte current = buffer[i];
                    if (current == marker[matched])
                    {
                        matched++;
                        if (matched == marker.Length)
                            return true;
                    }
                    else
                    {
                        matched = current == marker[0] ? 1 : 0;
                    }
                }
            }
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        return false;
    }

    public static PreparedLuaScript Prepare(string source)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            throw new InvalidOperationException("O Windows não retornou a pasta AppData\\Local.");

        string scriptDirectory = Path.Combine(localAppData, "AnimTesterLauncher", "runtime-scripts");
        Directory.CreateDirectory(scriptDirectory);

        string fileName = "runtime-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") +
            "-" + Guid.NewGuid().ToString("N")[..8] + ".lua";
        string filePath = Path.Combine(scriptDirectory, fileName);

        try
        {
            File.WriteAllText(filePath, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string gamePath = GetGameCompatiblePath(filePath);
            string command = NativeCommandMarker + gamePath;
            if (command.Length > MaxChatCommandLength)
                throw new InvalidOperationException("O caminho do arquivo é longo demais para o comando de chat do jogo.");

            return new PreparedLuaScript(filePath, command);
        }
        catch
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
            throw;
        }
    }

    private static string GetGameCompatiblePath(string filePath)
    {
        string? shortPath = TryGetShortPath(filePath);
        string candidate = !string.IsNullOrWhiteSpace(shortPath) ? shortPath : filePath;

        foreach (char character in candidate)
        {
            if (character > 0x7F)
            {
                throw new InvalidOperationException(
                    "O caminho do arquivo contém caracteres que o comando nativo do jogo pode não interpretar. " +
                    "O Windows não forneceu um caminho curto compatível (nome 8.3).");
            }
        }

        return candidate;
    }

    private static string? TryGetShortPath(string filePath)
    {
        var buffer = new StringBuilder(32768);
        uint length = GetShortPathName(filePath, buffer, (uint)buffer.Capacity);
        if (length == 0 || length >= buffer.Capacity)
            return null;

        return buffer.ToString();
    }
}
