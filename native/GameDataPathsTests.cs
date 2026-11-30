using System.Security.Cryptography;
using System.Text.Json;

namespace AutecoPersonal;

internal static class GameDataPathsTests
{
    public static int Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "AutecoPersonal-data-paths-test-" + Guid.NewGuid().ToString("N"));
        var report = Path.Combine(AppContext.BaseDirectory, "validacion_ubicacion_datos.json");
        var checks = new List<string>(); var skipped = new List<string>();
        Directory.CreateDirectory(root);
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks.Add(name); }
        string Folder(string name) { var path = Path.Combine(root, name); Directory.CreateDirectory(path); return path; }
        string Main(string directory) => Path.Combine(directory, "partidas.json");
        string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        ScoreEntry Record(int n, string? id = null) => new() { Id = id ?? "test-" + n, Name = "Prueba local", Bike = "moto2", Score = n % 10000, ObstaclesPassed = n, ElapsedMs = n * 1000, Date = DateTimeOffset.Parse("2026-11-29T12:00:00Z").AddSeconds(n).ToString("O"), MaxSpeed = 110 + n };
        void Write(string directory, IEnumerable<ScoreEntry> scores, string name = "Jugador", string selected = "moto2", bool backup = false)
        {
            var data = new SavedGame { Settings = new PlayerSettings { Name = name, Selected = selected }, Scores = scores.ToList() };
            File.WriteAllBytes(Main(directory) + (backup ? ".bak" : ""), JsonSerializer.SerializeToUtf8Bytes(data, ScoreStore.Json));
        }
        bool Archived(string directory, string hash) => Directory.GetFiles(Path.Combine(directory, "Migraciones"), "*.json*").Any(path => Hash(path) == hash);
        bool Reject(Action action) { try { action(); return false; } catch (InvalidDataException) { return true; } }
        try
        {
            Check(Path.GetFileName(GameDataPaths.DefaultDirectory) == "AutecoRacers", "Default directory is stable and independent of executable name");
            Check(GameDataPaths.DefaultDirectory == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutecoRacers"), "Default directory uses LocalApplicationData");
            var source = Folder("copy-source"); var destination = Path.Combine(root, "copy-target");
            Write(source, new[] { Record(1), Record(2) }, "Alias anterior", "moto5");
            Write(source, new[] { Record(1) }, "Alias anterior", "moto5", backup: true);
            var sourceHash = Hash(Main(source)); var backupHash = Hash(Main(source) + ".bak");
            GameDataPaths.MigrateInto(destination, source);
            Check(Hash(Main(destination)) == sourceHash, "Initial copy is byte-for-byte identical and SHA verified");
            Check(Hash(Main(destination) + ".bak") == backupHash, "Initial backup is copied byte-for-byte");
            Check(Hash(Main(source)) == sourceHash && Hash(Main(source) + ".bak") == backupHash, "Both source files remain intact");
            Check(Archived(destination, sourceHash) && Archived(destination, backupHash), "Full primary and backup are archived before migration");
            var primaryHash = Hash(Main(destination)); var archiveCount = Directory.GetFiles(Path.Combine(destination, "Migraciones")).Length;
            for (var i = 0; i < 3; i++) GameDataPaths.MigrateInto(destination, source, source);
            Check(ScoreStore.Read(Main(destination)).Scores.Count == 2, "Repeated launches do not duplicate records");
            Check(Hash(Main(destination)) == primaryHash && Directory.GetFiles(Path.Combine(destination, "Migraciones")).Length == archiveCount, "Idempotence uses content hashes and creates no redundant snapshots");

            var first = Folder("merge-first"); var second = Folder("merge-second"); var mergedDirectory = Folder("merge-target");
            Write(first, new[] { Record(11), Record(12) }, "Origen uno", "moto1");
            Write(second, new[] { Record(12), Record(13) }, "Origen dos", "moto3");
            Write(mergedDirectory, new[] { Record(14) }, "Mi alias", "moto4");
            Write(mergedDirectory, new[] { Record(10) }, "Mi alias", "moto4", backup: true);
            var oldMainHash = Hash(Main(mergedDirectory)); var oldBackupHash = Hash(Main(mergedDirectory) + ".bak");
            GameDataPaths.MigrateInto(mergedDirectory, first, second);
            var merged = ScoreStore.Read(Main(mergedDirectory));
            Check(merged.Scores.Select(record => record.Id).ToHashSet().SetEquals(new[] { "test-11", "test-12", "test-13", "test-14" }), "Two sources merge without duplicate IDs");
            Check(merged.Settings.Name == "Mi alias" && merged.Settings.Selected == "moto4", "Destination player preferences win");
            Check(Hash(Main(mergedDirectory) + ".bak") == oldMainHash, "Previous destination is retained as the recovery backup");
            Check(Archived(mergedDirectory, oldMainHash) && Archived(mergedDirectory, oldBackupHash), "Both original destination snapshots are archived intact");
            Write(first, new[] { Record(11), Record(12), Record(15) }, "Origen uno", "moto1");
            GameDataPaths.MigrateInto(mergedDirectory, first, second);
            Check(ScoreStore.Read(Main(mergedDirectory)).Scores.Count == 5, "Changed source content imports only the additional record");
            var afterChangedHash = Hash(Main(mergedDirectory)); GameDataPaths.MigrateInto(mergedDirectory, first, second);
            Check(Hash(Main(mergedDirectory)) == afterChangedHash, "Changed source is also idempotent on later launches");

            var conflictSource = Folder("conflict-source"); var conflictTarget = Folder("conflict-target");
            Write(conflictSource, new[] { Record(21, "same-id") }); Write(conflictTarget, new[] { Record(22, "same-id") });
            GameDataPaths.MigrateInto(conflictTarget, conflictSource);
            var conflicts = ScoreStore.Read(Main(conflictTarget)).Scores;
            Check(conflicts.Count == 2 && conflicts.Select(record => record.Score).ToHashSet().SetEquals(new[] { 21, 22 }), "Different scores sharing one ID are both preserved");
            Check(conflicts.Select(record => record.Id).Distinct().Count() == 2 && conflicts.All(record => record.Id.Length <= 120), "Conflicting ID is renamed deterministically within the existing format");
            Write(conflictSource, new[] { Record(21, "same-id"), Record(23) }); GameDataPaths.MigrateInto(conflictTarget, conflictSource);
            Check(ScoreStore.Read(Main(conflictTarget)).Scores.Count == 3, "A later source change does not duplicate the renamed conflict");

            var invalidSource = Folder("invalid-source"); var invalidTarget = Folder("invalid-target");
            Write(invalidSource, new[] { Record(31) }); Write(invalidTarget, new[] { Record(32) });
            File.WriteAllText(Main(invalidSource) + ".bak", "invalid-json"); var validTargetHash = Hash(Main(invalidTarget)); var invalidHash = Hash(Main(invalidSource) + ".bak");
            Check(Reject(() => GameDataPaths.MigrateInto(invalidTarget, invalidSource)), "Invalid backup blocks the whole migration before writing saved games");
            Check(Hash(Main(invalidTarget)) == validTargetHash && Hash(Main(invalidSource) + ".bak") == invalidHash && !Directory.Exists(Path.Combine(invalidTarget, "Migraciones")), "Invalid input leaves destination and originals untouched");
            var brokenTarget = Folder("broken-target"); File.WriteAllText(Main(brokenTarget), "broken"); var brokenHash = Hash(Main(brokenTarget));
            Check(Reject(() => GameDataPaths.MigrateInto(brokenTarget, source)) && Hash(Main(brokenTarget)) == brokenHash, "Unreadable destination is never overwritten with a source");
            var emptySource = Folder("missing-scores-source"); File.WriteAllText(Main(emptySource), "{}");
            Check(Reject(() => GameDataPaths.MigrateInto(invalidTarget, emptySource)) && Hash(Main(invalidTarget)) == validTargetHash, "Missing scores array fails clearly without overwriting the destination");

            var largeSource = Folder("large-source"); var largeTarget = Path.Combine(root, "large-target");
            Write(largeSource, Enumerable.Range(1, 1005).Select(n => Record(n))); var fullLargeHash = Hash(Main(largeSource));
            GameDataPaths.MigrateInto(largeTarget, largeSource);
            Check(ScoreStore.Read(Main(largeTarget)).Scores.Count == 1000, "Migrated live history respects the 1000-record cap");
            Check(Archived(largeTarget, fullLargeHash) && Hash(Main(largeSource)) == fullLargeHash, "Complete 1005-record source is preserved before truncation");

            try
            {
                var linkedSource = Path.Combine(root, "linked-source"); Directory.CreateSymbolicLink(linkedSource, source);
                var linkTarget = Path.Combine(root, "linked-target");
                Check(Reject(() => GameDataPaths.MigrateInto(linkTarget, linkedSource)) && !File.Exists(Main(linkTarget)), "Symlink source cannot redirect migration outside its named directory");
                var linkedDestination = Path.Combine(root, "linked-destination"); Directory.CreateSymbolicLink(linkedDestination, destination);
                var originalDestinationHash = Hash(Main(destination));
                Check(Reject(() => GameDataPaths.MigrateInto(linkedDestination, source)) && Hash(Main(destination)) == originalDestinationHash, "Symlink destination is rejected without modifying its target");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException or IOException)
            { skipped.Add("Symlink creation unavailable in this test account: " + ex.Message); }

            File.WriteAllText(report, JsonSerializer.Serialize(new { passed = true, checks = checks.Count, assertions = checks, skipped, testDirectory = root }, ScoreStore.Json));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(report, JsonSerializer.Serialize(new { passed = false, checks = checks.Count, assertions = checks, skipped, error = ex.ToString(), testDirectory = root }, ScoreStore.Json));
            return 1;
        }
    }
}
