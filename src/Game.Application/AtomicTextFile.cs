namespace Game.Application;

public static class AtomicTextFile
{
    public static void Write(string path, string content, string? backupPath = null) =>
        WriteCore(path, content, backupPath, overwrite: true);

    public static void Create(string path, string content) =>
        WriteCore(path, content, null, overwrite: false);

    private static void WriteCore(string path, string content, string? backupPath, bool overwrite)
    {
        var absolutePath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);
        var temporaryPath = absolutePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new StreamWriter(stream, leaveOpen: true))
                {
                    writer.Write(content);
                    writer.Flush();
                }
                stream.Flush(flushToDisk: true);
            }
            if (backupPath is not null && File.Exists(absolutePath))
            {
                File.Replace(temporaryPath, absolutePath, backupPath);
            }
            else
            {
                File.Move(temporaryPath, absolutePath, overwrite);
            }
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
