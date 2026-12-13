namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>Private seekable staging. The last handle closing also removes the file after a crash.</summary>
internal static class BatchTemporaryFile
{
    internal static FileStream Open()
    {
        var settings = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
            Options = FileOptions.Asynchronous
        };
        if (OperatingSystem.IsWindows())
            settings.Options |= FileOptions.DeleteOnClose;
        else
            settings.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var stream = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), settings);
        try
        {
            if (!OperatingSystem.IsWindows()) File.Delete(stream.Name);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
