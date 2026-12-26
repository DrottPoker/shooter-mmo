using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Mmorpg.Testing.Load;

namespace Mmorpg.DirectoryService.Tests;

// One DirectoryService as it runs in a stack.
internal sealed class DirectoryServiceProcess : LoadServiceProcess
{
    private DirectoryServiceProcess(Uri address, IReadOnlyDictionary<string, string> settings, IReadOnlyCollection<int> processors)
        : base(Assembly, new Dictionary<string, string>(settings) { ["ASPNETCORE_URLS"] = address.GetLeftPart(UriPartial.Authority) }, processors)
    {
        Address = address;
    }

    public Uri Address { get; }

    // Its own build output, where its settings files are. The copy beside the tests has placeholders.
    private static string Assembly
    {
        get
        {
            var tests = new DirectoryInfo(AppContext.BaseDirectory);
            var path = Path.Combine(RepositoryPaths.Root, "src", "Server", "DirectoryService", "bin",
                tests.Parent!.Name, tests.Name, "Mmorpg.DirectoryService.dll");
            return File.Exists(path) ? path : throw new FileNotFoundException("Build DirectoryService first.", path);
        }
    }

    public static async Task<DirectoryServiceProcess> StartAsync(
        IReadOnlyDictionary<string, string> settings, IReadOnlyCollection<int> processors, CancellationToken ct)
    {
        var service = new DirectoryServiceProcess(TestServiceProcess.FreeAddress(), settings, processors);
        try
        {
            await service.WaitUntilReadyAsync(new Uri(service.Address, "/health/ready"), ct);
            return service;
        }
        catch
        {
            service.Dispose();
            throw;
        }
    }
}
