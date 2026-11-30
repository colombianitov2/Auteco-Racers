using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AutecoPersonal;

internal static class UpdaterTests
{
    public static int Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "AutecoUpdater-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); var checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; }
        void Reject(Action action, string name) { var rejected = false; try { action(); } catch (InvalidDataException) { rejected = true; } Check(rejected, name); }
        var reportPath = Path.Combine(AppContext.BaseDirectory, "validacion_actualizador.json");
        try
        {
            Check(UpdateService.NormalizeVersion("v2.0.1") == new Version(2, 0, 1), "v tag normalized");
            Check(UpdateService.NormalizeVersion("2.0.1.0") == new Version(2, 0, 1), "assembly version normalized");
            Check(UpdateService.NormalizeVersion("2.10.0") > UpdateService.NormalizeVersion("2.9.9"), "versions compare numerically");
            Reject(() => UpdateService.NormalizeVersion("v2.0.1-beta"), "prerelease rejected");
            Reject(() => UpdateService.NormalizeVersion("2.0"), "incomplete version rejected");
            Reject(() => UpdateService.NormalizeVersion("2.0.0.1"), "nonzero fourth part rejected");
            var allowed = "https://github.com/" + UpdateService.Repository + "/releases/download/v2.0.1/" + UpdateService.AssetName;
            Check(UpdateService.ValidateAssetUrl(allowed, UpdateService.AssetName).Scheme == "https", "own release URL accepted");
            foreach (var value in new[] { allowed.Replace("https://", "http://"), allowed.Replace("github.com/", "github.com.evil.example/"), allowed.Replace(UpdateService.Repository, "other/repo"), allowed + "?redirect=foreign", allowed.Replace(UpdateService.AssetName, "other.exe"), allowed.Replace("/v2.0.1/", "/v2.0.1/extra/") })
                Reject(() => UpdateService.ValidateAssetUrl(value, UpdateService.AssetName), "foreign or unexpected URL rejected");
            var target = Path.Combine(root, "Auteco Racers Portable.exe");
            var payload = Path.Combine(root, "payload.test");
            var data = Path.Combine(root, UpdateService.DataFolder); Directory.CreateDirectory(data);
            var scores = Path.Combine(data, "partidas.json"); File.WriteAllText(scores, "{\"scores\":[9999]}");
            File.WriteAllText(target, "old portable bytes"); File.WriteAllText(payload, "new portable bytes");
            var sha = UpdateService.ComputeSha256(payload);
            Check(sha == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("new portable bytes"))).ToLowerInvariant(), "file SHA256 correct");
            Check(UpdateService.ParseChecksum(sha + "  " + UpdateService.AssetName + "\r\n", UpdateService.AssetName) == sha, "SHA256SUMS parsed");
            Check(UpdateService.ParseChecksum(sha.ToUpperInvariant() + " *" + UpdateService.AssetName, UpdateService.AssetName) == sha, "binary SHA256SUMS parsed");
            Reject(() => UpdateService.ParseChecksum(sha + "  other.exe", UpdateService.AssetName), "missing checksum rejected");
            Reject(() => UpdateService.ParseChecksum(sha + "  " + UpdateService.AssetName + "\n" + new string('0', 64) + "  " + UpdateService.AssetName, UpdateService.AssetName), "contradictory checksum rejected");
            Reject(() => UpdateService.ReplaceExecutable(payload, target, new string('0', 64), data), "tampered payload rejected before replace");
            Check(File.ReadAllText(target) == "old portable bytes", "failed verification preserves executable");
            UpdateService.ReplaceExecutable(payload, target, sha, data);
            Check(File.ReadAllText(target) == "new portable bytes", "verified payload replaced");
            Check(File.ReadAllText(UpdateService.BackupPath(target, data)) == "old portable bytes", "previous executable retained inside Data");
            Check(!File.Exists(target + ".actualizando"), "staging file consumed");
            Check(File.ReadAllText(scores) == "{\"scores\":[9999]}", "score file untouched by replacement");
            UpdateService.NotifyExecutableChanged(target);
            Check(File.Exists(target), "Explorer icon refresh succeeds for the updated executable");
            File.WriteAllText(target + ".anterior", "legacy backup bytes");
            UpdateService.MigrateLegacyBackup(target, data);
            Check(!File.Exists(target + ".anterior"), "legacy backup leaves the desktop folder");
            Check(Directory.GetFiles(Path.GetDirectoryName(UpdateService.BackupPath(target, data))!, "respaldo-*.anterior").Any(file => File.ReadAllText(file) == "legacy backup bytes"), "legacy backup bytes preserved");
            Reject(() => UpdateService.ReplaceExecutable(payload, Path.Combine(root, "unrelated.exe"), sha, data), "unrelated target rejected");
            _ = new UpdateService(target, data);
            _ = new UpdateService(target.ToLowerInvariant(), data);
            Check(true, "Windows lowercase executable path accepted");
            _ = new UpdateService(Path.Combine(root, UpdateService.AssetName.ToUpperInvariant()), data);
            Check(true, "Windows uppercase release executable name accepted");
            Reject(() => _ = new UpdateService(target, Path.Combine(root, "OtherData")), "foreign data folder rejected");
            File.WriteAllText(reportPath, JsonSerializer.Serialize(new { passed = true, checks, testDirectory = root, networkUsed = false, executablesStarted = false }, ScoreStore.Json));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(reportPath, JsonSerializer.Serialize(new { passed = false, checks, testDirectory = root, error = ex.Message, networkUsed = false, executablesStarted = false }, ScoreStore.Json));
            return 1;
        }
    }
}
