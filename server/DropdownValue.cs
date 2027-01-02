using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public sealed class DropdownValue
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public required string Kind {get;init;}
    public required string ItemType {get;init;}
    public required string Field {get;init;}
    public required string Value {get;set;}
    [Timestamp] public byte[] Revision {get;init;}=null!;

    internal const string Schema="""
        IF OBJECT_ID('dbo.DropdownValues') IS NULL
        BEGIN
            CREATE TABLE dbo.DropdownValues(
                Id uniqueidentifier NOT NULL PRIMARY KEY,
                Kind nvarchar(12) NOT NULL, ItemType nvarchar(80) NOT NULL,
                Field nvarchar(60) NOT NULL, Value nvarchar(300) NOT NULL,
                Revision rowversion NOT NULL,
                CONSTRAINT UQ_DropdownValue UNIQUE NONCLUSTERED (Kind,ItemType,Field,Value));
        END
        """;

    internal static int Limit(string kind)=>kind switch {"condition"=>60,"manufacturer"=>90,"location"=>100,"spec"=>300,_=>0};
    internal bool Valid()=>Id!=Guid.Empty && Value is {Length:>0} && Value.Length<=Limit(Kind) &&
        Value==Value.Trim() && !Value.Any(char.IsControl) && Field!=null &&
        (Kind!="condition"||ItemConditions.ValidLabel(Value)) &&
        (Kind=="spec"?ItemType is {Length:>0 and <=80} && ItemType==ItemType.Trim() && Details.ValidSpecKey(Field)
                     :ItemType==""&&Field=="");

    internal (string,string,string,string) Key()=>(Kind,ItemType,Field,Value.ToUpperInvariant());
    internal static IEnumerable<DropdownValue> From(Draft draft)
    {
        var details=Details.Parse(draft.Details);
        yield return new(){Kind="location",ItemType="",Field="",Value=draft.Location.Trim()};
        yield return new(){Kind="manufacturer",ItemType="",Field="",Value=details.Manufacturer.Trim()};
        foreach(var (name,value) in details.Specs)
            foreach(var (field,option) in BoardSpecs.Options(draft.ItemType,name,value))
                yield return new(){Kind="spec",ItemType=draft.ItemType,Field=field,Value=option};
    }

    // Only added or changed fields contribute new choices. Saving an unrelated note
    // must not recreate a deleted option from an older snapshot.
    internal static List<DropdownValue> Pending(Catalog db)
    {
        var changes=db.ChangeTracker.Entries<Draft>().Where(e=>e.State==EntityState.Added||
            (e.State==EntityState.Modified&&(e.Property(d=>d.Details).IsModified||
              e.Property(d=>d.Location).IsModified||e.Property(d=>d.ItemType).IsModified))).ToList();
        if(changes.Count==0)return [];
        var candidates=new List<DropdownValue>();
        foreach(var entry in changes){
            var previous=entry.State==EntityState.Added?[]:From((Draft)entry.OriginalValues.ToObject()).Select(v=>v.Key()).ToHashSet();
            candidates.AddRange(From(entry.Entity).Where(v=>v.Valid()&&!previous.Contains(v.Key())));
        }
        return candidates.DistinctBy(x=>x.Key()).ToList();
    }

    private sealed record Seed(string Kind,string ItemType,string Field,string[] Values);
    internal static IEnumerable<DropdownValue> Initial()
    {
        using var data=typeof(DropdownValue).Assembly.GetManifestResourceStream("Dropdowns.json")!;
        var lists=JsonSerializer.Deserialize<Seed[]>(data,Details.Json)!;
        return lists.SelectMany(list=>list.Values.Select(value=>new DropdownValue{
            Kind=list.Kind,ItemType=list.ItemType,Field=list.Field,Value=value
        }));
    }

    internal static async Task Populate(Catalog db,bool defaults)
    {
        var entries=defaults?Initial().ToList():new List<DropdownValue>();
        var drafts=await db.Drafts.AsNoTracking().ToListAsync();
        entries.AddRange(drafts.SelectMany(From).Where(v=>v.Valid()));
        db.DropdownValues.AddRange(entries.DistinctBy(v=>v.Key()));
        await db.SaveChangesAsync();
    }
}
