using System.Text.Json;

namespace DisplayManager.Core;

internal static class ConfigurationFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true
    };

    public static void Write<T>(string file, T value, bool overwrite = false)
    {
        file = Path.GetFullPath(file);
        string temporary = Path.Combine(Path.GetDirectoryName(file)!, $".displaymanager-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                JsonSerializer.Serialize(stream, value, Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, file, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static T? Read<T>(string file)
    {
        using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Read<T>(stream);
    }

    public static T? Read<T>(Stream stream) => JsonSerializer.Deserialize<T>(stream, Options);
}
