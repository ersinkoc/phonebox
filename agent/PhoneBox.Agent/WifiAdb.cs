using System.Diagnostics;
using System.Net;

namespace PhoneBox.Agent;

internal static class WifiAdb
{
    internal sealed record Request(string? Address, string? Code = null);

    internal static async Task<IResult> RunAsync(ConfigStore config, Request request, bool pair, CancellationToken ct)
    {
        if (!TryEndpoint(request.Address, out var address))
            return Results.BadRequest(new { error = "Enter the IP address and port shown on the phone." });
        if (pair && (request.Code is not { Length: 6 } code || !code.All(char.IsAsciiDigit)))
            return Results.BadRequest(new { error = "Enter the six-digit pairing code shown on the phone." });
        if (AdbReverse.SessionEnding || AdbReverse.FindAdb(config.Get().AdbPath) is not { } exe)
            return Results.BadRequest(new { error = "ADB is unavailable. Check the path to Android Platform Tools." });

        var start = new ProcessStartInfo(exe);
        start.ArgumentList.Add(pair ? "pair" : "connect");
        start.ArgumentList.Add(address);
        try
        {
            // Keep the short-lived pairing code out of process arguments, logs and configuration.
            var result = await ToolProcess.RunAsync(start, TimeSpan.FromSeconds(25), ct, pair ? request.Code + "\n" : null);
            // With redirected stdin, adb prints the pairing prompt and its result on the same line.
            var successful = result.Output.Split('\n', StringSplitOptions.TrimEntries).Any(line => pair
                ? line.Contains("Successfully paired to ", StringComparison.Ordinal)
                : line.StartsWith("connected to ", StringComparison.Ordinal) || line.StartsWith("already connected to ", StringComparison.Ordinal));
            if (result.ExitCode == 0 && successful) return Results.Ok();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The user sees the same retry guidance for a missing tool, a timeout or an ADB refusal.
        }
        return Results.BadRequest(new { error = pair
            ? "ADB pairing failed. Open a new pairing code on the phone and check the pairing port."
            : "ADB connection failed. Check the address and port on the main Wireless debugging screen." });
    }

    internal static bool TryEndpoint(string? value, out string address)
    {
        address = "";
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 100 || !text.Contains(':') ||
            !IPEndPoint.TryParse(text, out var endpoint) || endpoint.Port == 0 ||
            (endpoint.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && text[0] != '['))
            return false;
        address = endpoint.ToString();
        return true;
    }
}
