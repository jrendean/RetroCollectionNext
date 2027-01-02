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
    public sealed record LibraryChange(string Version,int ExpectedCopies,Details? Details);

    // Keep each laptop's installed upgrades with that physical machine.
    internal static bool Configured(string type,string key)
    {
        if(type!="Laptop")return false;
        const StringComparison mode=StringComparison.OrdinalIgnoreCase;
        var words=key.Split([' ',':','–','-'],StringSplitOptions.RemoveEmptyEntries);
        if(words.Length>1&&words[0].Equals("Stock",mode))return false;
        return words.Length>1&&(words[0].Equals("Configured",mode)||words[^1].Equals("Configured",mode))||
            key.EndsWith("(configured)",mode);
    }

    private static Details Fields(string type,Details input)=>Shared(input) with {
        Specs=input.Specs.Where(p=>!Configured(type,p.Key)).ToDictionary()
    };

    internal static string Signature(Details d,string type)=>Fields(type,d).Encode();
    internal static bool Matches(SharedModel model,string type,Details details)=>
        model.ItemType==type && (model.Definition==Signature(details,type) ||
            (type=="Laptop" && Signature(Details.Parse(model.Definition),type)==Signature(details,type)));

    // Used from both the library and the copy editor. All snapshots and events
    // participate in the caller's single rowversion-checked SaveChanges.
    static bool Update(Catalog db,SharedModel model,Details input,IEnumerable<Draft> rows,string actor)
    {
        var fields=Fields(model.ItemType,input);
        model.Definition=fields.Encode();
        foreach(var row in rows){
            var physical=Details.Parse(row.Details);
            var specs=new Dictionary<string,string>(fields.Specs);
            foreach(var (key,value) in physical.Specs)
                if(Configured(row.ItemType,key))specs[key]=value;
            var merged=physical with {Manufacturer=fields.Manufacturer,Model=fields.Model,Revision=fields.Revision,
                PartNumber=fields.PartNumber,Description=fields.Description,Sources=fields.Sources,Specs=specs};
            if(!merged.Valid(row.Collection))return false;
            row.Details=merged.Encode();
            Inventory.Log(db,row.Id,"Updated shared model "+fields.Model+" from "+actor+".");
        }
        return true;
    }

    static async Task<IResult> Manage(Guid id,[Microsoft.AspNetCore.Mvc.FromBody] LibraryChange input,Catalog db,HttpRequest request)
    {
        var model=await db.SharedModels.FindAsync(id);
        if(model==null)return Results.Conflict("The shared model has already been removed. Refresh the library.");
        if(input.Version!=Convert.ToHexString(model.Revision))return Results.Conflict("The shared model changed. Reopen Shared models before confirming.");
        var copies=await db.Drafts.IgnoreQueryFilters().Where(x=>x.ModelId==id).ToListAsync();
        if(copies.Count!=input.ExpectedCopies)return Results.Conflict("Linked copies changed. Reopen Shared models to review them.");
        if(HttpMethods.IsDelete(request.Method)){
            foreach(var row in copies){
                row.ModelId=null;
                Inventory.Log(db,row.Id,"Shared model deleted. Kept this copy and its specifications.");
            }
            db.SharedModels.Remove(model);
        }else{
            if(input.Details is not Details details||!details.Valid()||string.IsNullOrWhiteSpace(details.Model)||
               details.Specs.Keys.Any(key=>Configured(model.ItemType,key))||!BoardSpecs.Valid(model.ItemType,details.Specs))
                return Results.BadRequest("Check the model name, specifications and HTTPS references.");
            if(!Update(db,model,details,copies,"the model library"))return TooMany();
        }
        try{await db.SaveChangesAsync();}
        catch(DbUpdateConcurrencyException){return Inventory.Stale();}
        catch(DbUpdateException e)when(e.InnerException is Microsoft.Data.SqlClient.SqlException {Number:229}){
            return Results.Conflict(HttpMethods.IsDelete(request.Method)?
                "SQL denied shared model deletion (229). The owner can check DELETE permission on dbo.SharedModels. The template and linked items are unchanged.":
                "SQL denied the shared model edit (229). The owner can check shared model update permissions. No changes were saved.");
        }
        return Results.NoContent();
    }

    static IResult TooMany()=>Results.Conflict("A copy would exceed 40 fields. Remove a field before updating the model.");

    public static void Map(WebApplication app)
    {
        app.MapMethods("/api/models/{id:guid}",["PUT","DELETE"],Manage);
        app.MapGet("/api/models",async (Catalog db)=>{
            var models=await db.SharedModels.AsNoTracking().OrderBy(x=>x.ItemType).ToListAsync();
            var counts=await db.Drafts.IgnoreQueryFilters().Where(i=>i.ModelId!=null).GroupBy(i=>i.ModelId!.Value)
                .Select(g=>new {Id=g.Key,Total=g.Count()}).ToDictionaryAsync(g=>g.Id,g=>g.Total);
            return models.Select(m=>new {m.Id,m.ItemType,details=Fields(m.ItemType,Details.Parse(m.Definition)),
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
        var model=new SharedModel {ItemType=row.ItemType,Definition=Signature(details,row.ItemType)};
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
        if(!Update(db,model,input,copies,Draft.Code(row.Id)))return TooMany();
        return null;
    }
}
