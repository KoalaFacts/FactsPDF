using System.Text;
using System.Text.Json;
using FactsPDF.CompatHost;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: FactsPDF.CompatHost <environment.json>");
    return 2;
}

var environment = JsonSerializer.Deserialize(
    File.ReadAllText(args[0], Encoding.UTF8),
    HostJsonContext.Default.HostEnvironment)
    ?? throw new InvalidOperationException("Environment JSON deserialized to null.");

var renderer = new Renderer(environment);

using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { NewLine = "\n" };

while (input.ReadLine() is { } line)
{
    line = line.TrimStart('\uFEFF');
    if (string.IsNullOrWhiteSpace(line))
    {
        continue;
    }

    var request = JsonSerializer.Deserialize(line, HostJsonContext.Default.HostRequest)
        ?? throw new InvalidOperationException("Request JSON deserialized to null.");
    var response = renderer.Render(request);
    output.WriteLine(JsonSerializer.Serialize(response, HostJsonContext.Default.HostResponse));
    output.Flush();
}

return 0;
