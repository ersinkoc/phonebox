using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PhoneBox.Agent;
using Xunit;

/// <summary>What every integration in the list has to keep, whichever it is: a new one is held to it without a test of its own.</summary>
public sealed class IntegrationsTests
{
    public static TheoryData<string> Sections => [.. Integrations.All.Select(i => i.Section)];

    private static Integration Of(string section) => Integrations.All.Single(i => i.Section == section);
    private static PropertyInfo Property(string section) =>
        typeof(AgentConfig).GetProperties().Single(p => string.Equals(p.Name, section, StringComparison.OrdinalIgnoreCase));
    private static List<PropertyInfo> Secrets(string section) => [.. Property(section).PropertyType.GetProperties()
        .Where(p => p.PropertyType == typeof(string) && new[] { "token", "key", "password", "secret" }.Any(w => p.Name.EndsWith(w, StringComparison.OrdinalIgnoreCase)))];

    private static AgentConfig WithSecrets(string section)
    {
        var config = new AgentConfig();
        Of(section).Normalize(config);
        foreach (var secret in Secrets(section)) secret.SetValue(Property(section).GetValue(config), "secret-of-" + secret.Name);
        return config;
    }

    [Fact]
    public void ASectionIsListedOnce() => Assert.Equal(Integrations.All.Count, Integrations.All.Select(i => i.Section).Distinct().Count());

    [Theory, MemberData(nameof(Sections))]
    public void AMissingSectionIsRepaired(string section)
    {
        var config = new AgentConfig();
        Property(section).SetValue(config, null);
        Of(section).Normalize(config);
        Assert.NotNull(Property(section).GetValue(config));
    }

    [Theory, MemberData(nameof(Sections))]
    public void NobodyGetsASecretBackAndASaveWithoutItKeepsIt(string section)
    {
        Assert.NotEmpty(Secrets(section)); // one without a secret does not need this: then say so here
        var stored = WithSecrets(section);
        var sent = JsonSerializer.SerializeToNode(stored, ConfigStore.WriteOpts)!.AsObject();
        SettingsSecrets.RedactFor(sent, settingsPage: true);
        Assert.DoesNotContain("secret-of-", sent[section]!.ToJsonString());
        Assert.DoesNotContain("secret-of-", JsonSerializer.Serialize(stored.ToPublic(), ConfigStore.WriteOpts)); // nor the phone

        var saved = JsonSerializer.Deserialize<AgentConfig>(sent.ToJsonString(), ConfigStore.ReadOpts)!;
        Assert.True(ConfigStore.KeepWriteOnly(saved, stored));
        foreach (var secret in Secrets(section))
            Assert.Equal("secret-of-" + secret.Name, secret.GetValue(Property(section).GetValue(saved)));
    }

    [Theory, MemberData(nameof(Sections))]
    public void ItsRoutesAreUnderItsOwnNameAndMarkedAsTheListsHaveThem(string section)
    {
        var builder = WebApplication.CreateSlimBuilder();
        Of(section).AddServices(builder.Services);
        builder.Services.AddSingleton(new ConfigStore(Path.Combine(Path.GetTempPath(), "phonebox-none.json")));
        var app = builder.Build();
        Of(section).MapRoutes(app);
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).ToList();
        Assert.NotEmpty(routes);
        Assert.All(routes.Cast<RouteEndpoint>(), r => Assert.True(new PathString(r.RoutePattern.RawText).StartsWithSegments("/api/" + section), r.RoutePattern.RawText));
        Assert.Empty(PhoneRoutes.Problems(routes));
    }
}
