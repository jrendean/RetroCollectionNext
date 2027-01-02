using Microsoft.EntityFrameworkCore;

// A condition belongs to a physical copy. Test results and repair work are history events.
internal static class ItemConditions
{
    static readonly string[] Filters=["Needs review","Listed for sale","Out of stock","Loose","Installed","Assemblies"];
    internal static bool ValidLabel(string? name)=>name is {Length:>0 and <=60} &&
        name.Trim()==name&&!name.Any(char.IsControl)&&!Filters.Contains(name,StringComparer.OrdinalIgnoreCase);

    internal static async Task<bool> Allowed(Catalog db,string group,string name,string? old=null)=>
        name==old||CollectionRules.IsComponent(group)||
        await db.DropdownValues.AnyAsync(x=>x.Kind=="condition" && x.Value==name);

    // Older stores already have the choices table. Seed only missing configuration,
    // with the same catalog lock as the offline initializer. No DDL or item updates.
    internal static async Task EnsureLists(Catalog db)
    {
        if(await db.DropdownValues.AnyAsync(v=>v.Kind=="condition"))return;
        await using var tx=await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @lock int;
            EXEC @lock=sys.sp_getapplock @Resource='RetroCollectionSchema', @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=20000;
            IF @lock<0 THROW 51000, 'Could not lock the catalog choices.', 1;
            """);
        await Initialize(db);
        await tx.CommitAsync();
    }

    internal static async Task Initialize(Catalog db)
    {
        if(await db.DropdownValues.AnyAsync(x=>x.Kind=="condition"))return;
        var entries=DropdownValue.Initial().Where(v=>v.Kind=="condition"||v.ItemType=="Motherboard").ToList();
        var current=await db.DropdownValues.AsNoTracking().Where(x=>x.ItemType=="Motherboard").ToListAsync();
        var seen=current.Select(x=>x.Key()).ToHashSet();
        db.DropdownValues.AddRange(entries.Where(v=>seen.Add(v.Key())).ToList());
        await db.SaveChangesAsync();
    }
}
