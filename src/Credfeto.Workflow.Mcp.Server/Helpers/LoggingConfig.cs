using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;

namespace Credfeto.Workflow.Mcp.Server.Helpers;

public static class LoggingConfig
{
    private const string LOG_LEVEL_SECTION = "Logging:LogLevel";
    private const string DEFAULT_CATEGORY = "Default";

    public static LoggerConfiguration CreateConfiguration(IConfiguration configuration)
    {
        // Serilog decides what is written, so the Logging:LogLevel levels are applied to it here; the defaults match
        // the shipped appsettings.json for when the section is missing.
        LoggerConfiguration loggerConfiguration = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override(source: "Microsoft.AspNetCore", minimumLevel: LogEventLevel.Warning)
            .MinimumLevel.Override(source: "System.Net.Http.HttpClient", minimumLevel: LogEventLevel.Warning);

        foreach (IConfigurationSection section in configuration.GetSection(LOG_LEVEL_SECTION).GetChildren())
        {
            if (!TryGetLevel(value: section.Value, out LogEventLevel level))
            {
                continue;
            }

            loggerConfiguration = StringComparer.OrdinalIgnoreCase.Equals(x: section.Key, y: DEFAULT_CATEGORY)
                ? loggerConfiguration.MinimumLevel.Is(level)
                : loggerConfiguration.MinimumLevel.Override(source: section.Key, minimumLevel: level);
        }

        return loggerConfiguration
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithProcessId()
            .Enrich.WithThreadId()
            .WriteTo.Console();
    }

    private static bool TryGetLevel(string? value, out LogEventLevel level)
    {
        if (Enum.TryParse(value: value, ignoreCase: true, out LogLevel logLevel))
        {
            return TryConvert(logLevel: logLevel, out level);
        }

        level = LogEventLevel.Information;

        return false;
    }

    private static bool TryConvert(LogLevel logLevel, out LogEventLevel level)
    {
        level = logLevel switch
        {
            LogLevel.Trace => LogEventLevel.Verbose,
            LogLevel.Debug => LogEventLevel.Debug,
            LogLevel.Information => LogEventLevel.Information,
            LogLevel.Warning => LogEventLevel.Warning,
            LogLevel.Error => LogEventLevel.Error,
            LogLevel.Critical => LogEventLevel.Fatal,
            LogLevel.None => LevelAlias.Off,
            _ => LogEventLevel.Information,
        };

        return Enum.IsDefined(logLevel);
    }
}
