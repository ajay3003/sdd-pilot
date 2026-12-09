using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace BirkNext.Api.Tests.Architectural;

/// <summary>
/// 2026-12-09: <c>templates/{id}/{action}</c> answered 405 for every call (archive, restore, duplicate of a testplan template), because
/// <c>action</c> is a reserved route parameter in MVC. No route of the API may use a reserved name as a parameter.
/// </summary>
public sealed class ReservedRouteParameterTests
{
    private static readonly string[] Reserved = ["action", "area", "controller", "handler", "page"];

    [Fact]
    public void No_api_route_uses_a_reserved_route_parameter_name()
    {
        var parameter = new Regex(@"\{\*{0,2}(?<name>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant);
        var offenders = typeof(BirkNext.Api.Controllers.SeedsController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>().Select(r => (Where: t.Name, r.Template))
                .Concat(t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .SelectMany(m => m.GetCustomAttributes<HttpMethodAttribute>().Select(a => a.Template).Concat(m.GetCustomAttributes<RouteAttribute>().Select(r => r.Template))
                        .Where(template => template is not null).Select(template => (Where: $"{t.Name}.{m.Name}", Template: template!)))))
            .Where(r => parameter.Matches(r.Template).Any(m => Reserved.Contains(m.Groups["name"].Value, StringComparer.OrdinalIgnoreCase)))
            .Select(r => $"{r.Where}: {r.Template}")
            .ToList();

        offenders.Should().BeEmpty("a reserved name ({0}) never binds as a route value, so the endpoint answers 404/405", string.Join(", ", Reserved));
    }
}
