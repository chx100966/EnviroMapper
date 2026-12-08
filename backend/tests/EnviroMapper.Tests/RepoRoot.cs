namespace EnviroMapper.Tests;

internal static class RepoRoot
{
    /// <summary>The repository root: the first parent directory with schemas/ in it.</summary>
    public static string Path { get; } = Find();

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(System.IO.Path.Combine(dir.FullName, "schemas", "telemetry")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("repository root (with schemas/telemetry) not found");
    }
}
