using SerenityApi.Sdk;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SerenityApi.SdkTests;

public sealed class PermissionTreeTests
{
    [Fact]
    public async Task PermissionTreeRoundTripsThreeTypedLevels()
    {
        using var transport = new ApiTransport(new HttpClient(new PermissionTreeHandler())
        {
            BaseAddress = new Uri("https://api.example.test")
        }, _ => ValueTask.FromResult("synthetic"));
        var api = new ApiClient(transport);
        var tree = await api.AdminPermissionTreeAsync(new(), TestContext.Current.CancellationToken);
        var parent = Assert.Single(tree.Roots);
        Assert.True(parent.IsGroup);
        var nested = Assert.Single(parent.Children);
        Assert.Equal("A:B:", nested.Key);
        Assert.False(nested.CanGrant);
        var leaf = Assert.Single(nested.Children);
        Assert.Equal("A:B:Read", leaf.Key);
        Assert.True(leaf.CanGrant);
        Assert.Equal(["A:B:View"], leaf.Implies);
        Assert.Empty(leaf.Children);
    }

    private sealed class PermissionTreeHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/api/v1/Administration/Permission/Tree", request.RequestUri!.AbsolutePath);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("{}", await request.Content!.ReadAsStringAsync(cancellationToken));
            var leaf = new AdminPermissionTreeNode
            {
                Key = "A:B:Read", Title = "Read", IsGroup = false, CanGrant = true, Implies = ["A:B:View"], Children = []
            };
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new AdminPermissionTreeResponse { Roots = [Group("A:", Group("A:B:", leaf))] },
                    options: JsonSerializerOptions.Default)
            };
        }

        private static AdminPermissionTreeNode Group(string key, AdminPermissionTreeNode child) => new()
        {
            Key = key, Title = key, IsGroup = true, CanGrant = false, Implies = [], Children = [child]
        };
    }
}
