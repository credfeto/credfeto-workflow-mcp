using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace Credfeto.Workflow.GitHub.Tests;

internal static class GitHubServices
{
    public const string ApiBaseUrl = "https://github-proxy.example/";

    public static ServiceProvider Build(
        string? apiBaseUrl = ApiBaseUrl,
        HttpMessageHandler? primaryHandler = null,
        TimeSpan? httpClientTimeout = null,
        long? maxResponseContentBufferSize = null,
        TimeSpan? attemptTimeout = null,
        string? apiVersion = null,
        string? upstreamBasePath = null,
        string? boardToken = null,
        IReadOnlyList<string>? boardWriters = null,
        IReadOnlyList<string>? claimAllowed = null,
        IReadOnlyList<string>? approvalIgnoredLogins = null,
        string? prCreatorLogin = null
    )
    {
        List<KeyValuePair<string, string?>> settings = [new(key: "GitHub:ApiBaseUrl", value: apiBaseUrl)];

        AddValue(settings: settings, key: "GitHub:ApiVersion", value: apiVersion);
        AddValue(settings: settings, key: "GitHub:UpstreamBasePath", value: upstreamBasePath);
        AddValue(settings: settings, key: "GitHub:Board:Token", value: boardToken);

        // A list binds from indexed keys, as environment variables such as GitHub__Board__Writers__0 provide it
        AddList(settings: settings, key: "GitHub:Board:Writers", values: boardWriters ?? []);
        AddList(settings: settings, key: "GitHub:Claim:Allowed", values: claimAllowed ?? []);
        AddList(settings: settings, key: "GitHub:Approval:IgnoredLogins", values: approvalIgnoredLogins ?? []);

        // The PR creator login is a top-level key, as the PR_CREATOR_LOGIN environment variable provides it
        AddValue(settings: settings, key: "PR_CREATOR_LOGIN", value: prCreatorLogin);

        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        IServiceCollection services = new ServiceCollection().AddSingleton(configuration).AddLogging().AddGitHub();

        if (primaryHandler is not null)
        {
            _ = services
                .AddHttpClient(GitHubSetup.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => primaryHandler)
                .ConfigureHttpClient(client =>
                {
                    client.Timeout = httpClientTimeout ?? client.Timeout;
                    client.MaxResponseContentBufferSize = maxResponseContentBufferSize
                        ?? client.MaxResponseContentBufferSize;
                })
                .Services.AddHttpClient(GitHubSetup.BoardHttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => primaryHandler)
                .Services.Configure<HttpRetryStrategyOptions>(
                    name: GitHubSetup.HttpClientName,
                    configureOptions: static options => options.Delay = TimeSpan.Zero
                )
                .Configure<HttpTimeoutStrategyOptions>(name: GitHubSetup.HttpClientName, configureOptions: options =>
                    options.Timeout = attemptTimeout ?? options.Timeout
                );
        }

        return services.BuildServiceProvider();
    }

    private static void AddValue(List<KeyValuePair<string, string?>> settings, string key, string? value)
    {
        if (value is not null)
        {
            settings.Add(new(key: key, value: value));
        }
    }

    private static void AddList(List<KeyValuePair<string, string?>> settings, string key, IReadOnlyList<string> values)
    {
        for (int index = 0; index < values.Count; ++index)
        {
            settings.Add(new(key: key + ":" + index.ToString(CultureInfo.InvariantCulture), value: values[index]));
        }
    }
}
