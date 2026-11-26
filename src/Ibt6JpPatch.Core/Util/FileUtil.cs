using System.Security.Cryptography;
using System.Text;

namespace Ibt6JpPatch.Core.Util;

/// <summary>
/// Another program (the game, a spreadsheet, an antivirus scan) holds the file open, so it cannot be replaced right now.
/// Deliberately not an UnauthorizedAccessException: restarting as administrator cannot help.
/// </summary>
public sealed class FileInUseException(string path, Exception? inner = null)
    : IOException($"ほかのプログラム（ゲームなど）がファイルを使用中のため、置き換えられません: {path}", inner)
{
    public string FilePath { get; } = path;
}

public static class FileUtil
{
    private const string TempSuffix = ".jppatch-tmp";

    /// <summary>
    /// SHA-256 of a file. It is opened with full sharing, so a program that has the file open for writing
    /// does not make the status check fail.
    /// </summary>
    public static string Sha256OfFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>The temp file used next to <paramref name="path"/> while it is replaced (left behind only if the process dies).</summary>
    public static string TempPathFor(string path) => path + TempSuffix;

    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>First 16 hex chars of SHA-256 over the UTF-8 bytes of <paramref name="text"/>.
    /// Used to check that a CSV cell still holds the text a translation was made for, without storing that text.</summary>
    public static string ShortTextHash(string text) => Sha256(Encoding.UTF8.GetBytes(text))[..16].ToLowerInvariant();

    /// <summary>Writes to a temp file next to <paramref name="path"/> and then moves it over the target.</summary>
    public static void WriteAllBytesAtomic(string path, byte[] data)
    {
        string tmp = TempPathFor(path);
        try
        {
            TryDelete(tmp); // a leftover of an interrupted run
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data);
                fs.Flush(flushToDisk: true);
            }

            ReplaceWith(tmp, path);
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    /// <summary>Copies via a temp file so the destination is never left half-written.</summary>
    public static void CopyAtomic(string source, string destination)
    {
        string tmp = TempPathFor(destination);
        try
        {
            TryDelete(tmp); // a leftover of an interrupted run
            File.Copy(source, tmp, overwrite: true);
            ClearReadOnly(tmp); // File.Copy also copies a read-only attribute of the source
            ReplaceWith(tmp, destination);
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    /// <summary>Removes the read-only attribute, if the file exists and has it.</summary>
    public static void ClearReadOnly(string path)
    {
        var info = new FileInfo(path);
        if (info.Exists && info.IsReadOnly)
        {
            info.IsReadOnly = false;
        }
    }

    /// <summary>
    /// Deletes a directory tree, read-only entries included (Directory.Delete refuses those).
    /// A link (junction / symbolic link) is removed itself: what it points to is never entered or changed.
    /// </summary>
    /// <remarks>
    /// The tree is walked here on purpose: recursive enumeration follows junctions (so it would reach files outside
    /// the tree, and loop forever on a junction to an ancestor), and Directory.Delete(recursive: true) fails on a junction
    /// for a standard user (it tries DeleteVolumeMountPoint, which needs administrator rights).
    /// </remarks>
    public static void DeleteDirectory(string path)
    {
        var dir = new DirectoryInfo(path);
        if (dir.Exists)
        {
            DeleteTree(dir);
        }
    }

    private static void DeleteTree(DirectoryInfo dir)
    {
        if (!dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (var entry in dir.EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo subdirectory)
                {
                    DeleteTree(subdirectory);
                    continue;
                }

                if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    ClearReadOnly(entry);
                }

                entry.Delete(); // a file symbolic link: deletes the link only
            }

            ClearReadOnly(dir);
        }

        dir.Delete(); // not recursive: for a link this removes only the link
    }

    private static void ClearReadOnly(FileSystemInfo entry)
    {
        if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                ClearReadOnly(path);
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Moves <paramref name="tmp"/> over <paramref name="destination"/>, keeping the destination's read-only attribute.</summary>
    private static void ReplaceWith(string tmp, string destination)
    {
        // Replacing a read-only file fails even for an administrator: clear the attribute for the move, then put it back.
        var info = new FileInfo(destination);
        bool readOnly = info.Exists && info.IsReadOnly;
        if (readOnly)
        {
            info.IsReadOnly = false;
        }

        try
        {
            File.Move(tmp, destination, overwrite: true);
        }
        catch (UnauthorizedAccessException) when (IsInUse(destination))
        {
            // File.Move reports a file held open by another process as "access denied" whatever the sharing mode.
            // The temp file was just written next to it, so the folder itself is writable. The access-denied exception
            // is deliberately not kept as the inner exception: nothing must mistake this for missing permissions.
            TrySetReadOnly(destination, readOnly);
            throw new FileInUseException(destination);
        }
        catch
        {
            TrySetReadOnly(destination, readOnly);
            throw;
        }

        TrySetReadOnly(destination, readOnly);
    }

    private static bool IsInUse(string path)
    {
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return false; // missing, or really not writable
        }
        catch (IOException)
        {
            return true; // sharing violation: another program has it open
        }
    }

    private static void TrySetReadOnly(string path, bool readOnly)
    {
        if (!readOnly)
        {
            return;
        }

        try
        {
            new FileInfo(path).IsReadOnly = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
