using System.Security.Cryptography;
using System.Text;

namespace Thieves.Answers;

internal sealed partial class LocalPatch
{
    private readonly string directory;
    private readonly string codec;
    private readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    public int Generated { get; private set; }

    public LocalPatch(string directory, string library)
    {
        this.directory = directory;
        // Changing the generator, encoder, or charset must invalidate old output.
        codec = typeof(LocalPatch).Assembly.ManifestModule.ModuleVersionId + ":" +
            FileHash(Path.Combine(library, "AtlusScriptLibrary.dll"));
        var charsets = Path.Combine(library, "Charsets");
        foreach (string path in Directory.EnumerateFiles(charsets, "*", SearchOption.AllDirectories).Order())
            codec += FileHash(path);
        Dialogue.Initialize(charsets);
    }

    private void Generate(string route, byte[] source, byte[]? hints)
    {
        try
        {
            var key = codec + ":" + Hex(source) + ":" + (hints == null ? "" : Hex(hints));
            var path = Path.Combine(directory, route);
            var stamp = path + ".stamp";
            if (File.Exists(stamp) && File.Exists(path) && File.ReadAllText(stamp) == key + ":" + FileHash(path))
            {
                files.Add(route, path);
                return;
            }

            var output = Dialogue.Generate(route, source, hints);
            if (output == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Publish(path, output);
            Publish(stamp, Encoding.UTF8.GetBytes(key + ":" + Hex(output)));
            files.Add(route, path);
            Generated++;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Failed to generate {route}: {ex.Message}", ex);
        }
    }

    // Only complete files become visible, and a failed build never registers old output.
    private static void Publish(string path, byte[] contents)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, contents);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static string Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    private static string FileHash(string path) => Hex(File.ReadAllBytes(path));
}
