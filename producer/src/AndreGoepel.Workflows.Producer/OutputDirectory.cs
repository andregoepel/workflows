namespace AndreGoepel.Workflows.Producer;

internal static class OutputDirectory
{
    /// <summary>Creates the directory for one attempt and never reuses an existing one.</summary>
    internal static void Create(string path)
    {
        ProducerRefusal.Unless(!Path.Exists(path), "Manifest output already exists");
        Directory.CreateDirectory(path);
    }
}
