using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace AnimTesterLauncher.Services;

internal static class GitHubModLoader
{
    private sealed record RemoteModSpec(
        string FolderName,
        string RawUrl,
        string ExpectedGitBlobSha,
        string RequiredMetadata,
        string[] RequiredTokens);

    private static readonly HttpClient Http = CreateHttpClient();

    // Immutable commit URLs pin these downloads to the exact reviewed Lua sources.
    // Git blob IDs are checked before any file is installed.
    private static readonly RemoteModSpec[] Mods =
    {
        new(
            "anim-tester",
            "https://raw.githubusercontent.com/Rikcat012359/AnimTesterLauncher/a4a7fce691931b8dd7627ce4c5aea151ab471a89/mods/anim-tester/main.lua",
            "bac39a47251a667cab9d7c04190701fd6cee52a4",
            "-- name: Anim-Tester",
            new[] { "hook_chat_command(\"anim-test\"", "HOOK_ON_HUD_RENDER", "HOOK_BEFORE_MARIO_UPDATE" }),
        new(
            "speedometer",
            "https://raw.githubusercontent.com/Rikcat012359/AnimTesterLauncher/38be90aa779597ff8f2335e7da6c160062668035/mods/speedometer/main.lua",
            "b2086de31f9d6998f6c358eb29faa195db771aaf",
            "-- name: Speedometer",
            new[] { "hook_mod_menu_checkbox(", "HOOK_ON_HUD_RENDER", "local m = gMarioStates[0]", "return m.forwardVel or 0" })
    };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("SM64CoopDX-Controller", "1.0"));
        return client;
    }

    public static bool IsInstalled(string userDataFolder, string modName)
    {
        RemoteModSpec? spec = Mods.FirstOrDefault(
            item => string.Equals(item.FolderName, modName, StringComparison.OrdinalIgnoreCase));
        if (spec is null)
        {
            return false;
        }

        string path = GetInstalledPath(userDataFolder, spec);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            return string.Equals(
                ComputeGitBlobSha(File.ReadAllBytes(path)),
                spec.ExpectedGitBlobSha,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async Task<string> InstallOrUpdateAllAsync(string userDataFolder)
    {
        // Download and verify every source before replacing either installed script.
        var downloaded = await Task.WhenAll(Mods.Select(DownloadAndVerifyAsync));

        foreach (var item in downloaded)
        {
            string destination = GetInstalledPath(userDataFolder, item.Spec);
            string directory = Path.GetDirectoryName(destination)
                ?? throw new InvalidOperationException("Não foi possível determinar a pasta de destino do mod.");
            Directory.CreateDirectory(directory);

            string temporaryPath = destination + ".download";
            try
            {
                await File.WriteAllBytesAsync(temporaryPath, item.Content);
                File.Move(temporaryPath, destination, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        return "Anim-Tester e Speedometer foram baixados do GitHub e tiveram seus Git blob IDs verificados.";
    }

    private static async Task<(RemoteModSpec Spec, byte[] Content)> DownloadAndVerifyAsync(RemoteModSpec spec)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, spec.RawUrl);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

        using HttpResponseMessage response = await Http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long length && length > 512 * 1024)
        {
            throw new InvalidDataException($"O arquivo remoto de {spec.FolderName} excede o limite permitido.");
        }

        byte[] content = await response.Content.ReadAsByteArrayAsync();
        if (content.Length == 0 || content.Length > 512 * 1024)
        {
            throw new InvalidDataException($"O arquivo remoto de {spec.FolderName} está vazio ou é grande demais.");
        }

        string actualBlobSha = ComputeGitBlobSha(content);
        if (!string.Equals(actualBlobSha, spec.ExpectedGitBlobSha, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"A versão recebida de {spec.FolderName} não corresponde à revisão aprovada do GitHub. Nada foi instalado.");
        }

        string lua;
        try
        {
            lua = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(content);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException($"O script remoto de {spec.FolderName} não é UTF-8 válido.", ex);
        }

        if (!lua.StartsWith(spec.RequiredMetadata, StringComparison.Ordinal)
            || spec.RequiredTokens.Any(token => !lua.Contains(token, StringComparison.Ordinal)))
        {
            throw new InvalidDataException(
                $"O script remoto de {spec.FolderName} não passou pela verificação estrutural. Nada foi instalado.");
        }

        return (spec, content);
    }

    private static string GetInstalledPath(string userDataFolder, RemoteModSpec spec)
        => Path.Combine(userDataFolder, "mods", spec.FolderName, "main.lua");

    private static string ComputeGitBlobSha(byte[] content)
    {
        byte[] header = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        byte[] gitObject = new byte[header.Length + content.Length];
        Buffer.BlockCopy(header, 0, gitObject, 0, header.Length);
        Buffer.BlockCopy(content, 0, gitObject, header.Length, content.Length);
        return Convert.ToHexString(SHA1.HashData(gitObject)).ToLowerInvariant();
    }
}
