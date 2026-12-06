namespace SerenityApi.Administration;

internal static class AdministrationPermissionTreeBuilder
{
    internal static AdminPermissionTreeNode[] Build(IEnumerable<string> keys, Func<string, string?> findTitle,
        Func<string, string, AdminPermissionInfo> describeLeaf)
    {
        var roots = new List<AdminPermissionTreeNode>();
        var groups = new Dictionary<string, List<AdminPermissionTreeNode>>(StringComparer.OrdinalIgnoreCase);

        // Serenity treats permission keys case-insensitively. Sort first to pick a stable spelling
        // if the source supplies variants, and keep the chosen catalog key on the leaf.
        foreach (var key in keys.Order(StringComparer.Ordinal).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (key.Length == 0 || key.EndsWith(':'))
                continue;

            var siblings = roots;
            var segmentStart = 0;
            for (var colon = key.IndexOf(':'); colon >= 0; colon = key.IndexOf(':', segmentStart))
            {
                var groupKey = key[..(colon + 1)];
                if (!groups.TryGetValue(groupKey, out var children))
                {
                    children = [];
                    groups.Add(groupKey, children);
                    siblings.Add(new(groupKey, findTitle(groupKey) ?? key[segmentStart..colon],
                        IsGroup: true, CanGrant: false, Implies: [], Children: []));
                }
                siblings = children;
                segmentStart = colon + 1;
            }

            var leaf = describeLeaf(key, findTitle(key) ?? key);
            siblings.Add(new(key, leaf.Title, IsGroup: false, leaf.CanGrant, leaf.Implies, Children: []));
        }

        return Materialize(roots);

        AdminPermissionTreeNode[] Materialize(List<AdminPermissionTreeNode> nodes) =>
            nodes.OrderBy(node => node.Key, StringComparer.Ordinal)
                .Select(node => node.IsGroup ? node with { Children = Materialize(groups[node.Key]) } : node)
                .ToArray();
    }
}
