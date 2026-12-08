using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Workflow.Mcp.Server.Helpers;
using FunFair.Test.Common;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Credfeto.Workflow.Mcp.Server.Tests;

public sealed class LoggingConfigTests : TestBase
{
    private const string ASP_NET_CORE_CATEGORY = "Microsoft.AspNetCore.Routing.EndpointMiddleware";
    private const string APP_CATEGORY = "Credfeto.Workflow.Mcp.Server.Test";

    [Fact]
    public static void ShippedSettingsWriteAppInformationButNotAspNetCoreDebug()
    {
        CollectingSink sink = new();

        using (Logger logger = CreateLogger(configuration: ShippedSettings(), sink: sink))
        {
            logger
                .ForContext(propertyName: Constants.SourceContextPropertyName, value: ASP_NET_CORE_CATEGORY)
                .Debug("routing detail");
            logger
                .ForContext(propertyName: Constants.SourceContextPropertyName, value: ASP_NET_CORE_CATEGORY)
                .Information("request detail");
            logger
                .ForContext(propertyName: Constants.SourceContextPropertyName, value: APP_CATEGORY)
                .Debug("app detail");
            logger
                .ForContext(propertyName: Constants.SourceContextPropertyName, value: APP_CATEGORY)
                .Information("app summary");
        }

        Assert.Equal(expected: ["app summary"], actual: sink.Messages, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public static void MissingSectionUsesTheShippedDefaults()
    {
        using Logger logger = LoggingConfig.CreateConfiguration(Settings()).CreateLogger();

        Assert.True(
            condition: logger.IsEnabled(LogEventLevel.Information),
            userMessage: "Information should be enabled"
        );
        Assert.False(condition: logger.IsEnabled(LogEventLevel.Debug), userMessage: "Debug should not be enabled");
    }

    [Fact]
    public static void DefaultDebugEnablesDebug()
    {
        using Logger logger = LoggingConfig
            .CreateConfiguration(Settings(("Logging:LogLevel:Default", "Debug")))
            .CreateLogger();

        Assert.True(condition: logger.IsEnabled(LogEventLevel.Debug), userMessage: "Debug should be enabled");
        Assert.False(condition: logger.IsEnabled(LogEventLevel.Verbose), userMessage: "Verbose should not be enabled");
    }

    [Fact]
    public static void TraceEnablesVerbose()
    {
        using Logger logger = LoggingConfig
            .CreateConfiguration(Settings(("Logging:LogLevel:Default", "trace")))
            .CreateLogger();

        Assert.True(condition: logger.IsEnabled(LogEventLevel.Verbose), userMessage: "Verbose should be enabled");
    }

    [Fact]
    public static void CategoryOverrideIsApplied()
    {
        CollectingSink sink = new();

        using (
            Logger logger = CreateLogger(
                configuration: Settings(
                    ("Logging:LogLevel:Default", "Information"),
                    ("Logging:LogLevel:Microsoft.AspNetCore", "Debug")
                ),
                sink: sink
            )
        )
        {
            logger
                .ForContext(propertyName: Constants.SourceContextPropertyName, value: ASP_NET_CORE_CATEGORY)
                .Debug("routing detail");
            logger
                .ForContext(propertyName: Constants.SourceContextPropertyName, value: APP_CATEGORY)
                .Debug("app detail");
        }

        Assert.Equal(expected: ["routing detail"], actual: sink.Messages, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public static void ErrorEnablesErrorButNotWarning()
    {
        using Logger logger = LoggingConfig
            .CreateConfiguration(Settings(("Logging:LogLevel:Default", "Error")))
            .CreateLogger();

        Assert.True(condition: logger.IsEnabled(LogEventLevel.Error), userMessage: "Error should be enabled");
        Assert.False(condition: logger.IsEnabled(LogEventLevel.Warning), userMessage: "Warning should not be enabled");
    }

    [Fact]
    public static void CriticalEnablesFatalButNotError()
    {
        using Logger logger = LoggingConfig
            .CreateConfiguration(Settings(("Logging:LogLevel:Default", "Critical")))
            .CreateLogger();

        Assert.True(condition: logger.IsEnabled(LogEventLevel.Fatal), userMessage: "Fatal should be enabled");
        Assert.False(condition: logger.IsEnabled(LogEventLevel.Error), userMessage: "Error should not be enabled");
    }

    [Fact]
    public static void NoneTurnsLoggingOff()
    {
        using Logger logger = LoggingConfig
            .CreateConfiguration(Settings(("Logging:LogLevel:Default", "None")))
            .CreateLogger();

        Assert.False(condition: logger.IsEnabled(LogEventLevel.Fatal), userMessage: "Fatal should not be enabled");
    }

    [Theory]
    [InlineData("Loud")]
    [InlineData("42")]
    [InlineData("")]
    public static void UnknownLevelKeepsTheDefault(string value)
    {
        using Logger logger = LoggingConfig
            .CreateConfiguration(Settings(("Logging:LogLevel:Default", value)))
            .CreateLogger();

        Assert.True(
            condition: logger.IsEnabled(LogEventLevel.Information),
            userMessage: "Information should be enabled"
        );
        Assert.False(condition: logger.IsEnabled(LogEventLevel.Debug), userMessage: "Debug should not be enabled");
    }

    private static Logger CreateLogger(IConfiguration configuration, CollectingSink sink)
    {
        return LoggingConfig.CreateConfiguration(configuration).WriteTo.Sink(sink).CreateLogger();
    }

    private static IConfiguration ShippedSettings()
    {
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(path: "appsettings.json", optional: false, reloadOnChange: false)
            .Build();
    }

    private static IConfiguration Settings(params (string Key, string? Value)[] values)
    {
        Dictionary<string, string?> settings = values.ToDictionary(
            keySelector: entry => entry.Key,
            elementSelector: entry => entry.Value,
            comparer: StringComparer.Ordinal
        );

        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    private sealed class CollectingSink : ILogEventSink
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages => this._messages;

        public void Emit(LogEvent logEvent)
        {
            this._messages.Add(logEvent.MessageTemplate.Text);
        }
    }
}
