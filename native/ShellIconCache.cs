using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AutecoPersonal;

internal static class ShellIconCache
{
    internal sealed record Entry(string IconFile, int ResourceIndex, int ImageIndex);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref FileInfo info, uint size, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern void SHUpdateImageW(string iconFile, int index, uint flags, int imageIndex);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern void SHChangeNotify(uint eventId, uint flags, string item1, IntPtr item2);
    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] static extern bool DestroyIcon(IntPtr icon);

    internal static Entry[] Capture(string path)
    {
        Application.OleRequired();
        var result = new List<Entry>();
        using (var file = File.OpenRead(path))
            if (file.ReadByte() != 'M' || file.ReadByte() != 'Z') return [];
        var location = new FileInfo();
        if (SHGetFileInfoW(path, 0, ref location, (uint)Marshal.SizeOf<FileInfo>(), 0x1000) == IntPtr.Zero)
            return [];
        var iconFile = string.IsNullOrWhiteSpace(location.DisplayName) ? Path.GetFullPath(path) : location.DisplayName;
        if (!string.Equals(Path.GetFullPath(iconFile), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return [];
        foreach (var size in new uint[] { 0, 1 })
        {
            var system = new FileInfo();
            if (SHGetFileInfoW(path, 0, ref system, (uint)Marshal.SizeOf<FileInfo>(), 0x4000 | size) != IntPtr.Zero)
                result.Add(new Entry(iconFile, location.IconIndex, system.IconIndex));
        }
        return result.Distinct().ToArray();
    }

    internal static object Describe(string path)
    {
        var info = new FileInfo();
        var status = SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<FileInfo>(), 0x1000);
        var system = new FileInfo();
        var systemStatus = SHGetFileInfoW(path, 0, ref system, (uint)Marshal.SizeOf<FileInfo>(), 0x4000);
        return new { locationAvailable = status != IntPtr.Zero, location = info.DisplayName, resourceIndex = info.IconIndex, systemAvailable = systemStatus != IntPtr.Zero, systemIndex = system.IconIndex };
    }

    internal static void Refresh(string path, Entry[]? previous = null)
    {
        foreach (var entry in previous ?? Capture(path))
            SHUpdateImageW(entry.IconFile, entry.ResourceIndex, 0, entry.ImageIndex);
        // Explorer can keep a different icon size cached even after UPDATEITEM.
        // Invalidate the shell image cache without restarting Explorer or deleting cache files.
        SHChangeNotify(0x08000000, 0x00001000, IntPtr.Zero, IntPtr.Zero);
        SHChangeNotify(0x00002000, 0x00001005, path, IntPtr.Zero);
        SHChangeNotify(0x00001000, 0x00001005, Path.GetDirectoryName(Path.GetFullPath(path))!, IntPtr.Zero);
    }

    internal static string? CachedIconHash(string path, string? preview = null)
    {
        var info = new FileInfo();
        if (SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<FileInfo>(), 0x100) == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;
        try
        {
            using var icon = Icon.FromHandle(info.Icon);
            using var bitmap = icon.ToBitmap();
            if (preview is not null) bitmap.Save(preview, System.Drawing.Imaging.ImageFormat.Png);
            return BitmapHash(bitmap);
        }
        finally { DestroyIcon(info.Icon); }
    }

    internal static string ExpectedIconHash(string? preview = null)
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("AutecoPersonal.juego.ico") ?? throw new InvalidDataException("Falta el icono del juego.");
        using var icon = new Icon(resource, 32, 32);
        using var bitmap = icon.ToBitmap();
        if (preview is not null) bitmap.Save(preview, System.Drawing.Imaging.ImageFormat.Png);
        return BitmapHash(bitmap);
    }

    static string BitmapHash(Bitmap image)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(image.Width); writer.Write(image.Height);
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++) writer.Write(image.GetPixel(x, y).ToArgb());
        return Convert.ToHexString(SHA256.HashData(bytes.ToArray()));
    }
}
