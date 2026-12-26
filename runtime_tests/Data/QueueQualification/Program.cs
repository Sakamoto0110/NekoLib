using System.Globalization;
using System.Runtime.InteropServices;

namespace NekoLib.RuntimeTests.Data;

internal enum Storage
{
    SqliteMemory,
    SqliteFile,
    SqlServerTempDb
}

internal enum WritePath
{
    Individual,
    Portable,
    PreferNative
}

internal enum ObservationMode
{
    Disabled,
    Forwarding,
    Active
}

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 6 ||
            !Enum.TryParse(args[0], out Storage storage) || storage.ToString() != args[0] ||
            !int.TryParse(args[1], out var rows) || rows is < 1 or > 1_000_000 ||
            !int.TryParse(args[2], out var batchSize) || batchSize < 1 || batchSize > rows ||
            !int.TryParse(args[3], out var repeats) || repeats is < 1 or > 20 ||
            args[4].Length != 40 || args[4].Any(c => !Uri.IsHexDigit(c)))
        {
            Console.Error.WriteLine("Usage: <storage> <rows> <batch-size> <repeats> <source-commit> <workspace>");
            return 2;
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
#if NETFRAMEWORK
        AppDomain.MonitoringIsEnabled = true;
        const string target = "net481";
#else
        const string target = "net9.0";
#endif

        try
        {
            Console.WriteLine(
                "SourceCommit,Target,Runtime,Provider,ProviderVersion,EngineVersion,Storage,StorageDetails," +
                "WritePath,ProviderExecution,Observation,Rows,BatchSize,Repeat,WallMs,AllocationCounter," +
                "AllocatedBytes,BytesPerRow,Gen0,Gen1,Gen2,DispatchesObserved,SuccessesObserved,CommittedRows,IdSum");
            WritePath[] paths = [WritePath.Individual];
#if QUALIFICATION_BATCH
            paths = storage == Storage.SqlServerTempDb
                ? [WritePath.Individual, WritePath.Portable, WritePath.PreferNative]
                : [WritePath.Individual, WritePath.Portable];
#endif

            // Rotate the case order across repetitions. Every case gets a fresh database or temporary table.
            var cases = (from path in paths
                         from mode in (ObservationMode[])Enum.GetValues(typeof(ObservationMode))
                         select (path, mode)).ToArray();
            for (var repeat = 0; repeat < repeats; repeat++)
            {
                for (var index = 0; index < cases.Length; index++)
                {
                    var (path, mode) = cases[(repeat + index) % cases.Length];
                    string result = await QueueWorkload.MeasureAsync(
                        storage, path, mode, rows, batchSize, repeat + 1, args[5]).ConfigureAwait(false);
                    Console.WriteLine($"{args[4]},{target},{RuntimeInformation.FrameworkDescription},{result}");
                }
            }

            return 0;
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine(failure);
            return 1;
        }
    }
}
