using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace TheDiscDb.UnitTests.Components;

// An unconstrained leading route parameter is merged into every literal static-asset path
// by the routing DFA, which previously grew the matcher to over a million states.
public class RootParameterRouteTests
{
    private static readonly string[] StaticAssetPrefixes = ["_framework", "_content", "js", "favicon.ico"];

    [Test]
    public async Task RootParameterRoutes_ExcludeStaticAssetPrefixes()
    {
        var resolver = CreateConstraintResolver();
        var rootParameterRoutes = GetPageRoutes()
            .Select(template => RoutePatternFactory.Parse(template))
            .Where(pattern => pattern.PathSegments.Count > 0 && pattern.PathSegments[0].IsSimple && pattern.PathSegments[0].Parts[0].IsParameter)
            .ToList();

        await Assert.That(rootParameterRoutes).IsNotEmpty();

        foreach (var pattern in rootParameterRoutes)
        {
            var parameter = (RoutePatternParameterPart)pattern.PathSegments[0].Parts[0];
            var literalPolicies = parameter.ParameterPolicies
                .Select(policy => resolver.ResolveConstraint(policy.Content!))
                .OfType<IParameterLiteralNodeMatchingPolicy>()
                .ToList();

            await Assert.That(literalPolicies).IsNotEmpty().Because(pattern.RawText!);
            foreach (var prefix in StaticAssetPrefixes)
            {
                await Assert.That(literalPolicies.Any(policy => !policy.MatchesLiteral(parameter.Name, prefix)))
                    .IsTrue()
                    .Because($"{pattern.RawText} must not match '{prefix}'");
            }
        }
    }

    [Test]
    [Arguments("movie")]
    [Arguments("series")]
    [Arguments("boxset")]
    [Arguments("Movie")]
    public async Task MediaItemRoute_AcceptsKnownTypes(string type)
    {
        var pattern = RoutePatternFactory.Parse(GetPageRoutes().Single(template => template.EndsWith("}/{slug}", StringComparison.Ordinal) && template.StartsWith("/{type", StringComparison.Ordinal)));
        var parameter = pattern.GetParameter("type")!;
        var resolver = CreateConstraintResolver();

        foreach (var policy in parameter.ParameterPolicies)
        {
            var constraint = resolver.ResolveConstraint(policy.Content!)!;
            await Assert.That(constraint.Match(null, null, "type", new RouteValueDictionary { ["type"] = type }, RouteDirection.IncomingRequest)).IsTrue();
        }
    }

    private static IEnumerable<string> GetPageRoutes() =>
        new[] { typeof(TheDiscDb.Components.App).Assembly, typeof(TheDiscDb.Client._Imports).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>())
            .Select(attribute => attribute.Template);

    private static IInlineConstraintResolver CreateConstraintResolver()
    {
        var services = new ServiceCollection().AddRouting().BuildServiceProvider();
        return services.GetRequiredService<IInlineConstraintResolver>();
    }
}
