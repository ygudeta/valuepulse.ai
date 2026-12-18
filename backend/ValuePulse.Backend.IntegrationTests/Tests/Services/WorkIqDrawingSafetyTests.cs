using FluentAssertions;
using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class WorkIqDrawingSafetyTests
{
    private static string Svg(string inner) => $"<svg xmlns=\"http://www.w3.org/2000/svg\">{inner}</svg>";

    [Theory]
    [InlineData("<style>@import 'https://outside.example/x.css';</style>")]
    [InlineData("<style>rect{fill:url(https://outside.example/x.svg#a)}</style>")]
    [InlineData("<rect style=\"background:url('//outside.example/p.png')\"/>")]
    [InlineData("<rect fill=\"url( https://outside.example/p.png )\"/>")]
    public void Svg_that_would_fetch_from_another_host_is_refused(string inner) =>
        FluentActions.Invoking(() => WorkIqDrawingFile.CheckSvg(Svg(inner))).Should().Throw<WorkIqException>();

    /// <summary>CSS escapes and string-address functions hide an outside address from a url() pattern: refused everywhere.</summary>
    [Theory]
    [InlineData("<rect style=\"fill:url(https\\://attacker.example/x)\"/>")]
    [InlineData("<rect style=\"fill:u\\72l(https://attacker.example/x)\"/>")]
    [InlineData("<rect fill=\"u\\72l(https://attacker.example/x)\"/>")]
    [InlineData("<rect filter=\"url(\\68ttps://attacker.example/f)\"/>")]
    [InlineData("<style>rect{fill:url(https\\://attacker.example/x)}</style>")]
    [InlineData("<style>rect{background:u\\rl(https://attacker.example/x)}</style>")]
    [InlineData("<style><![CDATA[@\\69mport 'https://attacker.example/x.css';]]></style>")]
    [InlineData("<rect style=\"background:image-set('https://attacker.example/x.png' 1x)\"/>")]
    [InlineData("<rect style=\"background:-webkit-image-set('https://attacker.example/x.png' 1x)\"/>")]
    [InlineData("<style>rect{background:image('https://attacker.example/x.png')}</style>")]
    [InlineData("<style>rect{background:cross-fade('https://attacker.example/a.png', '#b', 50%)}</style>")]
    [InlineData("<rect style=\"@import 'https://attacker.example/x.css'\"/>")]
    [InlineData("<rect style=\"fill:url&#40;https://attacker.example/x)\"/>")]
    [InlineData("<rect style=\"fill:&#92;75rl(https://attacker.example/x)\"/>")]
    [InlineData("<animateMotion><mpath href=\"#p\"/></animateMotion>")]
    [InlineData("<animateTransform attributeName=\"transform\"/>")]
    [InlineData("<discard begin=\"0s\"/>")]
    [InlineData("<handler type=\"application/ecmascript\">alert(1)</handler>")]
    [InlineData("<link xmlns=\"http://www.w3.org/1999/xhtml\" rel=\"stylesheet\" href=\"https://attacker.example/x.css\"/>")]
    public void Svg_css_that_hides_an_outside_address_is_refused(string inner) =>
        FluentActions.Invoking(() => WorkIqDrawingFile.CheckSvg(Svg(inner))).Should().Throw<WorkIqException>().Where(e => e.Status == 400);

    [Theory]
    [InlineData("<style>@font-face{font-family:x;src:url(data:font/woff2;base64,AAAA)}</style>")]
    [InlineData("<rect mask=\"url(#m)\" style=\"fill:url('#g')\"/>")]
    [InlineData("<defs><linearGradient id=\"g\"/></defs><rect fill=\"url(#g)\" stroke=\"#1e1e1e\" style=\"font-family:Virgil, Segoe UI Emoji\"/>")]
    [InlineData("<image href=\"data:image/png;base64,AAAA\"/><text x=\"1\">CEO \\ Office</text>")]
    public void Svg_using_only_what_is_inside_it_is_kept(string inner) =>
        FluentActions.Invoking(() => WorkIqDrawingFile.CheckSvg(Svg(inner))).Should().NotThrow();
}
