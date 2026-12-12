namespace EQLTracker.Core.Config;

/// <summary>
/// Shared local application data paths and atomic file write helpers.
/// </summary>
public static class FileStorage
{
    public static string GetDefaultPath(string fileName) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EQL_Tracker",
            fileName);

    public static void WriteTextAtomic(string filePath, string content)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tmpPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, content);
            File.Move(tmpPath, filePath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
            }
            catch
            {
                // Best effort temp cleanup
            }
        }
    }
}
