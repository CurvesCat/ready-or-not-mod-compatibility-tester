namespace RoNCT.Core.Plan;

/// <summary>A "mod X references an asset provided by mod Y" edge between scanned mods.</summary>
/// <param name="FromMod">The dependent mod's file name.</param>
/// <param name="ToMod">The providing mod's file name.</param>
public sealed record DependencyEdge(string FromMod, string ToMod);

/// <summary>
/// Optional per-mod overrides from user-defined rules: force a requirement
/// (keeps two mods in one group) or force co-grouping.
/// </summary>
public sealed class PlannerModRule
{
    public List<string> Requires { get; } = new();
    public List<string> GroupWith { get; } = new();
}

/// <summary>
/// User-authored grouping rules. The engine merges these into the
/// auto-derived dependency graph; no UI produces them yet.
/// </summary>
public sealed class PlannerRules
{
    public Dictionary<string, PlannerModRule> Mods { get; } = new(
        StringComparer.OrdinalIgnoreCase);
    public List<List<string>> Groups { get; } = new();
}

/// <summary>
/// One atomic test deployment: these mods go into the game folder together.
/// </summary>
/// <param name="GroupId">Stable short id (g1, g2, ...), also the session subfolder name.</param>
/// <param name="Mods">Mod file names in this group; a shared dependency may appear in several groups.</param>
/// <param name="Reason">Why these mods travel together: isolated, dependency, user_group, conflict, strong_dependency.</param>
/// <param name="Evidence">Human-readable lines backing the reason (dependency edges, conflict partners).</param>
public sealed class DeployGroup
{
    public DeployGroup(string groupId, IReadOnlyList<string> mods, string reason, List<string> evidence)
    {
        GroupId = groupId;
        Mods = mods;
        Reason = reason;
        Evidence = evidence;
    }

    public string GroupId { get; }
    public IReadOnlyList<string> Mods { get; }
    public string Reason { get; }
    public List<string> Evidence { get; }
}

/// <summary>The grouping decision: what to deploy per test run, and why.</summary>
public sealed class DeployPlan
{
    public DeployPlan(
        IReadOnlyList<DeployGroup> groups,
        IReadOnlyList<IReadOnlyList<string>> conflictPairs,
        IReadOnlyList<string> warnings)
    {
        Groups = groups;
        ConflictPairs = conflictPairs;
        Warnings = warnings;
    }

    public IReadOnlyList<DeployGroup> Groups { get; }
    /// <summary>Conflict pairs among scanned mods; already reflected in the group split.</summary>
    public IReadOnlyList<IReadOnlyList<string>> ConflictPairs { get; }
    /// <summary>Notable decisions a human should see (conflicts forcing splits, dropped dependencies).</summary>
    public IReadOnlyList<string> Warnings { get; }
}

/// <summary>
/// Turns scan results into deployable test groups.
///
/// <para>Two rules drive the partition, and they can conflict:
/// dependencies want mods tested <em>together</em> (a mod without its
/// provider fails spuriously), while content conflicts want them
/// <em>apart</em> (a crash cannot be attributed to either). Connected
/// components follow dependencies first; within a component, conflicts then
/// split it into groups where no two conflicting mods coexist. Shared
/// dependencies are replicated into every split group so each test stays
/// self-contained — one mod may legitimately appear in several groups.</para>
///
/// <para>All matching is by pak file name and case-insensitive, mirroring
/// how the game mounts paks; two different files with the same name are a
/// user error the runner rejects before launching.</para>
/// </summary>
public static class DeploymentPlanner
{
    /// <summary>
    /// Builds the plan. Pass empty collections when dependency analysis is
    /// disabled: everything then lands in one group except user-rule hints.
    /// </summary>
    public static DeployPlan Build(
        IReadOnlyList<string> scannedMods,
        IReadOnlyList<IReadOnlyList<string>> conflictPairs,
        IReadOnlyList<DependencyEdge> dependencyEdges,
        PlannerRules? rules = null)
    {
        rules ??= new PlannerRules();
        var scanned = scannedMods.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Keep conflicts whose both mods were scanned.
        var parsedConflictPairs = conflictPairs
            .Select(pair => pair.Where(scanned.Contains).ToList())
            .Where(pair => pair.Count >= 2)
            .ToList();

        var requires = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var names = scanned.ToList();
        names.Sort(StringComparer.OrdinalIgnoreCase);

        foreach (var edge in dependencyEdges)
        {
            if (scanned.Contains(edge.FromMod) && scanned.Contains(edge.ToMod))
            {
                if (!requires.TryGetValue(edge.FromMod, out var list))
                {
                    list = new List<string>();
                    requires[edge.FromMod] = list;
                }
                if (!list.Contains(edge.ToMod, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(edge.ToMod);
                }
            }
        }

        foreach (var (mod, rule) in rules.Mods)
        {
            foreach (var req in rule.Requires)
            {
                if (scanned.Contains(mod) && scanned.Contains(req))
                {
                    if (!requires.TryGetValue(mod, out var list))
                    {
                        list = new List<string>();
                        requires[mod] = list;
                    }
                    if (!list.Contains(req, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(req);
                    }
                }
            }
        }

        var parent = names.ToDictionary(name => name, name => name, StringComparer.OrdinalIgnoreCase);

        string Find(string item)
        {
            var root = item;
            while (parent[root] != root)
            {
                root = parent[root];
            }
            while (parent[item] != root)
            {
                var next = parent[item];
                parent[item] = root;
                item = next;
            }
            return root;
        }

        void Union(string a, string b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }

        foreach (var (source, targets) in requires)
        {
            foreach (var target in targets)
            {
                Union(source, target);
            }
        }

        foreach (var group in rules.Groups)
        {
            var present = group.Where(scanned.Contains).ToList();
            for (var i = 1; i < present.Count; i++)
            {
                Union(present[0], present[i]);
            }
        }
        foreach (var (mod, rule) in rules.Mods)
        {
            var present = new[] { mod }.Concat(rule.GroupWith).Where(scanned.Contains).ToList();
            for (var i = 1; i < present.Count; i++)
            {
                Union(present[0], present[i]);
            }
        }

        var components = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var root = Find(name);
            if (!components.TryGetValue(root, out var list))
            {
                list = new List<string>();
                components[root] = list;
            }
            list.Add(name);
        }
        var orderedComponents = components.Values
            .Select(c => c.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList())
            .OrderBy(c => c[0], StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Count)
            .ToList();

        var warnings = new List<string>();
        var groups = new List<DeployGroup>();

        // Conflict adjacency: mods that overwrite the same asset with different
        // content must not share a test group, or a crash cannot be attributed.
        var conflictAdj = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in parsedConflictPairs)
        {
            foreach (var a in pair)
            {
                if (!conflictAdj.TryGetValue(a, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    conflictAdj[a] = set;
                }
                foreach (var b in pair)
                {
                    if (!string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                    {
                        set.Add(b);
                    }
                }
            }
        }

        bool Conflicts(string a, string b) =>
            conflictAdj.TryGetValue(a, out var set) && set.Contains(b);

        var groupIndex = 0;
        foreach (var component in orderedComponents)
        {
            // Greedy partition of the component into conflict-free sub-groups.
            var subGroups = new List<List<string>>();
            foreach (var mod in component)
            {
                var target = subGroups
                    .FirstOrDefault(group => !group.Any(member => Conflicts(member, mod)));
                if (target is null)
                {
                    target = new List<string>();
                    subGroups.Add(target);
                }
                target.Add(mod);
            }

            foreach (var core in subGroups)
            {
                // Pull in transitive dependencies from the component; a
                // dependency that conflicts with the group cannot be added.
                var members = new List<string>(core);
                var queue = new Queue<string>(core);
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    if (!requires.TryGetValue(current, out var deps))
                    {
                        continue;
                    }
                    foreach (var dep in deps)
                    {
                        if (!component.Contains(dep, StringComparer.OrdinalIgnoreCase) ||
                            members.Contains(dep, StringComparer.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        if (members.Any(member => Conflicts(member, dep)))
                        {
                            warnings.Add(
                                $"{current} requires {dep}, but {dep} conflicts with this group; " +
                                "the group is tested without it.");
                            continue;
                        }
                        members.Add(dep);
                        queue.Enqueue(dep);
                    }
                }
                members.Sort(StringComparer.OrdinalIgnoreCase);

                var evidence = new List<string>();
                foreach (var source in members)
                {
                    if (requires.TryGetValue(source, out var targets))
                    {
                        evidence.AddRange(
                            targets
                                .Where(target => members.Contains(target, StringComparer.OrdinalIgnoreCase))
                                .Select(target => $"{source} requires {target}"));
                    }
                }

                var conflictPartners = members
                    .SelectMany(member =>
                        conflictAdj.TryGetValue(member, out var partners)
                            ? partners.Where(partner =>
                                scanned.Contains(partner) &&
                                !members.Contains(partner, StringComparer.OrdinalIgnoreCase))
                            : Enumerable.Empty<string>())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var partner in conflictPartners)
                {
                    var holder = members.First(member => Conflicts(member, partner));
                    evidence.Add(
                        $"{holder} conflicts with {partner} (same asset, different content)");
                }

                string reason;
                if (members.Count == 1)
                {
                    reason = conflictPartners.Length > 0 ? "conflict" : "isolated";
                }
                else
                {
                    var reasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var source in members)
                    {
                        if (requires.ContainsKey(source) &&
                            requires[source].Any(target =>
                                members.Contains(target, StringComparer.OrdinalIgnoreCase)))
                        {
                            reasons.Add("dependency");
                        }
                    }
                    foreach (var group in rules.Groups)
                    {
                        if (group.Count(n => members.Contains(n, StringComparer.OrdinalIgnoreCase)) > 1)
                        {
                            reasons.Add("user_group");
                        }
                    }
                    foreach (var (mod, rule) in rules.Mods)
                    {
                        if (rule.GroupWith.Any(partner =>
                                members.Contains(mod, StringComparer.OrdinalIgnoreCase) &&
                                members.Contains(partner, StringComparer.OrdinalIgnoreCase)))
                        {
                            reasons.Add("user_group");
                        }
                    }
                    reason = reasons.Contains("user_group")
                        ? "user_group"
                        : reasons.Contains("dependency") ? "dependency" : "strong_dependency";
                }

                groupIndex++;
                groups.Add(new DeployGroup($"g{groupIndex}", members, reason, evidence));
            }
        }

        foreach (var pair in parsedConflictPairs)
        {
            if (pair.Count >= 2)
            {
                warnings.Add(
                    "Conflicting mods isolated into separate groups: " +
                    string.Join(" vs ", pair.Distinct(StringComparer.OrdinalIgnoreCase)));
            }
        }
        warnings = warnings.Distinct(StringComparer.Ordinal).ToList();

        return new DeployPlan(groups, parsedConflictPairs, warnings);
    }
}
