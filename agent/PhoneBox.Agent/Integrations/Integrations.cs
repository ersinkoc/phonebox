using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// One service the agent connects to, described in one place: its folder holds its settings, its reader and its routes, and
/// this says where they come in.
/// </summary>
/// <param name="Section">Its section of the settings file.</param>
/// <param name="Normalize">Repairs its section after a load or a save: missing, blank or bad values.</param>
/// <param name="KeepSecrets">Puts back a write-only secret that a save left out; true when it did.</param>
/// <param name="Redact">Takes its secrets out of the settings before anyone gets them, the settings page included.</param>
/// <param name="AddServices">Registers its reader.</param>
/// <param name="MapRoutes">Its <c>/api</c> routes. One for the phone is marked with <see cref="PhoneRoutes.ForPhone"/>.</param>
internal sealed record Integration(string Section, Action<AgentConfig> Normalize, Func<AgentConfig?, AgentConfig, bool> KeepSecrets,
    Action<JsonObject> Redact, Action<IServiceCollection> AddServices, Action<IEndpointRouteBuilder> MapRoutes);

/// <summary>
/// The integrations that describe themselves. A new one is its folder, a line here, its property in <see cref="AgentConfig"/>
/// and, for the phone, its paths in <see cref="Lan.AllowedOverLan"/>. The older ones are still wired up by hand in Config.cs,
/// SettingsSecrets.cs and Program.cs.
/// </summary>
internal static class Integrations
{
    internal static readonly IReadOnlyList<Integration> All = [JiraIntegration.Entry, LinearIntegration.Entry, TodoistIntegration.Entry];
}
