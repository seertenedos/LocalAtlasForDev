using DbOversight.Core.Models;

namespace DbOversight.Core.Search;

/// <summary>What the editor holds before it is validated and sent.</summary>
public sealed record SearchIndexDraft(string Database, string Collection, string Name, SearchIndexType Type, string DefinitionJson)
{
    public SearchIndexSpec ToSpec() => new(Name, Type, DefinitionJson);
}

/// <summary>Errors block saving; warnings are shown but the server gets the final say.</summary>
public sealed record ValidationResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Outcome of a create, update or drop.</summary>
public sealed record OperationResult(bool Succeeded, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public static OperationResult Ok(IReadOnlyList<string>? warnings = null) => new(true, [], warnings ?? []);
    public static OperationResult Fail(IReadOnlyList<string> errors, IReadOnlyList<string>? warnings = null) => new(false, errors, warnings ?? []);
}
