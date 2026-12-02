using System;
using System.IO;

namespace ShareNest
{
    /// <summary>Validates that a user-selected share folder remains inside shared internal storage.</summary>
    public static class ShareRootPath
    {
        public static string Resolve(string storageRoot, string selectedRoot)
        {
            if (string.IsNullOrWhiteSpace(storageRoot))
                throw new ArgumentException("Storage root is required.", nameof(storageRoot));

            string basePath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(storageRoot));
            if (string.IsNullOrWhiteSpace(selectedRoot))
                return basePath;

            string selectedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selectedRoot));
            string prefix = basePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            StringComparison comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!string.Equals(selectedPath, basePath, comparison)
                && !selectedPath.StartsWith(prefix, comparison))
                throw new UnauthorizedAccessException("Choose a folder inside internal storage.");

            return selectedPath;
        }
    }
}
