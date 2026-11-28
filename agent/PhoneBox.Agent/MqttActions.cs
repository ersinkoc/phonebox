namespace PhoneBox.Agent;

/// <summary>What became of a publish on the live connection. The topic and the payload are never part of it.</summary>
public enum MqttPublishResult { Sent, NotConnected, Refused }

/// <summary>
/// MQTT publish actions sent from the phone (#732): <c>POST /api/mqtt/action/{id}</c>, with <c>?value=</c> for a slider. The
/// phone sends an id and nothing else of the message: the topic, the payloads, the QoS and the retain flag are set on the
/// computer. An action runs only when an MQTT widget on an enabled page lists it and has its control option on (off by
/// default), the way <see cref="HomeAssistant"/> checks a toggle.
/// </summary>
public static class MqttActions
{
    /// <summary>The action ids an MQTT widget lists in its "actions" option (separated by commas).</summary>
    internal static IEnumerable<string> Listed(WidgetConfig w) =>
        (w.Str("actions") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal);

    private static bool Controls(WidgetConfig w) => w.Type == "mqtt" && w.Bool("control") == true;

    /// <summary>Whether a widget that may control MQTT, on an enabled page, lists this action.</summary>
    internal static bool Allowed(AgentConfig cfg, string id) =>
        cfg.Widgets(enabledPagesOnly: true).Any(w => Controls(w) && Listed(w).Contains(id, StringComparer.Ordinal));

    /// <summary>
    /// What the phone needs to draw the actions of the widgets it shows: only the actions such a widget lists with its
    /// control option on, and of each only the id, the name, the kind, whether to ask first, the key of its state and a
    /// slider's range. Never the topic, the payloads, the QoS or the retain flag. Null when there are none.
    /// </summary>
    internal static object? ForPhone(MqttConfig mqtt, IEnumerable<WidgetConfig> widgets)
    {
        var wanted = widgets.Where(Controls).SelectMany(Listed).ToHashSet(StringComparer.Ordinal);
        var shown = mqtt.Actions.Where(a => wanted.Contains(a.Id!)).Select(a => new
        {
            a.Id, a.Name, a.Kind, a.AskFirst, a.StateKey,
            Range = a.Range is { } r ? new { r.Min, r.Max, r.Step } : null,
        }).ToList();
        return shown.Count > 0 ? shown : null;
    }

    /// <summary>
    /// The message an action publishes. A button sends its payload; a toggle sends "off" when its state is on and "on"
    /// otherwise; a slider sends its payload with the checked number in place of {value}.
    /// </summary>
    /// <returns>The payload, or the status and why the action is refused (in the agent's own words: no configured text).</returns>
    internal static (string? Payload, int Status, string? Error) PayloadFor(MqttAction a, string? value, PushStore? push)
    {
        if (a.Kind == MqttAction.Slider)
        {
            if (value is null) return (null, StatusCodes.Status400BadRequest, "This action needs a value.");
            if (ShortcutValues.Clamp(a.Range!, value, out var number) is { } refusal) return (null, StatusCodes.Status400BadRequest, refusal);
            return (a.Payload!.Replace(ShortcutValues.Placeholder, number, StringComparison.Ordinal), StatusCodes.Status200OK, null);
        }
        if (value is not null) return (null, StatusCodes.Status400BadRequest, "This action takes no value.");
        if (a.Kind == MqttAction.Toggle)
        {
            // a state that is not there is not "off": guessing could send "on" to a lock that is open already, or open it
            if (push?.Get(a.StateKey!) is null) return (null, StatusCodes.Status409Conflict, "The state of this toggle is not known yet.");
            return (Shortcuts.PushIsOn(push, a.StateKey!) ? a.PayloadOff : a.Payload, StatusCodes.Status200OK, null);
        }
        return (a.Payload, StatusCodes.Status200OK, null);
    }

    /// <summary>The whole check and the publish: allowed, the action, its payload, the rate, then the broker.</summary>
    /// <returns>An HTTP status, and for any status but 200 why (never a topic or a payload).</returns>
    public static async Task<(int Status, string? Error)> RunAsync(AgentConfig cfg, string id, string? value, PushStore? push,
        Func<MqttAction, string, CancellationToken, Task<MqttPublishResult>> publish, ValueRateGate gate, CancellationToken ct)
    {
        if (!Allowed(cfg, id) || cfg.Mqtt.Actions.FirstOrDefault(a => a.Id == id) is not { } action)
            return (StatusCodes.Status403Forbidden, "This action is not on an MQTT widget that may control it.");
        var (payload, status, error) = PayloadFor(action, value, push);
        if (error is not null) return (status, error);
        // the same limit as a shortcut's values, under a name of its own so an action and a shortcut never share one
        if (!gate.TryTake("mqtt:" + id))
            return (StatusCodes.Status429TooManyRequests, $"At most {ValueRateGate.PerSecond} messages a second for one action.");
        return await publish(action, payload!, ct) switch
        {
            MqttPublishResult.Sent => (StatusCodes.Status200OK, null),
            MqttPublishResult.NotConnected => (StatusCodes.Status409Conflict, "MQTT is not connected."),
            _ => (StatusCodes.Status502BadGateway, "The broker did not take the message."),
        };
    }
}
