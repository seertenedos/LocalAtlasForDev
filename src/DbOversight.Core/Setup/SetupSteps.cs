namespace DbOversight.Core.Setup;

/// <summary>Setup step names, in the order they run and are shown.</summary>
public static class SetupSteps
{
    public const string Connect = "Connect to mongod";
    public const string ReplicaSet = "Replica set initiated";
    public const string Users = "Users created";
    public const string CacheSize = "Cache size applied";
    public const string Profiling = "Profiling turned on";
    public const string MongotReady = "Search engine (mongot) ready";
    public const string SearchProbe = "Search index round trip";

    public static readonly IReadOnlyList<string> All = [Connect, ReplicaSet, Users, CacheSize, Profiling, MongotReady, SearchProbe];
}
