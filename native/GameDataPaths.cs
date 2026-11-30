using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AutecoPersonal;

internal static class GameDataPaths
{
    public const string LegacyFolder = "Auteco Racers - Datos";
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutecoRacers");
    public static string LegacyDirectory(string exeDirectory) => Path.Combine(Path.GetFullPath(exeDirectory), LegacyFolder);

    public static string Initialize(string exeDirectory)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        MigrateInto(DefaultDirectory, string.IsNullOrWhiteSpace(desktop)
            ? new[] { LegacyDirectory(exeDirectory) }
            : new[] { LegacyDirectory(exeDirectory), LegacyDirectory(desktop) });
        return DefaultDirectory;
    }

    sealed record Snapshot(string Path, byte[] Bytes, string Hash, SavedGame Game, int RawCount);
    sealed class Receipt
    {
        public int Version { get; set; } = 1;
        public string Source { get; set; } = "";
        public string Hash { get; set; } = "";
        public string Archive { get; set; } = "";
    }

    public static void MigrateInto(string destination, params string[] legacyDirectories)
    {
        ArgumentNullException.ThrowIfNull(legacyDirectories);
        destination = Canonical(destination);
        RejectReparse(destination);
        var mainPath = Path.Combine(destination, "partidas.json");
        var backupPath = mainPath + ".bak";
        var archiveDirectory = Path.Combine(destination, "Migraciones");
        RejectReparse(archiveDirectory);

        // Validate every participating file before writing any saved game.
        // Read validates the full source before applying its normal 1000 limit.
        var current = Existing(mainPath) ? ReadSnapshot(mainPath) : null;
        var currentBackup = Existing(backupPath) ? ReadSnapshot(backupPath) : null;
        var sources = new List<Snapshot>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in legacyDirectories)
        {
            var sourceDirectory = Canonical(directory);
            RejectReparse(sourceDirectory);
            if (SamePath(sourceDirectory, destination)) continue;
            foreach (var name in new[] { "partidas.json", "partidas.json.bak" })
            {
                var file = Path.Combine(sourceDirectory, name);
                RejectReparse(file);
                if (seen.Add(file) && Existing(file)) sources.Add(ReadSnapshot(file));
            }
        }
        var pending = new List<(Snapshot Source, string Marker, string Archive)>();
        foreach (var source in sources)
        {
            var key = Digest(Encoding.UTF8.GetBytes(source.Path.ToUpperInvariant() + "\n" + source.Hash));
            var marker = Path.Combine(archiveDirectory, "importado-" + key + ".json");
            var archive = Path.Combine(archiveDirectory, "origen-" + key + (source.Path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? ".json.bak" : ".json"));
            RejectReparse(marker); RejectReparse(archive);
            if (Existing(marker))
            {
                var receipt = ReadReceipt(marker);
                if (receipt.Version != 1 || string.IsNullOrWhiteSpace(receipt.Source) || !SamePath(receipt.Source, source.Path) || receipt.Hash != source.Hash || receipt.Archive != Path.GetFileName(archive)
                    || !Existing(archive) || FileHash(archive) != source.Hash)
                    throw new InvalidDataException("La copia archivada de una migración no coincide. No se modificaron los puntajes: " + marker);
                if (current is not null) continue;
            }
            if (Existing(archive) && FileHash(archive) != source.Hash)
                throw new InvalidDataException("Una copia de migración existente no coincide. No se sobrescribirá: " + archive);
            pending.Add((source, marker, archive));
        }
        if (pending.Count == 0) { Directory.CreateDirectory(destination); return; }

        var baseline = current ?? pending[0].Source;
        var merged = new List<ScoreEntry>();
        var byId = new Dictionary<string, ScoreEntry>(StringComparer.Ordinal);
        foreach (var record in baseline.Game.Scores) AddDistinct(record, merged, byId);
        foreach (var item in pending)
            foreach (var record in item.Source.Game.Scores) AddDistinct(record, merged, byId);
        // Keep the destination's preferences. A complete original of every
        // source is archived before truncation, including its older records.
        var kept = merged.Count <= 1000 ? merged : merged.OrderBy(record => DateTimeOffset.Parse(record.Date)).TakeLast(1000).ToList();
        var next = new SavedGame { Version = 2, Settings = baseline.Game.Settings, Scores = kept };
        var unchanged = baseline.RawCount <= 1000 && Equivalent(next, baseline.Game);
        var nextBytes = unchanged ? baseline.Bytes : JsonSerializer.SerializeToUtf8Bytes(next, ScoreStore.Json);

        Directory.CreateDirectory(destination); RejectReparse(destination);
        Directory.CreateDirectory(archiveDirectory); RejectReparse(archiveDirectory);
        // Archive originals byte-for-byte, even when their records duplicate
        // the destination, and never overwrite an archived snapshot.
        if (current is not null) ArchiveSnapshot(current, archiveDirectory, "destino-");
        if (currentBackup is not null) ArchiveSnapshot(currentBackup, archiveDirectory, "respaldo-destino-");
        foreach (var item in pending) WriteVerifiedOnce(item.Archive, item.Source.Bytes, item.Source.Hash);

        // The previous destination remains available both as .bak and in its
        // immutable archive. When copying a fresh source, retain its own .bak.
        if (current is not null && current.Hash != Digest(nextBytes)) AtomicWrite(backupPath, current.Bytes);
        else if (current is null && currentBackup is null)
        {
            var matchingBackup = sources.FirstOrDefault(source => SamePath(source.Path, baseline.Path + ".bak"));
            if (matchingBackup is not null) AtomicWrite(backupPath, matchingBackup.Bytes);
            else if (!unchanged) AtomicWrite(backupPath, baseline.Bytes);
        }
        if (current is null || current.Hash != Digest(nextBytes)) AtomicWrite(mainPath, nextBytes);
        if (FileHash(mainPath) != Digest(nextBytes)) throw new IOException("No se pudo verificar el guardado migrado. Se conservaron los originales y los respaldos.");
        foreach (var item in pending)
        {
            var receipt = new Receipt { Source = item.Source.Path, Hash = item.Source.Hash, Archive = Path.GetFileName(item.Archive) };
            AtomicWrite(item.Marker, JsonSerializer.SerializeToUtf8Bytes(receipt, ScoreStore.Json));
        }
    }

    static Snapshot ReadSnapshot(string path)
    {
        RejectReparse(path);
        try
        {
            if (new FileInfo(path).Length > 8_000_000) throw new InvalidDataException("Archivo de puntajes demasiado grande.");
            var bytes = File.ReadAllBytes(path);
            var game = ScoreStore.Read(path);
            var hash = Digest(bytes);
            if (FileHash(path) != hash) throw new IOException("El archivo cambió mientras se comprobaba.");
            using var document = JsonDocument.Parse(bytes);
            var scores = document.RootElement.EnumerateObject().Where(property => property.Name.Equals("scores", StringComparison.OrdinalIgnoreCase)).Select(property => property.Value).LastOrDefault();
            if (scores.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Falta la lista de puntajes o no es una lista válida.");
            return new Snapshot(Canonical(path), bytes, hash, game, scores.GetArrayLength());
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("No se puede migrar el archivo de puntajes. No se reemplazó el destino ni se borró el original: " + path, ex);
        }
    }

    static Receipt ReadReceipt(string path)
    {
        try { if (new FileInfo(path).Length > 16_000) throw new InvalidDataException("Marca de migración demasiado grande."); return JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(path), ScoreStore.Json) ?? throw new InvalidDataException("Marca vacía."); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { throw new InvalidDataException("No se pudo verificar la marca de una migración anterior: " + path, ex); }
    }

    static void AddDistinct(ScoreEntry record, List<ScoreEntry> list, Dictionary<string, ScoreEntry> byId)
    {
        if (!byId.TryGetValue(record.Id, out var existing)) { byId.Add(record.Id, record); list.Add(record); return; }
        if (SamePayload(existing, record)) return;
        var payloadHash = Digest(JsonSerializer.SerializeToUtf8Bytes(record, ScoreStore.Json));
        var prefix = record.Id[..Math.Min(record.Id.Length, 46)];
        var id = prefix + "-migrado-" + payloadHash;
        if (byId.TryGetValue(id, out existing))
        {
            if (SamePayload(existing, record)) return;
            throw new InvalidDataException("Dos partidas tienen un identificador de migración incompatible. Se conservaron todos los originales.");
        }
        var clone = JsonSerializer.Deserialize<ScoreEntry>(JsonSerializer.SerializeToUtf8Bytes(record, ScoreStore.Json), ScoreStore.Json)!;
        clone.Id = id;
        ScoreStore.ValidateRecord(clone);
        byId.Add(id, clone); list.Add(clone);
    }

    static bool SamePayload(ScoreEntry a, ScoreEntry b) => a.Name == b.Name && a.Bike == b.Bike && a.Score == b.Score && a.ElapsedMs == b.ElapsedMs && a.Date == b.Date && a.ObstaclesPassed == b.ObstaclesPassed && a.MaxSpeed == b.MaxSpeed;
    static bool Equivalent(SavedGame a, SavedGame b) => a.Version == b.Version && a.Settings.Name == b.Settings.Name && a.Settings.Selected == b.Settings.Selected && a.Scores.Count == b.Scores.Count && a.Scores.Zip(b.Scores).All(pair => pair.First.Id == pair.Second.Id && SamePayload(pair.First, pair.Second));

    static void ArchiveSnapshot(Snapshot source, string directory, string prefix)
    {
        var name = prefix + source.Hash + (source.Path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? ".json.bak" : ".json");
        WriteVerifiedOnce(Path.Combine(directory, name), source.Bytes, source.Hash);
    }
    static void WriteVerifiedOnce(string path, byte[] bytes, string hash)
    {
        RejectReparse(path);
        if (!Existing(path)) AtomicWrite(path, bytes, overwrite: false);
        if (FileHash(path) != hash) throw new IOException("No se pudo verificar una copia completa de migración: " + path);
    }
    static void AtomicWrite(string path, byte[] bytes, bool overwrite = true)
    {
        RejectReparse(path);
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes); stream.Flush(true); }
            if (FileHash(temporary) != Digest(bytes)) throw new IOException("El archivo temporal de migración no coincide.");
            RejectReparse(path); RejectReparse(Path.GetDirectoryName(path)!);
            File.Move(temporary, path, overwrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static string FileHash(string path) { RejectReparse(path); using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(); }
    static string Canonical(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    static bool SamePath(string a, string b) => string.Equals(Canonical(a), Canonical(b), StringComparison.OrdinalIgnoreCase);
    static bool Existing(string path)
    {
        RejectReparse(path);
        try { if ((File.GetAttributes(path) & FileAttributes.Directory) != 0) throw new InvalidDataException("Se esperaba un archivo de puntajes, no una carpeta: " + path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    static void RejectReparse(string path)
    {
        var full = Path.GetFullPath(path);
        for (var current = full; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("La migración no admite enlaces simbólicos ni redirecciones de carpetas: " + current);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
}
