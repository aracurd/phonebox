using Microsoft.AspNetCore.Http;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// Who may reach the Basalt widget's one route: the phone gets the engine's status and its own numbers (over
/// Wi-Fi and USB, with its key); a browser tab's panel gets the same status. The route is exact - nothing else
/// answers under the name.
/// </summary>
public sealed class BasaltAccessTests
{
    [Fact(DisplayName = "The phone reaches the Basalt status route, exact and nothing else under the name")]
    public void PhoneRoutes()
    {
        Assert.True(Lan.AllowedOverLan(new PathString("/api/basalt")));
        // the route is exact: nothing under the name gets through, the old interface routes included
        Assert.False(Lan.AllowedOverLan(new PathString("/api/basalt/other")));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/basaltfoo")));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/basalt/ui")));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/basalt/ui/v1/models")));
    }

    [Fact(DisplayName = "A browser tab's panel gets the same status as the phone")]
    public void BrowserRoutes()
    {
        Assert.True(BrowserPanel.AllowedForBrowser(new PathString("/api/basalt"), "GET"));
        Assert.False(BrowserPanel.AllowedForBrowser(new PathString("/api/basalt/other"), "GET"));
    }
}