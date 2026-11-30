using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutecoPersonal;

internal sealed record PreparedUpdate(string PayloadPath, string Sha256);

internal sealed class UpdateService
{
    internal const string Repository = "colombianitov2/Auteco-Racers";
    internal const string AssetName = "Auteco-Racers-Portable.exe";
    internal const string DataFolder = "Auteco Racers - Datos";
    internal const long MaximumPayloadBytes = 512L * 1024 * 1024;
    const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
    static readonly HttpClient Client = CreateClient();
    readonly string targetExe;
    readonly string updateDirectory;
    readonly SemaphoreSlim gate = new(1, 1);
    ReleaseInfo? latest;

    sealed record ReleaseAsset(string Name, Uri Url, long Size, string? Digest);
    sealed record ReleaseInfo(Version Version, string VersionText, string ReleaseUrl, ReleaseAsset Executable, ReleaseAsset Sums);

    public static string CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    public UpdateService(string targetExe, string dataDirectory)
    {
        this.targetExe = ValidateTarget(targetExe);
        var legacyData = Path.Combine(Path.GetDirectoryName(this.targetExe)!, DataFolder);
        if (!SamePath(GameDataPaths.DefaultDirectory, dataDirectory) && !SamePath(legacyData, dataDirectory))
            throw new InvalidDataException("La carpeta de datos del juego no es válida.");
        updateDirectory = Path.Combine(dataDirectory, "Actualizaciones");
    }

    public async Task<object> CheckAsync()
    {
        await gate.WaitAsync();
        try
        {
            latest = await ReadReleaseAsync();
            var available = latest.Version > NormalizeVersion(CurrentVersion);
            return new { currentVersion = CurrentVersion, latestVersion = latest.VersionText, available, releaseUrl = latest.ReleaseUrl,
                message = available ? "Hay una nueva versión. Tus puntajes se conservarán al actualizar." : "Ya tienes la versión más reciente." };
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or IOException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            latest = null;
            return new { currentVersion = CurrentVersion, latestVersion = (string?)null, available = false, releaseUrl = ReleasesUrl, message = FriendlyError(ex) };
        }
        finally { gate.Release(); }
    }

    public async Task<PreparedUpdate> PrepareAsync()
    {
        await gate.WaitAsync();
        string? temporary = null;
        try
        {
            latest ??= await ReadReleaseAsync();
            if (latest.Version <= NormalizeVersion(CurrentVersion)) throw new InvalidDataException("No hay una versión más reciente para instalar.");
            EnsureUpdateDirectory(updateDirectory);
            var sums = await DownloadBytesAsync(latest.Sums.Url, 128 * 1024, TimeSpan.FromSeconds(30));
            var expected = ParseChecksum(new UTF8Encoding(false, true).GetString(sums), AssetName);
            ValidateDigest(latest.Executable.Digest, expected);
            var payload = Path.Combine(updateDirectory, expected + ".exe");
            if (File.Exists(payload))
            {
                EnsureNotLink(payload);
                if (new FileInfo(payload).Length == latest.Executable.Size && ComputeSha256(payload) == expected)
                    return new PreparedUpdate(payload, expected);
            }
            temporary = Path.Combine(updateDirectory, "descarga-" + Guid.NewGuid().ToString("N") + ".tmp");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var response = await SendAsync(latest.Executable.Url, timeout.Token);
            var advertised = response.Content.Headers.ContentLength;
            if (advertised is > MaximumPayloadBytes || advertised is not null && advertised != latest.Executable.Size)
                throw new InvalidDataException("El tamaño de la descarga no coincide con el publicado.");
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[65536]; long total = 0;
                while (true)
                {
                    var read = await source.ReadAsync(buffer.AsMemory(), timeout.Token);
                    if (read == 0) break;
                    total += read;
                    if (total > MaximumPayloadBytes || total > latest.Executable.Size) throw new InvalidDataException("La descarga supera el tamaño permitido.");
                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                }
                if (total != latest.Executable.Size) throw new InvalidDataException("La descarga quedó incompleta.");
                var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!FixedHashEquals(expected, actual)) throw new InvalidDataException("La descarga no pasó la verificación SHA-256. No se aplicó ningún cambio.");
                await destination.FlushAsync(timeout.Token);
                destination.Flush(true);
            }
            File.Move(temporary, payload, true); temporary = null;
            return new PreparedUpdate(payload, expected);
        }
        catch (Exception ex)
        {
            WriteError(updateDirectory, FriendlyError(ex));
            throw;
        }
        finally
        {
            if (temporary is not null) { try { File.Delete(temporary); } catch { } }
            gate.Release();
        }
    }

    public static int Apply(string[] args)
    {
        if (args.Length != 4 || args[0] != "--apply-update" || !int.TryParse(args[1], out var oldPid)) return 1;
        return Apply(oldPid, args[2], args[3]);
    }

    public static int Apply(int oldPid, string target, string sha)
    {
        string? errors = null;
        try
        {
            target = ValidateTarget(target);
            errors = Path.Combine(GameDataPaths.DefaultDirectory, "Actualizaciones");
            ValidateHashText(sha); sha = sha.ToLowerInvariant();
            var payload = Path.GetFullPath(Environment.ProcessPath ?? throw new InvalidDataException("No se pudo identificar el ejecutable de actualización."));
            var legacyPayload = Path.Combine(Path.GetDirectoryName(target)!, DataFolder, "Actualizaciones", sha + ".exe");
            if (!SamePath(payload, Path.Combine(errors, sha + ".exe")) && !SamePath(payload, legacyPayload))
                throw new InvalidDataException("El actualizador no se está ejecutando desde su carpeta verificada.");
            EnsureUpdateDirectory(errors); EnsureNotLink(payload);
            if (oldPid <= 0 || oldPid == Environment.ProcessId) throw new InvalidDataException("El identificador de la partida que se va a cerrar no es válido.");
            if (!FixedHashEquals(sha, ComputeSha256(payload))) throw new InvalidDataException("El actualizador cambió después de su descarga. No se aplicó ningún cambio.");
            Process? old = null;
            try { old = Process.GetProcessById(oldPid); } catch (ArgumentException) { }
            using (old)
            {
                if (old is not null)
                {
                    bool exited;
                    try { exited = old.HasExited; } catch (InvalidOperationException) { exited = true; }
                    if (!exited)
                    {
                        var actual = old.MainModule?.FileName;
                        if (actual is null || !SamePath(actual, target)) throw new InvalidDataException("El proceso indicado no corresponde a este juego.");
                        if (!old.WaitForExit(60_000)) throw new InvalidDataException("La partida no se cerró a tiempo. Cierra el juego y vuelve a intentar actualizar.");
                    }
                }
            }
            using (var dataLock = new Mutex(true, Program.DataMutexName(GameDataPaths.DefaultDirectory), out var ownsData))
            {
                if (!ownsData) throw new InvalidDataException("Cierra las otras copias del juego antes de actualizar.");
                try
                {
                    GameDataPaths.Initialize(Path.GetDirectoryName(target)!);
                    var oldIcon = ShellIconCache.Capture(target);
                    ReplaceExecutable(payload, target, sha);
                    // Refresh only this executable's Explorer icon after replacement.
                    ShellIconCache.Refresh(target, oldIcon);
                }
                finally { dataLock.ReleaseMutex(); }
            }
            var started = Process.Start(new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)! });
            if (started is null) throw new IOException("No se pudo volver a abrir el juego.");
            return 0;
        }
        catch (Exception ex)
        {
            if (errors is not null) WriteError(errors, FriendlyError(ex));
            return 1;
        }
    }

    internal static void NotifyExecutableChanged(string target) => ShellIconCache.Refresh(target);

    public static int RefreshInstalledIcon(string target)
    {
        try
        {
            target = ValidateTarget(target); EnsureNotLink(target);
            var folder = Path.Combine(GameDataPaths.DefaultDirectory, "Actualizaciones");
            EnsureUpdateDirectory(folder);
            var before = ShellIconCache.CachedIconHash(target, Path.Combine(folder, "icono-cache-antes.png"));
            var expected = ShellIconCache.ExpectedIconHash(Path.Combine(folder, "icono-esperado.png"));
            var captured = ShellIconCache.Capture(target);
            ShellIconCache.Refresh(target, captured);
            var after = ShellIconCache.CachedIconHash(target, Path.Combine(folder, "icono-cache-despues.png"));
            MigrateLegacyBackup(target);
            File.WriteAllText(Path.Combine(folder, "refresco-icono.json"), JsonSerializer.Serialize(new { before, after, expected, exactPixelMatch = after == expected, cachedIconAvailable = after is not null, entries = captured.Length, details = ShellIconCache.Describe(target) }, ScoreStore.Json));
            return after is not null ? 0 : 1;
        }
        catch { return 1; }
    }

    internal static string BackupPath(string target, string? dataDirectory = null)
    {
        var directory = Path.Combine(dataDirectory ?? GameDataPaths.DefaultDirectory, "Actualizaciones");
        EnsureUpdateDirectory(directory);
        return Path.Combine(directory, Path.GetFileName(target) + ".anterior");
    }

    internal static void MigrateLegacyBackup(string target, string? dataDirectory = null)
    {
        var legacy = target + ".anterior";
        if (!File.Exists(legacy)) return;
        EnsureNotLink(legacy);
        var destination = Path.Combine(Path.GetDirectoryName(BackupPath(target, dataDirectory))!, "respaldo-" + ComputeSha256(legacy) + ".anterior");
        if (File.Exists(destination)) { EnsureNotLink(destination); destination = Path.Combine(Path.GetDirectoryName(destination)!, "respaldo-" + Guid.NewGuid().ToString("N") + ".anterior"); }
        File.Move(legacy, destination);
    }

    internal static void ReplaceExecutable(string payload, string target, string sha, string? dataDirectory = null)
    {
        target = ValidateTarget(target); EnsureNotLink(payload);
        if (File.Exists(target)) EnsureNotLink(target);
        ValidateHashText(sha);
        if (!FixedHashEquals(sha, ComputeSha256(payload))) throw new InvalidDataException("El archivo de actualización no coincide con su SHA-256.");
        var staging = target + ".actualizando";
        if (File.Exists(staging)) EnsureNotLink(staging);
        MigrateLegacyBackup(target, dataDirectory);
        var backup = BackupPath(target, dataDirectory);
        if (File.Exists(backup)) EnsureNotLink(backup);
        File.Copy(payload, staging, true);
        try
        {
            if (!FixedHashEquals(sha, ComputeSha256(staging))) throw new InvalidDataException("No se pudo verificar la copia de actualización.");
            if (File.Exists(target))
            {
                var previousHash = ComputeSha256(target);
                File.Copy(target, backup, true);
                if (!FixedHashEquals(previousHash, ComputeSha256(backup))) throw new InvalidDataException("No se pudo verificar el respaldo de la versión anterior.");
                // The backup lives on C: even when the executable is on USB.
                // Only staging and target need to share a volume for replacement.
                File.Replace(staging, target, null, true);
            }
            else File.Move(staging, target);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    internal static Version NormalizeVersion(string value)
    {
        value = value.Trim();
        if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
        if (!Regex.IsMatch(value, @"^\d{1,9}\.\d{1,9}\.\d{1,9}(?:\.0)?$") || !Version.TryParse(value, out var version))
            throw new InvalidDataException("La versión publicada no tiene un formato válido.");
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
    }

    internal static Uri ValidateAssetUrl(string value, string expectedName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || uri.Host != "github.com" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("El enlace de descarga no pertenece al repositorio autorizado.");
        var prefix = "/" + Repository + "/releases/download/";
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        var parts = path.StartsWith(prefix, StringComparison.Ordinal) ? path[prefix.Length..].Split('/') : [];
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || parts[0] is "." or ".." || parts[1] != expectedName)
            throw new InvalidDataException("El enlace de descarga no corresponde al archivo esperado.");
        return uri;
    }

    internal static string ParseChecksum(string content, string expectedName)
    {
        string? result = null;
        foreach (var line in content.TrimStart('\uFEFF').Split('\n'))
        {
            var match = Regex.Match(line.TrimEnd('\r'), @"^([a-fA-F0-9]{64})[ \t]+\*?(?:\./)?" + Regex.Escape(expectedName) + @"[ \t]*$");
            if (!match.Success) continue;
            var value = match.Groups[1].Value.ToLowerInvariant();
            if (result is not null && !FixedHashEquals(result, value)) throw new InvalidDataException("El archivo de verificación contiene resultados contradictorios.");
            result = value;
        }
        return result ?? throw new InvalidDataException("Falta el SHA-256 del ejecutable publicado.");
    }

    internal static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length <= 0 || stream.Length > MaximumPayloadBytes) throw new InvalidDataException("El ejecutable tiene un tamaño no permitido.");
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    static bool SamePath(string left, string right) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase);
    static string ValidateTarget(string target)
    {
        var full = Path.GetFullPath(target);
        var name = Path.GetFileName(full);
        if (!string.Equals(name, "Auteco Racers Portable.exe", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("El destino no corresponde al ejecutable del juego.");
        return full;
    }
    static void ValidateHashText(string sha) { if (!Regex.IsMatch(sha, "^[a-fA-F0-9]{64}$")) throw new InvalidDataException("El SHA-256 no tiene un formato válido."); }
    static bool FixedHashEquals(string expected, string actual) => CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected), Convert.FromHexString(actual));
    static void ValidateDigest(string? digest, string expected)
    {
        if (string.IsNullOrEmpty(digest)) return;
        if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("GitHub publicó un tipo de verificación no admitido.");
        var value = digest[7..]; ValidateHashText(value);
        if (!FixedHashEquals(value, expected)) throw new InvalidDataException("El SHA-256 publicado por GitHub no coincide con el manifiesto.");
    }
    static void EnsureNotLink(string path) { if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("La ruta de actualización no puede ser un enlace."); }
    static void EnsureUpdateDirectory(string directory)
    {
        var parent = Path.GetDirectoryName(directory)!;
        if (Directory.Exists(parent)) EnsureNotLink(parent);
        if (Directory.Exists(directory)) EnsureNotLink(directory);
        Directory.CreateDirectory(directory);
        EnsureNotLink(parent); EnsureNotLink(directory);
    }

    async Task<ReleaseInfo> ReadReleaseAsync()
    {
        var bytes = await DownloadBytesAsync(new Uri(LatestApi), 2 * 1024 * 1024, TimeSpan.FromSeconds(25));
        using var document = JsonDocument.Parse(bytes);
        var item = document.RootElement;
        if (item.GetProperty("draft").GetBoolean() || item.GetProperty("prerelease").GetBoolean()) throw new InvalidDataException("La publicación disponible no es una versión estable.");
        var tag = item.GetProperty("tag_name").GetString() ?? "";
        var version = NormalizeVersion(tag);
        var page = item.GetProperty("html_url").GetString() ?? "";
        if (!Uri.TryCreate(page, UriKind.Absolute, out var releaseUri) || releaseUri.Scheme != "https" || releaseUri.Host != "github.com" || !releaseUri.IsDefaultPort
            || releaseUri.UserInfo.Length != 0 || !Uri.UnescapeDataString(releaseUri.AbsolutePath).StartsWith("/" + Repository + "/releases/tag/", StringComparison.Ordinal))
            throw new InvalidDataException("La publicación no pertenece al repositorio esperado.");
        var assets = item.GetProperty("assets").EnumerateArray().ToArray();
        ReleaseAsset ReadAsset(string name, long limit)
        {
            var matches = assets.Where(a => a.GetProperty("name").GetString() == name).ToArray();
            if (matches.Length != 1) throw new InvalidDataException("La publicación aún no contiene todos los archivos necesarios.");
            var asset = matches[0];
            var size = asset.GetProperty("size").GetInt64();
            if (size <= 0 || size > limit) throw new InvalidDataException("El archivo publicado supera el tamaño permitido.");
            var url = ValidateAssetUrl(asset.GetProperty("browser_download_url").GetString() ?? "", name);
            if (Uri.UnescapeDataString(url.AbsolutePath).Split('/')[5] != tag) throw new InvalidDataException("Los archivos no corresponden a la versión publicada.");
            var digest = asset.TryGetProperty("digest", out var digestElement) && digestElement.ValueKind == JsonValueKind.String ? digestElement.GetString() : null;
            return new ReleaseAsset(name, url, size, digest);
        }
        return new ReleaseInfo(version, version.ToString(3), page, ReadAsset(AssetName, MaximumPayloadBytes), ReadAsset("SHA256SUMS.txt", 128 * 1024));
    }

    static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Auteco-Racers-Portable/" + CurrentVersion);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    static async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellation)
    {
        for (var redirect = 0; redirect <= 5; redirect++)
        {
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Host is not ("github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("La descarga intentó salir de los servidores permitidos de GitHub.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null || redirect == 5) throw new InvalidDataException("La descarga contiene demasiadas redirecciones.");
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location); continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode; response.Dispose();
                if (status == HttpStatusCode.NotFound) throw new InvalidDataException("Aún no hay una versión publicada con actualización disponible.");
                throw new HttpRequestException("GitHub no pudo completar la consulta.");
            }
            return response;
        }
        throw new InvalidDataException("No se pudo completar la descarga.");
    }

    static async Task<byte[]> DownloadBytesAsync(Uri uri, int limit, TimeSpan duration)
    {
        using var timeout = new CancellationTokenSource(duration);
        using var response = await SendAsync(uri, timeout.Token);
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("La respuesta publicada supera el tamaño permitido.");
        await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var memory = new MemoryStream(); var buffer = new byte[16384];
        while (true)
        {
            var count = await source.ReadAsync(buffer.AsMemory(), timeout.Token); if (count == 0) break;
            if (memory.Length + count > limit) throw new InvalidDataException("La respuesta publicada supera el tamaño permitido.");
            memory.Write(buffer, 0, count);
        }
        return memory.ToArray();
    }

    static string FriendlyError(Exception ex) => ex switch
    {
        InvalidDataException => ex.Message,
        OperationCanceledException => "La conexión tardó demasiado. Puedes volver a intentarlo sin perder tus puntajes.",
        HttpRequestException => "No se pudo conectar con GitHub. Comprueba Internet y vuelve a intentarlo.",
        JsonException or KeyNotFoundException or InvalidOperationException => "GitHub devolvió una publicación con un formato no reconocido.",
        UnauthorizedAccessException or IOException => "No se pudo escribir o reemplazar el ejecutable. Conserva la carpeta Datos y vuelve a intentarlo desde una carpeta con permisos de escritura.",
        _ => "No se pudo completar la actualización. Tus puntajes no se han modificado."
    };
    static void WriteError(string directory, string message)
    {
        try { EnsureUpdateDirectory(directory); File.WriteAllText(Path.Combine(directory, "error.txt"), DateTimeOffset.Now.ToString("u") + Environment.NewLine + message, new UTF8Encoding(false)); }
        catch { }
    }
}
