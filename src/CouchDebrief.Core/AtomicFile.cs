using System.Text;

namespace CouchDebrief.Core;

/// <summary>Writes a whole file or nothing: a crash or a full disk mid-write leaves the old file as it was.</summary>
public static class AtomicFile
{
    /// <summary>
    /// Writes <paramref name="text"/> to <c>path.tmp</c> in the same folder (created if missing), then moves it over
    /// <paramref name="path"/>. Throws what the file system throws; a failed write never leaves the temp file behind.
    /// </summary>
    public static void Write(string path, string text) => Write(path, new UTF8Encoding(false).GetBytes(text));

    /// <summary>The same for a file whose encoding is not ours to pick.</summary>
    public static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
