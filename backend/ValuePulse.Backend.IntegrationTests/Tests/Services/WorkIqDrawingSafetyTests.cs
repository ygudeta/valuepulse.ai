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

    [Theory]
    [InlineData("<style>@font-face{font-family:x;src:url(data:font/woff2;base64,AAAA)}</style>")]
    [InlineData("<rect mask=\"url(#m)\" style=\"fill:url('#g')\"/>")]
    public void Svg_using_only_what_is_inside_it_is_kept(string inner) =>
        FluentActions.Invoking(() => WorkIqDrawingFile.CheckSvg(Svg(inner))).Should().NotThrow();
}
