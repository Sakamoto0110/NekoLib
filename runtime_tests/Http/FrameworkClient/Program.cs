using System;
using System.Threading.Tasks;

namespace NekoLib.Http.RuntimeTests.Hosting;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length != 1 || !int.TryParse(args[0], out var port) || port is < 1 or > 65535)
            return 2;
        try
        {
            await RoundTrip.RunAsync(port);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.GetType().Name);
            Console.Error.WriteLine(error.StackTrace);
            return 1;
        }
    }
}
