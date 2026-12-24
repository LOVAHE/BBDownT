using System;
using BBDownT.Core;
using BBDownT.Core.Util;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace BBDownT.Server;

internal static class ServerLogging
{
    internal static void Configure(WebApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new FrameworkLoggerProvider());
    }

    private sealed class FrameworkLoggerProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName)
            => new FrameworkLogger(categoryName == "Microsoft.Hosting.Lifetime" ? LogLevel.Information : LogLevel.Warning);

        public void Dispose()
        {
        }
    }

    private sealed class FrameworkLogger(LogLevel minimum) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var text = formatter(state, exception);
            if (exception is not null)
                text += Program.ServerDebug ? Environment.NewLine + exception : " - " + ErrorText.Describe(exception);
            if (logLevel >= LogLevel.Error) Logger.LogError(text);
            else if (logLevel == LogLevel.Warning) Logger.LogWarn(text);
            else Logger.Log(text);
        }
    }
}
