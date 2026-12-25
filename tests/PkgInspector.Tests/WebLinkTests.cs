using PkgInspector.Models;
using PkgInspector.Services;
using Xunit;

namespace PkgInspector.Tests;

public class WebLinkTests
{
    [Theory]
    [InlineData("https://example.com/product", true)]
    [InlineData("http://example.com", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData(@"\\server\share\setup.exe", false)]
    [InlineData("docs/index.html", false)]
    [InlineData("", false)]
    public void OnlyWebAddressesBecomeLinks(string homepage, bool linked)
    {
        var info = new BuildInfo { Homepage = homepage };

        Assert.Equal(linked, info.HomepageLink is not null);
        Assert.Equal(linked, info.HasHomepageLink);
        Assert.Equal(linked, WebLink.IsWeb(new Uri(homepage, UriKind.RelativeOrAbsolute)));
        Assert.Equal(homepage, info.Homepage);
    }
}
