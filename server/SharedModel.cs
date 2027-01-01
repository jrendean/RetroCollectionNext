using Microsoft.EntityFrameworkCore;

public sealed record ModelLink(Guid? Id,string? Version,bool UpdateCopies=false,int ExpectedCopies=0);

public sealed class SharedModel
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public required string ItemType {get;set;}
    public required string Definition {get;set;}
    public byte[] Revision {get;set;}=null!;

    // The definition contains only fields shared by a hardware revision. The materialized
    // item snapshots keep photo capture, old readers, search and offline exports self-contained.
    static Details Shared(Details d)=>new(){
        Manufacturer=d.Manufacturer, Model=d.Model, Revision=d.Revision, PartNumber=d.PartNumber,
        Description=d.Description, Sources=d.Sources, Specs=d.Specs
    };
    internal static string Signature(Details d)=>Shared(d).Encode();
    internal static bool Matches(SharedModel model,string type,Details details)=>
        model.ItemType==type && model.Definition==Signature(details);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/models",async (Catalog db)=>{
            var models=await db.SharedModels.AsNoTracking().OrderBy(x=>x.ItemType).ToListAsync();
            var counts=await db.Drafts.IgnoreQueryFilters().Where(i=>i.ModelId!=null).GroupBy(i=>i.ModelId!.Value)
                .Select(g=>new {Id=g.Key,Total=g.Count()}).ToDictionaryAsync(g=>g.Id,g=>g.Total);
            return models.Select(m=>new {m.Id,m.ItemType,details=Details.Parse(m.Definition),
                version=Convert.ToHexString(m.Revision),copies=counts.GetValueOrDefault(m.Id)});
        });
        var group=app.MapGroup("/api/items/RC-{id:int}");
        group.MapPost("/model",Create);
    }

    static async Task<IResult> Create(int id,Catalog db,HttpRequest req)
    {
        var row=await db.Drafts.FindAsync(id);
        if(row==null)return Results.NotFound();
        if(!Inventory.Fresh(req,row)||row.ModelId!=null)return Inventory.Stale();
        var details=Details.Parse(row.Details);
        if(string.IsNullOrWhiteSpace(details.Model))return Results.BadRequest("Save a model number or name first.");
        var model=new SharedModel {ItemType=row.ItemType,Definition=Signature(details)};
        db.Add(model);
        row.ModelId=model.Id;
        Inventory.Log(db,id,"Created and linked shared model "+details.Model+".");
        try{await db.SaveChangesAsync();}
        catch(DbUpdateConcurrencyException){return Inventory.Stale();}
        return Results.Ok(row.Summary());
    }

    public static async Task<IResult?> Apply(Catalog db,Draft row,ModelLink? link,Details input)
    {
        if(link==null){
            if(row.ModelId!=null && !Matches((await db.SharedModels.FindAsync(row.ModelId))!,row.ItemType,input))
                return Results.Conflict("Review the shared model before changing its specifications.");
            return null;
        }
        if(link.Id==null){
            if(row.ModelId!=null)Inventory.Log(db,row.Id,"Unlinked shared model. Kept the current specifications.");
            row.ModelId=null;
            return null;
        }
        var model=await db.SharedModels.FindAsync(link.Id);
        if(model==null || link.Version!=Convert.ToHexString(model.Revision))return Inventory.Stale();
        if(model.ItemType!=row.ItemType)return Results.Conflict("Choose a shared model of the same item type.");
        if(row.ModelId!=link.Id){
            if(!Matches(model,row.ItemType,input))
                return Results.Conflict("Select the shared specifications again or keep this item independent.");
            if(row.Id!=0)Inventory.Log(db,row.Id,"Linked to shared model "+input.Model+".");
            row.ModelId=model.Id;
            // Serialize changes in membership with a pending confirmed edit of all copies.
            db.Entry(model).Property(m=>m.Definition).IsModified=true;
            return null;
        }
        if(Matches(model,row.ItemType,input))return null;
        if(!link.UpdateCopies || string.IsNullOrWhiteSpace(input.Model))
            return Results.Conflict("Confirm the shared update or unlink this item.");
        var copies=await db.Drafts.IgnoreQueryFilters().Where(d=>d.ModelId==model.Id).ToListAsync();
        if(copies.Count!=link.ExpectedCopies)return Inventory.Stale();
        model.Definition=Signature(input);
        var shared=Shared(input);
        foreach(var copy in copies){
            var physical=Details.Parse(copy.Details);
            copy.Details=(shared with { Title=physical.Title, Serial=physical.Serial,
                Condition=physical.Condition, Quantity=physical.Quantity,
                ListedOn=physical.ListedOn, ReviewReason=physical.ReviewReason }).Encode();
            Inventory.Log(db,copy.Id,"Updated shared model "+input.Model+" from "+Draft.Code(row.Id)+".");
        }
        return null;
    }
}
