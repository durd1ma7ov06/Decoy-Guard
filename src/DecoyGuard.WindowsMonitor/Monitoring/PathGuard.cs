namespace DecoyGuard.WindowsMonitor.Monitoring;

public static class PathGuard
{
    public static string NormalizeDirectory(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full + Path.DirectorySeparatorChar;
    }

    public static bool IsInsideRoot(string rootPath, string candidatePath)
    {
        var normalizedRoot = NormalizeDirectory(rootPath);
        var normalizedCandidate = Path.GetFullPath(candidatePath);

        return normalizedCandidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsReparsePoint(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return false;
        }

        var attrs = File.GetAttributes(path);
        return (attrs & FileAttributes.ReparsePoint) != 0;
    }

    public static bool IsSafePath(string rootPath, string candidatePath)
    {
        if (!IsInsideRoot(rootPath, candidatePath)) return false;

        var root = Path.GetFullPath(rootPath);
        var candidate = Path.GetFullPath(candidatePath);
        if (IsReparsePoint(root)) return false;

        var relative = Path.GetRelativePath(root, candidate);
        var current = root;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if (IsReparsePoint(current)) return false;
        }
        return true;
    }

    public static string GetNormalizedRelativePath(string rootPath, string fullPath)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(rootPath), Path.GetFullPath(fullPath));
        return relative.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
    }
}

