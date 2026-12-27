using System.Text.Json;

// The editor and API use the same built-in families. Custom collections can catalog
// a known type without losing its platform, but cannot bypass a reserved family.
public static class CollectionRules
{
    public const string Mismatch = "Choose an item type that belongs to this collection.";
    private sealed record Rules(string[] Computers, string Games, string Components,
        string[] LaptopCollections, string[] ComputerTypes, string[] SystemParts, string[] GameTypes, string[] ComponentTypes, string[] Conditions);

    private static readonly Rules Policy = ReadRules();
    private static Rules ReadRules()
    {
        using var stream = typeof(CollectionRules).Assembly.GetManifestResourceStream("CollectionRules.json")
            ?? throw new InvalidOperationException("Missing collection policies.");
        return JsonSerializer.Deserialize<Rules>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Invalid collection policies.");
    }

    public static bool ValidCondition(string condition) => Policy.Conditions.Contains(condition);
    public static bool IsComponent(string collection) =>
        string.Equals(collection.Trim(), Policy.Components, StringComparison.OrdinalIgnoreCase);

    public static bool SystemPart(string collection,string partCollection,string type) =>
        collection.Trim().Equals(partCollection.Trim(),StringComparison.OrdinalIgnoreCase) &&
        Compatible(collection,"Computer") &&
        Policy.SystemParts.Contains(type.Trim(),StringComparer.OrdinalIgnoreCase);

    public static bool Compatible(string collection, string type)
    {
        var name = collection.Trim();
        var kind = type.Trim();
        if (kind.Equals("Laptop",StringComparison.OrdinalIgnoreCase))
            return Policy.LaptopCollections.Contains(name,StringComparer.OrdinalIgnoreCase);
        if (Policy.ComponentTypes.Contains(kind, StringComparer.OrdinalIgnoreCase)) return IsComponent(name);
        if (Policy.GameTypes.Contains(kind, StringComparer.OrdinalIgnoreCase))
            return name.Equals(Policy.Games, StringComparison.OrdinalIgnoreCase);
        if (Policy.ComputerTypes.Contains(kind, StringComparer.OrdinalIgnoreCase))
            return !IsComponent(name) && !name.Equals(Policy.Games, StringComparison.OrdinalIgnoreCase);
        return true; // Camera-only entries, custom types and older templates.
    }
}
