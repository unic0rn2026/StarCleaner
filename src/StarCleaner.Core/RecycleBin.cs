using System.Runtime.InteropServices;

namespace StarCleaner.Core;

public sealed record RecycleBinInfo(bool Available, long Bytes, long ItemCount, string? Error = null);

public sealed record RecycleBinEmptyResult(bool Succeeded, long FreedBytes, long ItemCount, string? Error = null);

public interface IRecycleBinService
{
    RecycleBinInfo Query();

    RecycleBinEmptyResult Empty();
}

/// <summary>Accesses the real Windows Recycle Bin through shell32.</summary>
public sealed class ShellRecycleBinService : IRecycleBinService
{
    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    public RecycleBinInfo Query() => RunOnSta(QueryCore);

    public RecycleBinEmptyResult Empty() => RunOnSta(EmptyCore);

    private static RecycleBinInfo QueryCore()
    {
        try
        {
            var info = new ShQueryRbInfo
            {
                cbSize = (uint)Marshal.SizeOf<ShQueryRbInfo>(),
            };

            var result = SHQueryRecycleBin(null, ref info);
            if (result < 0)
            {
                return new RecycleBinInfo(false, 0, 0, FormatHResult(result));
            }

            return new RecycleBinInfo(true, Math.Max(0, info.i64Size), Math.Max(0, info.i64NumItems));
        }
        catch (Exception ex)
        {
            return new RecycleBinInfo(false, 0, 0, ex.Message);
        }
    }

    private static RecycleBinEmptyResult EmptyCore()
    {
        try
        {
            var before = QueryCore();
            var result = SHEmptyRecycleBin(
                IntPtr.Zero,
                null,
                SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);

            if (result < 0)
            {
                return new RecycleBinEmptyResult(
                    false,
                    before.Available ? before.Bytes : 0,
                    before.Available ? before.ItemCount : 0,
                    FormatHResult(result));
            }

            return new RecycleBinEmptyResult(
                true,
                before.Available ? before.Bytes : 0,
                before.Available ? before.ItemCount : 0);
        }
        catch (Exception ex)
        {
            return new RecycleBinEmptyResult(false, 0, 0, ex.Message);
        }
    }

    private static string FormatHResult(int result) => $"0x{(uint)result:X8}";

    private static T RunOnSta<T>(Func<T> action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return action();
        }

        T? result = default;
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        })
        {
            IsBackground = true,
            Name = "StarCleaner.ShellRecycleBin",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw new InvalidOperationException(captured.Message, captured);
        }

        return result!;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct ShQueryRbInfo
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}

/// <summary>
/// Implements the recycle-bin contract with a plain sandbox folder. Used only by
/// the opt-in sandbox mode and automated tests; it never touches the real bin.
/// </summary>
public sealed class FolderRecycleBinService : IRecycleBinService
{
    private readonly string _folderPath;

    public FolderRecycleBinService(string folderPath)
    {
        _folderPath = PathNormalizer.Normalize(folderPath);
    }

    public string FolderPath => _folderPath;

    public RecycleBinInfo Query()
    {
        try
        {
            var target = BuildTarget();
            var stats = SafeDirectoryWalker.Walk(
                target,
                DateTime.UtcNow,
                TimeSpan.Zero,
                CancellationToken.None,
                onFile: (_, _, _) => { });

            if (!string.IsNullOrWhiteSpace(stats.Error))
            {
                return new RecycleBinInfo(false, 0, 0, stats.Error);
            }

            return new RecycleBinInfo(true, stats.EligibleBytes, stats.EligibleFiles);
        }
        catch (Exception ex)
        {
            return new RecycleBinInfo(false, 0, 0, ex.Message);
        }
    }

    public RecycleBinEmptyResult Empty()
    {
        try
        {
            var target = BuildTarget();
            var directories = new List<string>();
            long freedBytes = 0;
            long items = 0;
            long skipped = 0;

            var stats = SafeDirectoryWalker.Walk(
                target,
                DateTime.UtcNow,
                TimeSpan.Zero,
                CancellationToken.None,
                onFile: (file, length, _) =>
                {
                    items++;
                    var outcome = FileDeleter.TryDelete(file);
                    if (outcome == DeleteOutcome.Deleted)
                    {
                        freedBytes += length;
                    }
                    else if (outcome == DeleteOutcome.Failed)
                    {
                        skipped++;
                    }
                },
                directoriesToTrim: directories);

            if (!string.IsNullOrWhiteSpace(stats.Error))
            {
                return new RecycleBinEmptyResult(false, freedBytes, items, stats.Error);
            }

            for (var index = directories.Count - 1; index >= 0; index--)
            {
                try
                {
                    var attributes = File.GetAttributes(directories[index]);
                    if ((attributes & FileAttributes.ReparsePoint) == 0 &&
                        !SafeDirectoryWalker.HasReparsePointAncestor(directories[index]))
                    {
                        Directory.Delete(directories[index], recursive: false);
                    }
                }
                catch
                {
                    // Remaining non-empty or locked folders are left untouched.
                }
            }

            return skipped == 0
                ? new RecycleBinEmptyResult(true, freedBytes, items)
                : new RecycleBinEmptyResult(false, freedBytes, items, Localization.Format("Error_FilesBusy", ByteSizeFormatter.FormatCount(skipped)));
        }
        catch (Exception ex)
        {
            return new RecycleBinEmptyResult(false, 0, 0, ex.Message);
        }
    }

    private CleanTarget BuildTarget() =>
        new("sandbox-recycle-bin", Localization.Get("SandboxRecycleName"), _folderPath, _folderPath, skipRecentFiles: false);
}
