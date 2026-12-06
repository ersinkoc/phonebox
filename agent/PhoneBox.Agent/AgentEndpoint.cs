using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The local port of the settings page and the local API. The installed agent uses the port saved in its settings
/// ("port", 8765 unless changed, #682); <c>--port</c> starts a development agent beside the installed one, with its own
/// instance lock.
/// </summary>
public sealed record AgentEndpoint(int Port = AgentEndpoint.DefaultPort, bool FromArgument = false)
{
    public const int DefaultPort = 8765;

    public string SettingsUrl => $"http://127.0.0.1:{Port}/";
    // the installed agent keeps one lock whatever port it saved: a second launch must find it after a port change
    public string MutexName => !FromArgument || Port == DefaultPort ? @"Local\PhoneBox.Agent" : $@"Local\PhoneBox.Agent.{Port}";

    public static bool Valid(int port) => port is >= 1024 and <= 65535;

    /// <summary><c>--port</c> when given, otherwise the saved port (asked only then: a development agent has no use for it).</summary>
    public static AgentEndpoint FromArgs(string[] args, Func<int>? savedPort = null)
    {
        var positions = args.Select((arg, i) => (arg, i)).Where(x => x.arg == "--port").ToArray();
        if (positions.Length == 0) return new(savedPort?.Invoke() ?? DefaultPort);
        var index = positions[0].i;
        if (positions.Length != 1 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out var port) || !Valid(port))
            throw new ArgumentException("--port requires one integer between 1024 and 65535");
        return new(port, FromArgument: true);
    }

    /// <summary>
    /// The port saved in the settings file, read before the settings are loaded so that a second launch opens the
    /// running agent's page. 8765 when the file has none, a bad one, or cannot be read; ConfigStore does the same.
    /// </summary>
    public static int SavedPort(string configPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(configPath),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return DefaultPort;
            var port = DefaultPort;
            // a repeated member, in any letter case, is read last-wins, as ConfigStore reads it
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (!p.Name.Equals("port", StringComparison.OrdinalIgnoreCase)) continue;
                port = p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var v) && Valid(v) ? v : DefaultPort;
            }
            return port;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return DefaultPort; }
    }
}
