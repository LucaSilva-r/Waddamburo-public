using System.Runtime.InteropServices;
using System.Text;

namespace Waddamburo.Platform.Sdl;

/// <summary>
/// What the process has left on iOS, for bug reports: an allocation there fails with gigabytes of memory free when the
/// address space (a few GB without an entitlement a sideloaded app can't carry) is used up.
/// </summary>
public static unsafe partial class MachMemory
{
    /// <summary>One line for the log; null anywhere but on iOS and macOS.</summary>
    public static string? Describe()
    {
        if (!OperatingSystem.IsIOS() && !OperatingSystem.IsMacOS())
            return null;
        try
        {
            return describe();
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static string? describe()
    {
        var task = TaskSelf();
        // task_vm_info, up to max_address (revision 1): 21 64-bit words, counted in 32-bit ones.
        var info = stackalloc ulong[21];
        var count = 42u;
        if (TaskInfo(task, 22, info, &count) != 0)
            return null;
        ulong footprint = info[18], lowest = info[19], highest = info[20];

        ulong used = 0, largest = 0, at = lowest;
        var tags = new SortedDictionary<uint, ulong>();
        var region = stackalloc uint[16];
        while (at < highest)
        {
            ulong start = at, size = 0;
            var regionCount = 11u; // vm_region_extended_info
            uint name = 0;
            if (Region(task, &start, &size, 13, region, &regionCount, &name) != 0 || start >= highest)
                break;
            largest = Math.Max(largest, start - at);
            used += size;
            tags[region[1]] = tags.GetValueOrDefault(region[1]) + size;
            at = start + size;
        }
        if (at < highest)
            largest = Math.Max(largest, highest - at);
        var line = new StringBuilder(FormattableString.Invariant(
            $"Memory: {mib(footprint)} MiB used, {mib(OperatingSystem.IsIOS() ? Available() : 0)} left; address space {mib(used)} of {mib(highest - lowest)} MiB, largest gap {mib(largest)}; by tag"));
        foreach (var (tag, size) in tags.OrderByDescending(pair => pair.Value).Take(8))
            line.Append(FormattableString.Invariant($" {tag}:{mib(size)}"));
        return line.ToString();
    }

    private static ulong mib(ulong bytes) => bytes >> 20;

    [LibraryImport("libSystem.dylib", EntryPoint = "task_self_trap")]
    private static partial uint TaskSelf();

    [LibraryImport("libSystem.dylib", EntryPoint = "task_info")]
    private static partial int TaskInfo(uint task, uint flavor, void* info, uint* count);

    [LibraryImport("libSystem.dylib", EntryPoint = "mach_vm_region")]
    private static partial int Region(uint task, ulong* address, ulong* size, int flavor, void* info, uint* count, uint* name);

    [LibraryImport("libSystem.dylib", EntryPoint = "os_proc_available_memory")]
    private static partial ulong Available();
}
