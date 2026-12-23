using System.Collections.Generic;
using NitroSharp.Common;
using NitroSharp.NsScript;

namespace NitroSharp;

internal sealed partial class AliasMap : EntityScope
{
    private readonly Process _process;
    private readonly Dictionary<EntityAlias, Entity> _aliases = new();

    public AliasMap(Process process)
    {
        _process = process;
    }

    public void Set(Entity entity, EntityAlias alias)
    {
        _aliases[alias] = entity;
    }

    /// <summary>
    /// A destroyed or replaced entity keeps its entry until the alias is set again, but must
    /// not be found: it is no longer updated, so a WaitAction on it would never finish.
    /// </summary>
    private static bool IsInTree(Entity entity)
    {
        for (Entity current = entity; current.Parent is { } parent; current = parent)
        {
            if (!ReferenceEquals(parent.TryGetChild(current.Name), current)) { return false; }
        }
        return true;
    }

    public void Query(EntityPattern pattern, ref SmallList<Entity> results)
    {
        if (!pattern.ContainsWildcard)
        {
            var alias = EntityAlias.CreateUnsafe(pattern.Value);
            if (_aliases.TryGetValue(alias, out Entity? entity) && IsInTree(entity))
            {
                results.Add(entity);
            }
            return;
        }

        foreach ((EntityAlias alias, Entity id) in _aliases)
        {
            if (alias.Matches(pattern) && IsInTree(id))
            {
                results.Add(id);
            }
        }
    }
}
