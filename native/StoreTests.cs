using System.Text.Json;

namespace AutecoPersonal;

internal static class StoreTests
{
    public static int Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "AutecoPersonal-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; }
        JsonElement Element(object item) => JsonSerializer.SerializeToElement(item, ScoreStore.Json);
        ScoreEntry Record(int n) => new() { Id = "test-" + n, Name = "Prueba <local>", Bike = "moto2", Score = n % 10000, ObstaclesPassed = n, ElapsedMs = n * 1000, Date = "2026-11-29T12:00:00Z", MaxSpeed = 110 + n };
        try
        {
            var store = new ScoreStore(root);
            Check(!File.Exists(Path.Combine(root, "partidas.json")), "No writes on empty startup");
            store.Settings(Element(new { name = "Mi piloto", selected = "moto5" }));
            store.Add(Element(Record(9999)));
            var loaded = Element(new ScoreStore(root).Snapshot());
            Check(loaded.GetProperty("scores")[0].GetProperty("score").GetInt32() == 9999, "Native score survives reload");
            Check(loaded.GetProperty("settings").GetProperty("selected").GetString() == "moto5", "Bike survives reload");
            Check(loaded.GetProperty("settings").GetProperty("name").GetString() == "Mi piloto", "Alias survives reload");
            store.Add(Element(Record(9999)));
            Check(Element(store.Snapshot()).GetProperty("scores").GetArrayLength() == 1, "Idempotent score writes");
            foreach (var invalid in new[] { -1, 10000 })
            {
                var item = Record(4); item.Score = invalid;
                var rejected = false; try { store.Add(Element(item)); } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "Invalid score rejected");
            }
            store.Add(Element(Record(10)));
            File.WriteAllText(Path.Combine(root, "partidas.json"), "broken-json");
            var recovered = new ScoreStore(root);
            Check(recovered.LoadWarning is not null, "Corruption recovery is visible");
            Check(Element(recovered.Snapshot()).GetProperty("scores").GetArrayLength() == 1, "Previous atomic backup recovered");
            File.WriteAllText(Path.Combine(root, "partidas.json.bak"), "also-broken");
            var preserved = new ScoreStore(root);
            Check(Directory.GetFiles(root, "partidas-no-legibles-*.json").Length == 1, "Unreadable original preserved");
            Check(Element(preserved.Snapshot()).GetProperty("scores").GetArrayLength() == 0, "Starts clean only after preserving original");
            var output = new { passed = true, checks, testDirectory = root };
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "validacion_guardado.json"), JsonSerializer.Serialize(output, ScoreStore.Json));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "validacion_guardado.json"), JsonSerializer.Serialize(new { passed = false, checks, error = ex.Message, testDirectory = root }, ScoreStore.Json));
            return 1;
        }
    }
}
