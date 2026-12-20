using Studio.Providers.Mock;
using System.Text.Json;
// Private process protocol: two absolute file paths, no shell, no network, no secrets.
if (args.Length != 2 || args.Any(a => !Path.IsPathFullyQualified(a))) return 2;
try
{
    var provider = new MockProvider();
    Console.WriteLine(JsonSerializer.Serialize(provider.Capabilities));
    await provider.ExecuteAsync(args[0], args[1], null, CancellationToken.None); return 0;
}
catch { Console.Error.WriteLine("MOCK_EXECUTION_FAILED"); return 1; }
