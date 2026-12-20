using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Studio.Desktop;

internal sealed class StudioKey(string path)
{
    private const int MaxKeyLength = 512;
    private const int NoUi = 1;
    internal static StudioKey ForCurrentUser { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RookieArchViz", "Secrets", "openrouter.key"));

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    internal static bool IsValidInput(string key) =>
        key.Length is >= 16 and <= MaxKeyLength && key.All(c => c is > ' ' and < '\u007f');

    internal bool HasSavedKey => File.Exists(path);
    internal static string EnvironmentKey => Environment.GetEnvironmentVariable("ARCHVIZ_OPENROUTER_API_KEY")?.Trim() ?? "";

    internal string Load()
    {
        string encrypted;
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length is 0 or > 16384) throw new InvalidDataException("Invalid encrypted API key file.");
            using var reader = new StreamReader(input);
            encrypted = reader.ReadToEnd();
        }
        catch (FileNotFoundException) { return EnvironmentKey; }
        catch (DirectoryNotFoundException) { return EnvironmentKey; }

        // Compatible with the hex-encoded DPAPI payload written by ConvertFrom-SecureString.
        var plaintext = Transform(Convert.FromHexString(encrypted.Trim()), protect: false);
        try { return Encoding.Unicode.GetString(plaintext).Trim(); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    internal void Save(string candidate)
    {
        var key = candidate.Trim();
        if (!IsValidInput(key)) throw new ArgumentException("Invalid OpenRouter key.");
        var plaintext = Encoding.Unicode.GetBytes(key);
        byte[] encrypted;
        try { encrypted = Transform(plaintext, protect: true); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, Convert.ToHexString(encrypted).ToLowerInvariant());
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static byte[] Transform(byte[] bytes, bool protect)
    {
        var input = new Blob { Length = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) };
        Blob output = default;
        try
        {
            Marshal.Copy(bytes, 0, input.Data, bytes.Length);
            bool success = protect
                ? CryptProtectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NoUi, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NoUi, out output);
            if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
            var transformed = new byte[output.Length];
            Marshal.Copy(output.Data, transformed, 0, transformed.Length);
            return transformed;
        }
        finally
        {
            if (protect) Clear(input);
            Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero)
            {
                if (!protect) Clear(output);
                LocalFree(output.Data);
            }
        }
    }

    private static void Clear(Blob blob)
    {
        for (int i = 0; i < blob.Length; i++) Marshal.WriteByte(blob.Data, i, 0);
    }
}
