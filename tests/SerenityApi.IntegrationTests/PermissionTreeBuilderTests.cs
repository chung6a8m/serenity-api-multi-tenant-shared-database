using SerenityApi.Administration;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed class PermissionTreeBuilderTests
{
    [Fact]
    public void GroupsAndLeavesHaveSeparateKeysAndOrdinalOrder()
    {
        var roots = AdministrationPermissionTreeBuilder.Build(
            ["Warehouse:Update", "Warehouse:Read", "Warehouse:Create", "Warehouse:Delete",
                "a:b:read", "A:B:Read", "A:B:Read", "A:B", "A:C:Write", "A:B:", "Marker:"],
            key => key == "A:B:" ? "Nested group" : null,
            (key, title) => new AdminPermissionInfo(key, title, "", key == "A:B:Read" ? ["Immediate:Read"] : [], true));

        Assert.Equal(["A:", "Warehouse:"], roots.Select(node => node.Key));
        var parent = roots[0];
        Assert.Equal("A", parent.Title);
        Assert.Equal(["A:B", "A:B:", "A:C:"], parent.Children.Select(node => node.Key));
        Assert.False(parent.Children[0].IsGroup);
        Assert.Empty(parent.Children[0].Children);
        var nested = parent.Children[1];
        Assert.Equal("Nested group", nested.Title);
        Assert.True(nested.IsGroup);
        Assert.False(nested.CanGrant);
        Assert.Empty(nested.Implies);
        var leaf = Assert.Single(nested.Children);
        Assert.Equal("A:B:Read", leaf.Key);
        Assert.Equal("A:B:Read", leaf.Title);
        Assert.True(leaf.CanGrant);
        Assert.Equal(["Immediate:Read"], leaf.Implies);
        Assert.Empty(leaf.Children);
        Assert.Equal(["Warehouse:Create", "Warehouse:Delete", "Warehouse:Read", "Warehouse:Update"],
            roots[1].Children.Select(node => node.Key));
    }

    [Fact]
    public void EmptyCatalogHasNoRoots()
    {
        Assert.Empty(AdministrationPermissionTreeBuilder.Build([], _ => null, (_, _) => throw new InvalidOperationException()));
    }
}
