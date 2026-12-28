using System;
using System.IO;
using System.Linq;
using System.Security;

namespace RSBot.Bridge;

internal static class BridgeScriptPathPolicy
{
    public static bool TryResolve(string scriptsRoot, string requestedPath, out string resolvedPath, out string error)
    {
        resolvedPath = null;
        error = "Only an existing .rbs file inside the bot Scripts folder may be selected.";
        if (string.IsNullOrWhiteSpace(scriptsRoot) || string.IsNullOrWhiteSpace(requestedPath))
            return false;
        if (Path.IsPathRooted(requestedPath) || requestedPath.Any(char.IsControl))
            return false;

        try
        {
            var rootDirectory = new DirectoryInfo(Path.GetFullPath(scriptsRoot));
            if (!rootDirectory.Exists)
                return false;

            if (rootDirectory.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo rootTarget)
                rootDirectory = rootTarget;

            var rootPath = Path.GetFullPath(rootDirectory.FullName)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var segments = requestedPath.Split(new[] { '\\', '/' }, StringSplitOptions.None);
            if (
                segments.Length == 0
                || segments.Any(segment =>
                    string.IsNullOrWhiteSpace(segment) || segment is "." or ".." || segment.Contains(':')
                )
            )
                return false;

            var directoryPath = rootPath;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                var nextDirectory = new DirectoryInfo(Path.Combine(directoryPath, segments[i]));
                if (!nextDirectory.Exists)
                    return false;

                if (nextDirectory.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo directoryTarget)
                    nextDirectory = directoryTarget;

                directoryPath = Path.GetFullPath(nextDirectory.FullName);
                if (!IsWithinRoot(rootPath, directoryPath))
                    return false;
            }

            var fileName = segments[^1];
            if (!string.Equals(Path.GetExtension(fileName), ".rbs", StringComparison.OrdinalIgnoreCase))
                return false;

            var file = new FileInfo(Path.Combine(directoryPath, fileName));
            if (!file.Exists)
                return false;

            var finalFile = file.ResolveLinkTarget(returnFinalTarget: true) ?? file;
            if (finalFile is not FileInfo)
                return false;

            var finalPath = Path.GetFullPath(finalFile.FullName);
            if (!IsWithinRoot(rootPath, finalPath))
                return false;

            resolvedPath = finalPath;
            error = string.Empty;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (SecurityException)
        {
            return false;
        }
    }

    private static bool IsWithinRoot(string rootPath, string candidatePath)
    {
        var rootPrefix = rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootPath
            : rootPath + Path.DirectorySeparatorChar;
        return candidatePath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);
    }
}
