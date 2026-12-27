using Microsoft.EntityFrameworkCore;

public static class Lifecycle
{
    public static readonly string[] States=["Owned","Sold","Loaned","Retired"];
    public sealed record Transition(string Action,DateOnly? Date,string? Note,Dictionary<string,string>? Parts);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/archive",async (Catalog db)=>{
            var records=await db.Drafts.IgnoreQueryFilters().AsNoTracking()
                .Where(d=>d.TrashedUtc!=null || d.Ownership!="Owned")
                .OrderByDescending(d=>d.ModifiedUtc).ToListAsync();
            return records.Select(d=>d.Summary());
        });
        app.MapPost("/api/items/RC-{id:int}/state",Change);
    }

    // Old clients can still DELETE a single loose item. This always means recoverable trash.
    public static Task<IResult> Trash(int id,Catalog db,HttpRequest req) =>
        Change(id,new Transition("Trash",null,null,null),db,req);

    static async Task<IResult> Change(int id,Transition input,Catalog db,HttpRequest req)
    {
        if(!States.Contains(input.Action)&&input.Action is not ("Trash" or "Restore" or "List" or "Unlist") ||
           input.Note is {Length:>900} || input.Note?.Contains('\0')==true)
            return Results.BadRequest("Choose a catalog state and a note under 901 characters.");
        var date=input.Date??DateOnly.FromDateTime(DateTime.UtcNow);
        if(date.Year<1900 || date>DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)))
            return Results.BadRequest("Enter the date the change took place.");

        // Use the same graph lock as assembly and transfer. Require the exact installed set
        // the owner reviewed (including nested parts and their concurrency tokens).
        await using var tx=await db.Database.BeginTransactionAsync();
        var rows=await db.Drafts.FromSqlRaw("SELECT * FROM dbo.Drafts WITH (UPDLOCK,HOLDLOCK)")
            .IgnoreQueryFilters().ToListAsync();
        var root=rows.SingleOrDefault(d=>d.Id==id);
        if(root==null)return Results.NotFound();
        if(!Inventory.Fresh(req,root))return Inventory.Stale();
        if(root.ParentId!=null)return Results.Conflict("Update the whole assembly or remove this part first.");
        if((root.TrashedUtc!=null)!=(input.Action=="Restore") || root.Ownership==input.Action)
            return Results.Conflict("Refresh the current status before changing this record.");
        if(root.Ownership!="Owned" && input.Action is not ("Owned" or "Trash" or "Restore"))
            return Results.Conflict("Return this item to inventory before changing its status.");

        var listing=input.Action is "List" or "Unlist";
        if(CollectionRules.IsComponent(root.Collection) && input.Action is not ("Trash" or "Restore" or "Owned"))
            return Results.BadRequest("Use stock adjustments for electronic components.");
        if(listing && (Details.Parse(root.Details).ListedOn!=null)==(input.Action=="List"))
            return Results.Conflict("Refresh the current listing before changing it.");

        var children=rows.ToLookup(i=>i.ParentId);
        var tree=new List<Draft>{root};
        for(int i=0;i<tree.Count;i++)tree.AddRange(children[tree[i].Id]);
        var reviewed=input.Parts??[];
        if(reviewed.Count!=tree.Count-1 || tree.Skip(1).Any(d=>!reviewed.TryGetValue(Draft.Code(d.Id),out var revision)
              || revision!=Convert.ToHexString(d.Revision) || d.Ownership!=root.Ownership || d.TrashedUtc!=root.TrashedUtc))
            return Results.Conflict("Installed parts changed. Refresh and confirm the entire assembly first.");

        if(input.Action=="List" && tree.Any(d=>CollectionRules.IsComponent(d.Collection)))
            return Results.BadRequest("Remove electronic stock before listing this assembly.");
        var now=DateTime.UtcNow;
        var action=input.Action switch {
            "Trash"=>"Moved to trash", "Restore"=>"Restored from trash to "+root.Ownership,
            "List"=>"Listed for sale", "Unlist"=>"Removed sale listing",
            "Owned"=>"Returned to inventory from "+root.Ownership, _=>input.Action
        };
        var note=string.IsNullOrWhiteSpace(input.Note)?"":" · "+input.Note.Trim();
        foreach(var item in tree){
            var details=Details.Parse(item.Details);
            if(listing||details.ListedOn!=null)
                item.Details=(details with {ListedOn=input.Action=="List"?date:null}).Encode();
            if(input.Action=="Trash")item.TrashedUtc=now;
            else if(input.Action=="Restore")item.TrashedUtc=null;
            else if(!listing){item.Ownership=input.Action;item.StatusDate=date;}
            var relation=item==root?"":$" with {Draft.Code(root.Id)}";
            Inventory.Log(db,item.Id,$"{action}{relation} on {date:yyyy-MM-dd}"+note);
        }
        try{await db.SaveChangesAsync();}
        catch(DbUpdateConcurrencyException){return Inventory.Stale();}
        await tx.CommitAsync();
        return HttpMethods.IsDelete(req.Method)?Results.NoContent():Results.Ok(root.Summary());
    }
}
