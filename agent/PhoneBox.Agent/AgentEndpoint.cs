namespace PhoneBox.Agent;

/// <summary>A separate local port allows development checks beside an installed agent.</summary>
public sealed record AgentEndpoint(int Port = 8765)
{
    /// <summary>The local key (see <see cref="PhoneBox.Agent.LocalKey"/>), once the agent has read it.</summary>
    public string? LocalKey { get; init; }
    /// <summary>The settings page's address without the key: for logs and messages.</summary>
    public string BaseUrl => $"http://127.0.0.1:{Port}/";
    /// <summary>The address that opens the settings page: carries the key, so it is only handed to the browser.</summary>
    public string SettingsUrl => LocalKey is { } key ? $"{BaseUrl}?key={key}" : BaseUrl;
    public string MutexName => Port == 8765 ? @"Local\PhoneBox.Agent" : $@"Local\PhoneBox.Agent.{Port}";

    public static AgentEndpoint FromArgs(string[] args)
    {
        var positions = args.Select((arg, i) => (arg, i)).Where(x => x.arg == "--port").ToArray();
        if (positions.Length == 0) return new();
        var index = positions[0].i;
        if (positions.Length != 1 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out var port) || port is < 1024 or > 65535)
            throw new ArgumentException("--port requires one integer between 1024 and 65535");
        return new(port);
    }
}
