namespace Fleet.UnitTests;

internal static class TestPaths
{
    public static string RoutesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "routes");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException($"data/routes not found above {AppContext.BaseDirectory}");
    }
}