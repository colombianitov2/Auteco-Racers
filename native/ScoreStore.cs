using System.Text.Json;

namespace AutecoPersonal;

internal sealed class SavedGame
{
    public int Version { get; set; } = 2;
    public PlayerSettings Settings { get; set; } = new();
    public List<ScoreEntry> Scores { get; set; } = new();
}

internal sealed class PlayerSettings
{
    public string Name { get; set; } = "Jugador";
    public string Selected { get; set; } = "moto2";
}

internal sealed class ScoreEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "Jugador";
    public string Bike { get; set; } = "moto2";
    public int Score { get; set; }
    public long ElapsedMs { get; set; }
    public string Date { get; set; } = "";
    public long ObstaclesPassed { get; set; }
    public double MaxSpeed { get; set; }
}

internal sealed class ScoreStore
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object sync = new();
    readonly string path;
    SavedGame data = new();
    public string? LoadWarning { get; private set; }

    public ScoreStore(string directory)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "partidas.json");
        if (!File.Exists(path)) return;
        try { data = Read(path); }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            var backup = path + ".bak";
            try
            {
                if (!File.Exists(backup)) throw new InvalidDataException("No hay copia anterior.");
                data = Read(backup);
                LoadWarning = "Se recuperaron los puntajes desde la copia anterior.";
            }
            catch
            {
                var preserved = Path.Combine(directory, "partidas-no-legibles-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".json");
                File.Copy(path, preserved, false);
                LoadWarning = "No se pudieron leer los puntajes anteriores. Se conservó una copia de ese archivo en Datos.";
            }
        }
    }

    internal static SavedGame Read(string file)
    {
        if (new FileInfo(file).Length > 8_000_000) throw new InvalidDataException("Archivo de puntajes demasiado grande.");
        var loaded = JsonSerializer.Deserialize<SavedGame>(File.ReadAllText(file), Json) ?? throw new InvalidDataException("Archivo vacío.");
        if (loaded.Version != 2 || loaded.Settings is null || loaded.Scores is null) throw new InvalidDataException("Formato de puntajes desconocido.");
        ValidateSettings(loaded.Settings);
        foreach (var record in loaded.Scores) ValidateRecord(record);
        loaded.Scores = loaded.Scores.TakeLast(1000).ToList();
        return loaded;
    }

    internal static bool IsBike(string? value) => value is "moto1" or "moto2" or "moto3" or "moto4" or "moto5";
    static void ValidateSettings(PlayerSettings settings)
    {
        if (settings.Name is null || settings.Name.Length > 30 || !IsBike(settings.Selected)) throw new InvalidDataException("Nombre o moto no válido.");
        settings.Name = settings.Name.Trim();
        if (settings.Name.Length == 0) settings.Name = "Jugador";
    }

    internal static void ValidateRecord(ScoreEntry record)
    {
        if (record is null || record.Name is null || record.Name.Length > 30 || !IsBike(record.Bike)
            || record.Score is < 0 or > 9999 || record.ElapsedMs < 0 || record.ElapsedMs > 9_007_199_254_740_991
            || record.ObstaclesPassed < record.Score || record.ObstaclesPassed > 9_007_199_254_740_991
            || !double.IsFinite(record.MaxSpeed) || record.MaxSpeed < 0
            || !DateTimeOffset.TryParse(record.Date, out _) || string.IsNullOrWhiteSpace(record.Id) || record.Id.Length > 120)
            throw new InvalidDataException("Partida no válida.");
        record.Name = record.Name.Trim();
        if (record.Name.Length == 0) record.Name = "Jugador";
    }

    public object Snapshot()
    {
        lock (sync) return new { scores = data.Scores.ToArray(), settings = new { name = data.Settings.Name, selected = data.Settings.Selected }, warning = LoadWarning };
    }

    public object Add(JsonElement body)
    {
        var record = body.Deserialize<ScoreEntry>(Json) ?? throw new InvalidDataException("Partida vacía.");
        if (string.IsNullOrEmpty(record.Id)) record.Id = Guid.NewGuid().ToString("N");
        ValidateRecord(record);
        lock (sync)
        {
            var scores = data.Scores.Where(s => s.Id != record.Id).Append(record).TakeLast(1000).ToList();
            var next = new SavedGame { Settings = data.Settings, Scores = scores };
            Save(next);
            data = next;
            return new { scores = data.Scores.ToArray() };
        }
    }

    public object Settings(JsonElement body)
    {
        var settings = body.Deserialize<PlayerSettings>(Json) ?? throw new InvalidDataException("Ajustes vacíos.");
        ValidateSettings(settings);
        lock (sync)
        {
            var next = new SavedGame { Settings = settings, Scores = data.Scores };
            Save(next); data = next;
            return new { settings = data.Settings };
        }
    }

    void Save(SavedGame next)
    {
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, next, Json);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
