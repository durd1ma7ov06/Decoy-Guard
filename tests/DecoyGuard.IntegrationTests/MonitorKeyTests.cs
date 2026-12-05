using DecoyGuard.Api.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DecoyGuard.IntegrationTests;

public sealed class MonitorKeyTests
{
    [Fact]
    public void EmptyApiKey_UsesEnvironmentConfigurationKey()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitor:ApiKey"] = "",
                ["DECOYGUARD_MONITOR_KEY"] = "monitor-secret"
            })
            .Build();
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Monitor-Key"] = "monitor-secret";

        Assert.True(SessionContextHelper.HasValidMonitorKey(context, configuration));

        context.Request.Headers["X-Monitor-Key"] = "wrong-secret";
        Assert.False(SessionContextHelper.HasValidMonitorKey(context, configuration));
    }

    [Fact]
    public void ExplicitApiKey_TakesPrecedenceOverEnvironmentConfigurationKey()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitor:ApiKey"] = "explicit-secret",
                ["DECOYGUARD_MONITOR_KEY"] = "fallback-secret"
            })
            .Build();
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Monitor-Key"] = "fallback-secret";

        Assert.False(SessionContextHelper.HasValidMonitorKey(context, configuration));

        context.Request.Headers["X-Monitor-Key"] = "explicit-secret";
        Assert.True(SessionContextHelper.HasValidMonitorKey(context, configuration));
    }
}
