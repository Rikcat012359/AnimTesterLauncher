using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AnimTesterLauncher.Services;

internal static class GitHubModLoader
{
    private const string ManifestUrl =
        "https://raw.githubusercontent.com/Rikcat012359/AnimTesterLauncher/main/mods/manifest.json";
    private const string RawBaseUrl =
        "https://raw.githubusercontent.com/Rikcat012359/AnimTesterLauncher/main/mods/";

    private sealed record ModDefinition(
        string FolderName,
        string RequiredMetadata,
        string[] RequiredTokens);

    private sealed record ManifestEntry(string FolderName, string GitBlobSha);
    private sealed record DownloadSpec(ModDefinition Definition, string GitBlobSha);

    private static readonly HttpClient Http = CreateHttpClient();

    // The executable contains only the stable loader. The current Lua revision
    // and its Git blob hash are read from mods/manifest.json on every update.
    // Additions to this allow-list are loader changes; edits to existing Lua
    // files require only updating the manifest hash.
    private static readonly ModDefinition[] SupportedMods =
    {
        new(
            "anim-tester",
            "-- name: Anim-Tester",
            new[] { "hook_chat_command(\"anim-test\"", "HOOK_ON_HUD_RENDER", "HOOK_BEFORE_MARIO_UPDATE" }),
        new(
            "speedometer",
            "-- name: Speedometer",
            new[] { "hook_mod_menu_checkbox(", "HOOK_ON_HUD_RENDER", "local m = gMarioStates[0]", "return m.forwardVel or 0" }),
        new(
            "coopdx-memory-bridge",
            "-- name: CoopDX Memory Bridge",
            new[] { "hook_event(HOOK_MARIO_UPDATE", "mod_storage_save(\"telemetry\"", "m.playerIndex ~= 0", "m._pointer", "\"CDX2\"" })
    };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("SM64CoopDX-Controller", "1.1"));
        return client;
    }

    public static bool IsInstalled(string userDataFolder, string modName)
    {
        ModDefinition? definition = SupportedMods.FirstOrDefault(
            item => string.Equals(item.FolderName, modName, StringComparison.OrdinalIgnoreCase));
        if (definition is null) return false;

        string path = GetInstalledPath(userDataFolder, definition);
        return File.Exists(path);
    }

    public static async Task<string> InstallOrUpdateAllAsync(string userDataFolder)
    {
        IReadOnlyList<DownloadSpec> specs = await DownloadManifestAsync();
        var downloaded = await Task.WhenAll(specs.Select(DownloadAndVerifyAsync));

        // All downloads and checks finish before any installed file is replaced.
        foreach (var item in downloaded)
        {
            string destination = GetInstalledPath(userDataFolder, item.Spec.Definition);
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
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        string names = string.Join(", ", downloaded.Select(item => item.Spec.Definition.FolderName));
        return $"Manifesto do GitHub verificado; versões atuais instaladas: {names}.";
    }

    private static async Task<IReadOnlyList<DownloadSpec>> DownloadManifestAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ManifestUrl);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        using HttpResponseMessage response = await Http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        byte[] bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length == 0 || bytes.Length > 64 * 1024)
            throw new InvalidDataException("O manifesto remoto está vazio ou excede o limite permitido.");

        using JsonDocument document = JsonDocument.Parse(bytes);
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("schemaVersion", out JsonElement schema)
            || schema.GetInt32() != 1
            || !root.TryGetProperty("mods", out JsonElement mods)
            || mods.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Formato do manifesto de mods inválido ou incompatível.");

        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement entry in mods.EnumerateArray())
        {
            string name = entry.GetProperty("folderName").GetString() ?? "";
            string sha = entry.GetProperty("gitBlobSha").GetString() ?? "";
            if (string.IsNullOrWhiteSpace(name)
                || sha.Length != 40
                || !sha.All(Uri.IsHexDigit)
                || !entries.TryAdd(name, sha.ToLowerInvariant()))
                throw new InvalidDataException("O manifesto contém uma entrada inválida ou duplicada.");
        }

        if (entries.Count != SupportedMods.Length
            || SupportedMods.Any(mod => !entries.ContainsKey(mod.FolderName)))
            throw new InvalidDataException("O manifesto não corresponde à lista de mods suportados pelo Launcher.");

        return SupportedMods
            .Select(mod => new DownloadSpec(mod, entries[mod.FolderName]))
            .ToArray();
    }

    private static async Task<(DownloadSpec Spec, byte[] Content)> DownloadAndVerifyAsync(DownloadSpec spec)
    {
        string url = RawBaseUrl + Uri.EscapeDataString(spec.Definition.FolderName) + "/main.lua";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

        using HttpResponseMessage response = await Http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long length && length > 512 * 1024)
            throw new InvalidDataException($"O arquivo remoto de {spec.Definition.FolderName} excede o limite permitido.");

        byte[] content = await response.Content.ReadAsByteArrayAsync();
        if (content.Length == 0 || content.Length > 512 * 1024)
            throw new InvalidDataException($"O arquivo remoto de {spec.Definition.FolderName} está vazio ou é grande demais.");

        string actualBlobSha = ComputeGitBlobSha(content);
        if (!string.Equals(actualBlobSha, spec.GitBlobSha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                $"A versão de {spec.Definition.FolderName} não corresponde ao hash do manifesto. Nada foi instalado.");

        string lua;
        try
        {
            lua = new UTF8Encoding(false, true).GetString(content);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException($"O script remoto de {spec.Definition.FolderName} não é UTF-8 válido.", ex);
        }

        if (!lua.StartsWith(spec.Definition.RequiredMetadata, StringComparison.Ordinal)
            || spec.Definition.RequiredTokens.Any(token => !lua.Contains(token, StringComparison.Ordinal)))
            throw new InvalidDataException(
                $"O script remoto de {spec.Definition.FolderName} não passou pela verificação estrutural. Nada foi instalado.");

        return (spec, content);
    }

    private static string GetInstalledPath(string userDataFolder, ModDefinition definition)
        => Path.Combine(userDataFolder, "mods", definition.FolderName, "main.lua");

    private static string ComputeGitBlobSha(byte[] content)
    {
        byte[] header = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        byte[] gitObject = new byte[header.Length + content.Length];
        Buffer.BlockCopy(header, 0, gitObject, 0, header.Length);
        Buffer.BlockCopy(content, 0, gitObject, header.Length, content.Length);
        return Convert.ToHexString(SHA1.HashData(gitObject)).ToLowerInvariant();
    }
}