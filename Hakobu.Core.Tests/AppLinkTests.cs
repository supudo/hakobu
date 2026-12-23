namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class AppLinkTests {
    [Theory]
    [InlineData("hakobu://home", LinkTarget.Home, null, 0)]
    [InlineData("hakobu://continue", LinkTarget.Continue, null, 0)]
    [InlineData("hakobu://packs", LinkTarget.Packs, null, 0)]
    [InlineData("hakobu://store", LinkTarget.Store, null, 0)]
    [InlineData("hakobu://achievements", LinkTarget.Achievements, null, 0)]
    [InlineData("hakobu://achievements/", LinkTarget.Achievements, null, 0)]
    [InlineData("hakobu://daily", LinkTarget.Daily, null, 0)]
    [InlineData("hakobu://Daily/", LinkTarget.Daily, null, 0)]
    [InlineData("hakobu://daily?from=widget", LinkTarget.Daily, null, 0)]
    [InlineData("hakobu://surprise", LinkTarget.Surprise, null, 0)]
    [InlineData("https://hakobu.supudo.net/app/?open=surprise", LinkTarget.Surprise, null, 0)]
    [InlineData("hakobu://store?from=widget", LinkTarget.Store, null, 0)]
    [InlineData("hakobu://level/hajime/12?from=widget", LinkTarget.Level, "hajime", 12)]
    [InlineData("hakobu://play?pack=hajime&level=12&from=widget", LinkTarget.Level, "hajime", 12)]
    [InlineData("hakobu://play?pack=niwa", LinkTarget.Pack, "niwa", 0)]
    [InlineData("https://hakobu.supudo.net/app/?open=daily&from=widget", LinkTarget.Daily, null, 0)]
    [InlineData("https://hakobu.supudo.net/app/?from=widget", LinkTarget.Home, null, 0)]
    [InlineData("HAKOBU://Continue", LinkTarget.Continue, null, 0)]
    [InlineData("hakobu://pack/niwa", LinkTarget.Pack, "niwa", 0)]
    [InlineData("hakobu://pack/Niwa/", LinkTarget.Pack, "niwa", 0)]
    [InlineData("hakobu://level/hajime/1", LinkTarget.Level, "hajime", 1)]
    [InlineData("hakobu://level/niwa/40", LinkTarget.Level, "niwa", 40)]
    [InlineData("hakobu://app/?open=continue", LinkTarget.Continue, null, 0)]
    [InlineData("https://hakobu.supudo.net/app/?open=store", LinkTarget.Store, null, 0)]
    [InlineData("https://hakobu.supudo.net/app?open=pack/niwa", LinkTarget.Pack, "niwa", 0)]
    [InlineData("https://hakobu.supudo.net/app/?open=level%2Fniwa%2F3", LinkTarget.Level, "niwa", 3)]
    [InlineData("https://hakobu.supudo.net/app/?pack=yuki", LinkTarget.Pack, "yuki", 0)]
    [InlineData("https://hakobu.supudo.net/app/?pack=yuki&level=7", LinkTarget.Level, "yuki", 7)]
    [InlineData("https://hakobu.supudo.net/app/?open=home&pack=yuki", LinkTarget.Pack, "yuki", 0)]
    [InlineData("https://hakobu.supudo.net/app/", LinkTarget.Home, null, 0)]
    public void Parses_every_link(string url, LinkTarget target, string? pack, int number) {
        var link = AppLink.ParseUrl(url);
        Assert.NotNull(link);
        Assert.Equal(target, link.Target);
        Assert.Equal(pack, link.Pack);
        Assert.Equal(number, link.Number);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a link")]
    [InlineData("hakobu://")]
    [InlineData("hakobu://nowhere")]
    [InlineData("hakobu://play")]
    [InlineData("hakobu://play?open=store")]
    [InlineData("hakobu://home/extra")]
    [InlineData("hakobu://pack")]
    [InlineData("hakobu://pack/")]
    [InlineData("hakobu://pack/a/b")]
    [InlineData("hakobu://pack/bad%20id")]
    [InlineData("hakobu://level/niwa")]
    [InlineData("hakobu://level/niwa/0")]
    [InlineData("hakobu://level/niwa/-3")]
    [InlineData("hakobu://level/niwa/+3")]
    [InlineData("hakobu://level/niwa/three")]
    [InlineData("hakobu://level/niwa/3.5")]
    [InlineData("hakobu://level/niwa/10000")]
    [InlineData("hakobu://level/niwa/99999999999")]
    [InlineData("hakobu://level/niwa/3/4")]
    [InlineData("hakobu://level//3")]
    [InlineData("hakobu://app/?open=nowhere")]
    [InlineData("other://continue")]
    [InlineData("https://hakobu.supudo.net/levels/?open=store")]
    [InlineData("https://hakobu.supudo.net/application/?open=store")]
    [InlineData("https://example.com/app/?open=store")]
    [InlineData("http://hakobu.supudo.net/app/?open=store")]
    [InlineData("https://hakobu.supudo.net/app/?pack=yuki&level=0")]
    [InlineData("https://hakobu.supudo.net/app/?pack=&level=2")]
    [InlineData("https://hakobu.supudo.net/app/?open=")]
    [InlineData("https://hakobu.supudo.net/app/?ref=mail")]
    public void Refuses_bad_links(string? url) => Assert.Null(AppLink.ParseUrl(url));

    [Theory]
    [InlineData("continue", LinkTarget.Continue)]
    [InlineData("packs", LinkTarget.Packs)]
    [InlineData("daily", LinkTarget.Daily)]
    [InlineData("surprise", LinkTarget.Surprise)]
    [InlineData("stats", LinkTarget.Stats)]
    [InlineData("level/hajime/12", LinkTarget.Level)]
    [InlineData(" pack/kura ", LinkTarget.Pack)]
    public void Parses_actions(string action, LinkTarget target) => Assert.Equal(target, AppLink.ParseAction(action)?.Target);

    [Theory]
    [InlineData("hakobu://home")]
    [InlineData("hakobu://continue")]
    [InlineData("hakobu://achievements")]
    [InlineData("hakobu://daily")]
    [InlineData("hakobu://surprise")]
    [InlineData("hakobu://stats")]
    [InlineData("hakobu://pack/niwa")]
    [InlineData("hakobu://level/niwa/3")]
    public void Url_and_action_round_trip(string url) {
        var link = AppLink.ParseUrl(url)!;
        Assert.Equal(url, link.Url);
        Assert.Equal(link, AppLink.ParseAction(link.Action));
    }
}
