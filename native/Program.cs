using System.IO.Compression;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AutecoPersonal;

internal static class Program
{
    internal static string DataMutexName(string directory) => "Local\\AutecoPersonal-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(directory).ToUpperInvariant())))[..20];

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--apply-update") return UpdateService.Apply(args);
        if (args.Length == 2 && args[0] == "--refresh-icon") return UpdateService.RefreshInstalledIcon(args[1]);
        if (args.Contains("--self-test-updater")) return UpdaterTests.Run();
        if (args.Contains("--self-test-storage")) return GameDataPathsTests.Run();
        if (args.Length == 2 && args[0] == "--prepare-data")
        {
            try
            {
                var directory = GameDataPaths.Initialize(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
                File.WriteAllText(Path.Combine(directory, "ubicacion-datos.txt"), directory);
                return 0;
            }
            catch { return 1; }
        }
        if (args.Contains("--self-test")) return StoreTests.Run();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var dataDirectory = GameDataPaths.DefaultDirectory;
        try
        {
            var mutexName = DataMutexName(dataDirectory);
            using var mutex = new Mutex(true, mutexName, out var isNew);
            if (!isNew) { MessageBox.Show("El juego ya está abierto.", "Auteco Racers", MessageBoxButtons.OK, MessageBoxIcon.Information); return 0; }
            GameDataPaths.Initialize(AppContext.BaseDirectory);
            Application.Run(new GameWindow(dataDirectory));
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudo abrir el juego.\n\n" + ex.Message, "Auteco Racers", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

internal sealed class GameWindow : Form
{
    const string Origin = "https://auteco.personal";
    readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(7, 16, 38) };
    readonly Dictionary<string, byte[]> assets = new(StringComparer.Ordinal);
    readonly string dataDirectory;
    readonly ScoreStore store;
    readonly UpdateService updater;
    System.Windows.Forms.Timer? restartTimer;
    bool preparingUpdate;
    Rectangle savedBounds;
    bool fullscreen;

    public GameWindow(string directory)
    {
        dataDirectory = directory;
        store = new ScoreStore(directory);
        updater = new UpdateService(Environment.ProcessPath ?? throw new InvalidOperationException("No se pudo localizar el ejecutable."), directory);
        Text = "Auteco Racers · Personal";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        var screen = (Screen.AllScreens.FirstOrDefault(s => s.DeviceName.EndsWith("DISPLAY1", StringComparison.OrdinalIgnoreCase)) ?? Screen.PrimaryScreen)?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        ClientSize = new Size(Math.Min(1100, screen.Width - 60), Math.Min(850, screen.Height - 80));
        Location = new Point(screen.X + Math.Max(0, (screen.Width - Width) / 2), screen.Y + Math.Max(0, (screen.Height - Height) / 2));
        MinimumSize = new Size(390, 600);
        BackColor = Color.FromArgb(7, 16, 38);
        using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("AutecoPersonal.juego.ico"))
            if (icon is not null) Icon = new Icon(icon);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AutecoPersonal.web.zip") ?? throw new InvalidDataException("Faltan los recursos del juego."))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            foreach (var entry in archive.Entries.Where(e => e.Name.Length > 0))
            {
                using var item = entry.Open();
                using var memory = new MemoryStream(); item.CopyTo(memory);
                assets["/" + entry.FullName.Replace('\\', '/')] = memory.ToArray();
            }
        Controls.Add(view);
        Shown += async (_, _) => await Initialize();
    }

    async Task Initialize()
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions("--disable-background-networking --no-first-run");
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(dataDirectory, "MotorWeb"), options);
            await view.EnsureCoreWebView2Async(environment);
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += ResourceRequested;
            core.NavigationStarting += (_, e) => { if (!LocalUri(e.Uri)) e.Cancel = true; };
            core.FrameNavigationStarting += (_, e) => { if (!LocalUri(e.Uri)) e.Cancel = true; };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var link) && link.Scheme == "https" && link.Host == "github.com"
                    && (link.AbsolutePath == "/colombianitov2/Auteco-Racers" || link.AbsolutePath.StartsWith("/colombianitov2/Auteco-Racers/", StringComparison.Ordinal)))
                    Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true });
            };
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.ContainsFullScreenElementChanged += (_, _) => SetFullScreen(core.ContainsFullScreenElement);
            core.Navigate(Origin + "/index.html");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("Este juego necesita Microsoft Edge WebView2 Runtime, incluido en los Windows recientes. No se ha instalado ni cambiado nada en el equipo.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex) { MessageBox.Show("No se pudo cargar el juego.\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); Close(); }
    }

    static bool LocalUri(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "auteco.personal" && uri.IsDefaultPort;

    async void ResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        using var deferral = e.GetDeferral();
        try
        {
            if (!LocalUri(e.Request.Uri)) { Respond(e, 403, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Recurso externo bloqueado")); return; }
            var uri = new Uri(e.Request.Uri);
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                if (path == "/api/update/check" && e.Request.Method == "GET")
                {
                    try { JsonResponse(e, 200, await updater.CheckAsync()); }
                    catch { JsonResponse(e, 503, new { error = "No se pudo consultar GitHub. Revisa la conexión o inténtalo más tarde." }); }
                    return;
                }
                if (path == "/api/update/install" && e.Request.Method == "POST")
                {
                    if (preparingUpdate) { JsonResponse(e, 409, new { error = "La actualización ya está en curso." }); return; }
                    preparingUpdate = true;
                    try
                    {
                        var prepared = await updater.PrepareAsync();
                        JsonResponse(e, 200, new { restarting = true });
                        restartTimer = new System.Windows.Forms.Timer { Interval = 750 };
                        restartTimer.Tick += (_, _) =>
                        {
                            restartTimer.Stop();
                            try
                            {
                                var helper = new ProcessStartInfo(prepared.PayloadPath) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                                helper.ArgumentList.Add("--apply-update");
                                helper.ArgumentList.Add(Environment.ProcessId.ToString());
                                helper.ArgumentList.Add(Environment.ProcessPath!);
                                helper.ArgumentList.Add(prepared.Sha256);
                                _ = Process.Start(helper) ?? throw new InvalidOperationException("No se pudo iniciar la actualización.");
                                Close();
                            }
                            catch (Exception ex)
                            {
                                preparingUpdate = false;
                                MessageBox.Show("No se pudo reiniciar para actualizar. Tus puntajes se conservan.\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        };
                        restartTimer.Start();
                    }
                    catch { preparingUpdate = false; JsonResponse(e, 503, new { error = "No se pudo descargar o verificar la actualización. No se cambió el juego ni sus puntajes." }); }
                    return;
                }
                if (path == "/api/scores" && e.Request.Method == "GET") { JsonResponse(e, 200, store.Snapshot()); return; }
                if ((path == "/api/scores" || path == "/api/settings") && e.Request.Method == "POST")
                {
                    using var content = e.Request.Content ?? throw new InvalidDataException("Petición vacía.");
                    using var reader = new StreamReader(content, Encoding.UTF8);
                    var buffer = new char[65537]; var count = 0;
                    while (count < buffer.Length)
                    {
                        var read = await reader.ReadAsync(buffer.AsMemory(count));
                        if (read == 0) break; count += read;
                    }
                    if (count > 65536) throw new InvalidDataException("Petición demasiado grande.");
                    using var json = JsonDocument.Parse(new string(buffer, 0, count));
                    JsonResponse(e, 200, path == "/api/scores" ? store.Add(json.RootElement) : store.Settings(json.RootElement));
                    return;
                }
                JsonResponse(e, 404, new { error = "Operación no disponible." }); return;
            }
            if (path == "/") path = "/index.html";
            if (e.Request.Method != "GET" || !assets.TryGetValue(path, out var bytes)) { Respond(e, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Archivo no disponible")); return; }
            var type = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8",
                ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".svg" => "image/svg+xml", ".ico" => "image/x-icon", ".ttf" => "font/ttf", ".woff2" => "font/woff2", _ => "application/octet-stream"
            };
            Respond(e, 200, type, bytes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException)
        { JsonResponse(e, 400, new { error = "No se pudo validar la partida o los ajustes." }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { JsonResponse(e, 500, new { error = "No se pudo guardar. Comprueba que la carpeta del juego permite escritura." }); }
        catch { JsonResponse(e, 500, new { error = "No se pudo completar la operación local." }); }
    }

    void JsonResponse(CoreWebView2WebResourceRequestedEventArgs e, int status, object value) => Respond(e, status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(value, ScoreStore.Json));
    void Respond(CoreWebView2WebResourceRequestedEventArgs e, int status, string type, byte[] bytes)
    {
        e.Response = view.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(bytes, false), status, status == 200 ? "OK" : "Error",
            "Content-Type: " + type + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n");
    }

    void SetFullScreen(bool enabled)
    {
        if (fullscreen == enabled) return;
        fullscreen = enabled;
        if (enabled) { savedBounds = Bounds; FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Maximized; }
        else { WindowState = FormWindowState.Normal; FormBorderStyle = FormBorderStyle.Sizable; Bounds = savedBounds; }
    }
    protected override void Dispose(bool disposing) { if (disposing) { restartTimer?.Dispose(); view.Dispose(); } base.Dispose(disposing); }
}
