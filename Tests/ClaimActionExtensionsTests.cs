using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth.Claims;
using Zolab.AspNetCore.Authentication.OAuth.Extensions;
using Zolab.AspNetCore.Authentication.OAuth.Helpers;

namespace Zolab.AspNetCore.Authentication.OAuth.Tests;

public class ClaimActionExtensionsTests
{
    private static ClaimsIdentity Run(string json)
    {
        var actions = new ClaimActionCollection();
        actions.MapJsonThirdKey("claim", "first", "second", "third");
        var identity = new ClaimsIdentity();
        using var document = JsonDocument.Parse(json);
        foreach (var action in actions)
        {
            action.Run(document.RootElement, identity, "issuer");
        }
        return identity;
    }

    [Fact]
    public void MapJsonThirdKey_reads_the_keys_in_the_order_given() =>
        Assert.Equal("value", Run("""{"first":{"second":{"third":"value"}}}""").FindFirst("claim")?.Value);

    [Theory]
    [InlineData("""{"first":{"second":{"third":42}}}""", "42")]
    [InlineData("""{"first":{"second":{"third":true}}}""", "True")]
    public void Scalar_values_are_mapped_as_text(string json, string expected) =>
        Assert.Equal(expected, Run(json).FindFirst("claim")?.Value);

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"first":null}""")]
    [InlineData("""{"first":"text"}""")]
    [InlineData("""{"first":{"second":null}}""")]
    [InlineData("""{"first":{"second":[1]}}""")]
    [InlineData("""{"first":{"second":{"third":null}}}""")]
    [InlineData("""{"first":{"second":{"third":""}}}""")]
    [InlineData("""{"first":{"second":{"third":{"x":1}}}}""")]
    public void Unexpected_shapes_add_no_claim_and_do_not_throw(string json) =>
        Assert.Empty(Run(json).Claims);

    [Fact]
    public void AddQueryString_moves_a_value_from_items_or_parameters_into_the_query()
    {
        var properties = new AuthenticationProperties();
        properties.Items["a"] = "from-items";
        properties.SetParameter("b", "from-parameter");
        var query = new Dictionary<string, string>();

        QueryStringHelper.AddQueryString(query, properties, "a");
        QueryStringHelper.AddQueryString(query, properties, "b");
        QueryStringHelper.AddQueryString(query, properties, "c", "default");
        QueryStringHelper.AddQueryString(query, properties, "d");

        Assert.Equal("from-items", query["a"]);
        Assert.Equal("from-parameter", query["b"]);
        Assert.Equal("default", query["c"]);
        Assert.False(query.ContainsKey("d"));
        Assert.False(properties.Items.ContainsKey("a"));
    }
}
