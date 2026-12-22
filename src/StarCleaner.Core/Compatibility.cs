using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace System
{
    /// <summary>String overloads introduced after .NET Framework 4.8.</summary>
    public static class StringCompatibilityExtensions
    {
        public static bool Contains(this string source, string value, StringComparison comparison) =>
            source.IndexOf(value, comparison) >= 0;

        public static string Replace(this string source, string oldValue, string newValue, StringComparison comparison)
        {
            if (comparison == StringComparison.Ordinal)
            {
                return source.Replace(oldValue, newValue);
            }

            var options = comparison == StringComparison.OrdinalIgnoreCase
                ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
                : RegexOptions.None;
            return Regex.Replace(source, Regex.Escape(oldValue), newValue.Replace("$", "$$"), options);
        }
    }
}

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}

namespace StarCleaner.Core
{
    /// <summary>
    /// Small compatibility helpers for building the application on .NET Framework
    /// 4.8 (Windows 7 SP1 / 8.1 / Server 2008 R2 SP1+ and 32-bit Windows).
    /// </summary>
    public static class Compat
    {
        public static void ThrowIfNull(object? value)
        {
            if (value is null)
            {
                throw new ArgumentNullException();
            }
        }

        public static double Clamp(double value, double minimum, double maximum) =>
            value < minimum ? minimum : (value > maximum ? maximum : value);

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(data));
            }
        }

        public static string Sha256Hex(Stream stream)
        {
            using (var sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(stream));
            }
        }

        public static string ToHex(byte[] bytes) =>
            BitConverter.ToString(bytes).Replace("-", string.Empty);

        public static void ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            var total = 0;
            while (total < count)
            {
                var read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    throw new EndOfStreamException();
                }

                total += read;
            }
        }

        public static FileSystemInfo[] GetFileSystemInfos(string directory)
        {
            try
            {
                return new DirectoryInfo(directory).GetFileSystemInfos();
            }
            catch
            {
                return Array.Empty<FileSystemInfo>();
            }
        }

        public static IReadOnlyList<string> EnumerateFilesRecursive(string root, string pattern)
        {
            var results = new List<string>();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                return results;
            }

            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var directory = pending.Pop();
                try
                {
                    foreach (var file in Directory.GetFiles(directory, pattern))
                    {
                        results.Add(file);
                    }

                    foreach (var child in Directory.GetDirectories(directory))
                    {
                        try
                        {
                            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                            {
                                pending.Push(child);
                            }
                        }
                        catch
                        {
                            // Ignore inaccessible child directories.
                        }
                    }
                }
                catch
                {
                    // Ignore inaccessible directories.
                }
            }

            return results;
        }

        public static string GetRelativePath(string basePath, string path)
        {
            var normalizedBase = PathNormalizer.Normalize(basePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var normalizedPath = PathNormalizer.Normalize(path);
            var prefix = normalizedBase + Path.DirectorySeparatorChar;
            if (normalizedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return normalizedPath.Substring(prefix.Length);
            }

            return Path.GetFileName(normalizedPath);
        }

        public static void MoveFileOverwrite(string source, string destination)
        {
            if (File.Exists(destination))
            {
                File.Delete(destination);
            }

            File.Move(source, destination);
        }

        public static bool IsPathFullyQualified(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
            {
                return false;
            }

            return path.StartsWith("\\\\", StringComparison.Ordinal) ||
                   (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\');
        }

        public static string TrimEndingDirectorySeparator(string path)
        {
            var root = Path.GetPathRoot(path);
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static bool MatchesWildcard(string pattern, string fileName)
        {
            var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return Regex.IsMatch(fileName, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }
}
