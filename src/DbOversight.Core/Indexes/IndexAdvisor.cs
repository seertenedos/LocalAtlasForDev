using System.Text.Json.Nodes;
using DbOversight.Core.Queries;

namespace DbOversight.Core.Indexes;

/// <summary>
/// Suggests a compound index for a query shape with MongoDB's documented rule: equality fields first,
/// then sort fields, then range fields. It handles only shapes where that rule is safe and declines the rest
/// with a reason, because a confident wrong suggestion is worse than none.
/// </summary>
public static class IndexAdvisor
{
    private static readonly HashSet<string> RangeOperators = ["$gt", "$gte", "$lt", "$lte"];
    /// <summary>Tests an index rarely narrows. They stay in the query but earn no index key.</summary>
    private static readonly HashSet<string> ResidualOperators = ["$ne", "$nin", "$exists"];
    private static readonly HashSet<string> ArrayOperators = ["$all", "$size", "$elemMatch"];
    private static readonly HashSet<string> TypedValueKeys =
    [
        "$date", "$oid", "$numberLong", "$numberInt", "$numberDouble", "$numberDecimal", "$binary", "$uuid",
        "$timestamp", "$minKey", "$maxKey", "$symbol",
    ];

    private enum Role { Equality, In, Range, Residual }

    private sealed class Decline(string reason) : Exception(reason);

    public static IndexAdvice Advise(QueryShape shape, IReadOnlyList<IndexInfo> existing)
    {
        try
        {
            return AdviseCore(shape.Representative, existing);
        }
        catch (Decline decline)
        {
            return new IndexAdvice.Declined(decline.Message);
        }
    }

    private static IndexAdvice AdviseCore(ProfiledOperation op, IReadOnlyList<IndexInfo> existing)
    {
        if (op.IsSearch)
            throw new Decline("This is a search query. A search index serves it, not an ordinary index.");
        if (op.HasCollation)
            throw new Decline("The query uses a collation. An index helps only if it has the same collation, which this advisor does not work out.");

        if (op.HasHint)
            throw new Decline("The query names its index with hint, so it will not use a different one. Remove the hint to get advice.");

        var (filter, sort) = FilterAndSort(op);

        var roles = new Dictionary<string, Role>();
        var order = new List<string>();
        if (filter is not null) Collect(filter, roles, order);

        var sortKeys = SortKeys(sort);
        // distinct can walk an index on its key straight after the equality fields, without reading documents.
        var isDistinct = op.DistinctKey is { Length: > 0 } && sortKeys.Count == 0;
        if (isDistinct) sortKeys.Add(new IndexKey(op.DistinctKey!, "1"));
        if (sortKeys.Count > 0 && roles.ContainsValue(Role.In))
            throw new Decline("The query combines $in with a sort. Whether the index can give the sort order depends on the size of the $in list, so the best key order is not clear from the shape.");

        var equality = order.Where(f => roles[f] is Role.Equality or Role.In).ToList();
        var residual = order.Where(f => roles[f] is Role.Residual).ToList();

        if (equality.Contains("_id"))
        {
            // _id is unique, so equality on it finds at most one document whatever else the filter says.
            var id = existing.FirstOrDefault(i => i.Name == "_id_");
            return id is not null
                ? new IndexAdvice.Covered(id.Name)
                : new IndexAdvice.NotNeeded("The query matches on _id, which always has an index.");
        }

        // A sort field pinned to one value by equality adds no ordering, so it is not repeated.
        var sortPart = sortKeys.Where(k => !equality.Contains(k.Field)).ToList();
        var range = order.Where(f => roles[f] is Role.Range && sortPart.All(k => k.Field != f)).ToList();

        if (equality.Count + sortPart.Count + range.Count == 0)
        {
            if (residual.Count > 0)
                throw new Decline("The filter only uses $ne, $nin or $exists, which an index rarely narrows.");
            return new IndexAdvice.NotNeeded("The query has no filter and no sort, so it reads the whole collection by design.");
        }

        if (equality.Count + sortPart.Count + range.Count > 32)
            throw new Decline("The query would need an index with more than 32 fields, which MongoDB does not allow.");

        var covering = existing.FirstOrDefault(i => Covers(i, equality, sortPart, range));
        if (covering is not null) return new IndexAdvice.Covered(covering.Name);

        var hidden = existing.FirstOrDefault(i => i.Hidden && Covers(i with { Hidden = false }, equality, sortPart, range));
        if (hidden is not null) return new IndexAdvice.CoveredByHidden(hidden.Name);

        var plan = IndexPlan.From(equality.Select(f => new IndexKey(f, "1")), sortPart, range.Select(f => new IndexKey(f, "1")));
        var why = string.Join("; ", new[]
        {
            equality.Count > 0 ? "equality on " + string.Join(", ", equality) : null,
            sortPart.Count > 0 ? (isDistinct ? "distinct on " : "sort on ") + string.Join(", ", sortPart.Select(k => k.Field)) : null,
            range.Count > 0 ? "range on " + string.Join(", ", range) : null,
        }.Where(p => p is not null));
        var note = residual.Count > 0
            ? $"{string.Join(", ", residual)} left out: tested with $ne, $nin or $exists, which an index rarely narrows."
            : null;
        return new IndexAdvice.Suggest(plan, why, note);
    }

    private static (JsonObject? Filter, JsonObject? Sort) FilterAndSort(ProfiledOperation op)
    {
        if (op.Kind != QueryKind.Aggregate) return (op.Filter, op.Sort);

        var stages = (op.Pipeline ?? []).OfType<JsonObject>().Where(s => s.Count == 1).ToList();
        if (stages.Count == 0) return (null, null);

        foreach (var stage in stages)
        {
            var (name, body) = stage.First();
            if (name is "$lookup" or "$graphLookup" or "$unionWith")
                throw new Decline(OtherCollectionReason(name, body));
        }

        // $match stages and one $sort at the very start can use a collection index. The server moves a $match
        // that directly follows the $sort ahead of it, so that $match is part of the filter too.
        var parts = new JsonArray();
        JsonObject? sort = null;
        foreach (var stage in stages)
        {
            var (name, body) = stage.First();
            if (name == "$match") parts.Add(body?.DeepClone() ?? new JsonObject());
            else if (name == "$sort" && sort is null) sort = body as JsonObject;
            else break;
        }

        if (parts.Count == 0 && sort is null)
            throw new Decline($"The pipeline starts with {stages[0].First().Key}, not $match or $sort, so its shape does not show which index would help.");
        return (parts.Count > 0 ? new JsonObject { ["$and"] = parts } : null, sort);
    }

    private static string OtherCollectionReason(string stage, JsonNode? body)
    {
        var spec = body as JsonObject;
        var other = (body as JsonValue)?.ToString() ?? (spec?["from"] ?? spec?["coll"])?.ToString() ?? "another collection";
        var field = (spec?["foreignField"] ?? spec?["connectToField"])?.ToString();
        var hint = field is null ? "" : $" Check that {other}.{field} has an index.";
        return $"The pipeline reads {other} with {stage}. The profiler's counts and plan mix both collections, so the advisor cannot tell which one needs an index.{hint}";
    }

    private static void Collect(JsonObject filter, Dictionary<string, Role> roles, List<string> order)
    {
        foreach (var (name, value) in filter)
        {
            if (name == "$and" && value is JsonArray clauses)
            {
                foreach (var clause in clauses)
                {
                    if (clause is not JsonObject inner) throw new Decline("The filter has an $and the advisor cannot read.");
                    Collect(inner, roles, order);
                }
                continue;
            }
            if (name == "$comment") continue;
            if (name.StartsWith('$'))
                throw new Decline($"The filter uses {name}. The equality, sort, range rule does not apply to it, so no index is suggested.");
            if (name.Split('.').Any(part => part.Length > 0 && part.All(char.IsAsciiDigit)))
                throw new Decline($"The field {name} addresses an array position. Indexes over array fields follow different rules, so no index is suggested.");

            var role = RoleOf(name, value);
            if (!roles.TryGetValue(name, out var current))
            {
                roles[name] = role;
                order.Add(name);
            }
            else if (role < current)
            {
                // The same field tested twice: the more selective role wins (equality before range before residual).
                roles[name] = role;
            }
        }
    }

    private static Role RoleOf(string field, JsonNode? value)
    {
        if (value is JsonArray)
            throw new Decline($"The filter matches {field} against a whole array. Indexes over array fields follow different rules, so no index is suggested.");
        if (value is not JsonObject obj || obj.Count == 0 || !obj.First().Key.StartsWith('$'))
            return Role.Equality; // a plain value, null, or an embedded document matched exactly
        if (IsRegex(obj))
            throw new Decline($"The filter matches {field} with a regular expression. Whether an index helps depends on the pattern, so no index is suggested.");
        if (obj.All(p => TypedValueKeys.Contains(p.Key)))
            return Role.Equality; // one typed value such as a date or ObjectId

        var best = Role.Residual;
        foreach (var (op, operand) in obj)
        {
            Role role;
            if (op == "$eq")
            {
                if (operand is JsonArray)
                    throw new Decline($"The filter matches {field} against a whole array. Indexes over array fields follow different rules, so no index is suggested.");
                if (operand is JsonObject o && IsRegex(o))
                    throw new Decline($"The filter matches {field} with a regular expression. Whether an index helps depends on the pattern, so no index is suggested.");
                role = Role.Equality;
            }
            else if (op == "$in")
            {
                var items = operand as JsonArray ?? [];
                if (items.Any(i => i is JsonArray))
                    throw new Decline($"The $in list for {field} holds an array. Indexes over array fields follow different rules, so no index is suggested.");
                if (items.Any(i => i is JsonObject o && IsRegex(o)))
                    throw new Decline($"The $in list for {field} holds a regular expression. Whether an index helps depends on the pattern, so no index is suggested.");
                // One value is plain equality. A longer list changes how the index can give a sort order.
                role = items.Count == 1 ? Role.Equality : Role.In;
            }
            else if (RangeOperators.Contains(op)) role = Role.Range;
            else if (ResidualOperators.Contains(op)) role = Role.Residual;
            else if (ArrayOperators.Contains(op))
                throw new Decline($"The filter uses {op} on {field}, which is an array test. Indexes over array fields follow different rules, so no index is suggested.");
            else
                throw new Decline($"The filter uses {op} on {field}. The equality, sort, range rule does not apply to it, so no index is suggested.");
            if (role < best) best = role;
        }
        return best;
    }

    private static bool IsRegex(JsonObject value) =>
        value.ContainsKey("$regularExpression") || value.ContainsKey("$regex");

    private static List<IndexKey> SortKeys(JsonObject? sort)
    {
        var keys = new List<IndexKey>();
        if (sort is null) return keys;
        foreach (var (field, direction) in sort)
        {
            var dir = direction is JsonValue v && v.TryGetValue<double>(out var d) ? d : 0;
            if (field.StartsWith('$') || (dir != 1 && dir != -1))
                throw new Decline($"The sort on {field} is not a plain ascending or descending field order, so no index is suggested.");
            keys.Add(new IndexKey(field, dir > 0 ? "1" : "-1"));
        }
        return keys;
    }

    /// <summary>
    /// True when the index starts with the equality fields in any order, then the sort fields in order
    /// (in the same directions, or all reversed, since an index can be walked backwards), then the range fields.
    /// </summary>
    private static bool Covers(IndexInfo index, List<string> equality, List<IndexKey> sort, List<string> range)
    {
        if (!index.IsPlain || index.Keys.Count < equality.Count + sort.Count + range.Count) return false;
        var fields = index.Keys.Select(k => k.Field).ToList();
        if (!fields.Take(equality.Count).ToHashSet().SetEquals(equality)) return false;

        var sortSlice = index.Keys.Skip(equality.Count).Take(sort.Count).ToList();
        if (!sortSlice.Select(k => k.Field).SequenceEqual(sort.Select(k => k.Field))) return false;
        var same = sortSlice.Zip(sort).All(p => p.First.Kind == p.Second.Kind);
        var reversed = sortSlice.Zip(sort).All(p => p.First.Kind != p.Second.Kind);
        if (!same && !reversed) return false;

        return fields.Skip(equality.Count + sort.Count).Take(range.Count).ToHashSet().SetEquals(range);
    }
}
