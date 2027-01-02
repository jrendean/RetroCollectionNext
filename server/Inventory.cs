using Microsoft.EntityFrameworkCore;

public record EditRecord(string Collection,string ItemType,string Location,string Notes,Details Details,Guid[]? AcceptedRuns=null,ModelLink? Shared=null);
public record Move(string? Parent,string Slot,string Location);
public record ServiceNote(string Text);
public record BuildRequest(Guid Key,string Title,string Collection,string Location,Dictionary<string,string> Components);

public static class Inventory
{
    static bool Text(string? value,int max) => value!=null && value.Length<=max && !value.Contains('\0');
    internal static bool Fresh(HttpRequest req,Draft row) =>
        req.Headers.IfMatch.ToString()==$"\"{Convert.ToHexString(row.Revision)}\"";

    public static void Map(WebApplication app)
    {
        var items = app.MapGroup("/api/items/RC-{id:int}");
        app.MapPost("/api/systems",Assemble);
        items.MapGet("",async (int id,Catalog db) =>
            await db.Drafts.AsNoTracking().SingleOrDefaultAsync(d=>d.Id==id) is Draft d
                ? Results.Ok(d.Summary()) : Results.NotFound());
        items.MapPut("",Edit);
        items.MapDelete("",Lifecycle.Trash);
        items.MapPost("/move",Transfer);
        items.MapGet("/metadata",Metadata);
        items.MapGet("/history",async (int id,Catalog db)=>
            await db.Movements.AsNoTracking().Where(m=>m.ItemId==id).OrderByDescending(m=>m.Id)
                .Select(m=>new {m.CreatedUtc,m.Description,m.Actor}).ToListAsync());
        items.MapPost("/history",async (int id,ServiceNote note,Catalog db)=>{
            if (!Text(note.Text,1200)||string.IsNullOrWhiteSpace(note.Text)) return Results.BadRequest("Enter a test or maintenance note.");
            if (!await db.Drafts.IgnoreQueryFilters().AnyAsync(x=>x.Id==id)) return Results.NotFound();
            Log(db,id,"Service: "+note.Text.Trim());
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    static async Task<IResult> Metadata(int id,Catalog db)
    {
        var item=await db.Drafts.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(i=>i.Id==id);
        if(item==null)return Results.NotFound();
        var latest=await db.Movements.AsNoTracking().Where(m=>m.ItemId==id)
            .OrderByDescending(m=>m.CreatedUtc).ThenByDescending(m=>m.Id)
            .Select(m=>new {m.CreatedUtc,m.Actor}).FirstOrDefaultAsync();
        var time=item.ModifiedUtc;
        var actor=item.ModifiedBy;
        if(latest!=null && (time==null||latest.CreatedUtc>time)){
            time=latest.CreatedUtc;
            actor=latest.Actor;
        }
        var runs=await db.ResearchRuns.AsNoTracking().Where(r=>r.ItemId==id)
            .Select(r=>new {r.Mode,r.Outcome,r.AppliedUtc,r.CreatedUtc}).ToListAsync();
        var live=runs.Where(r=>r.Mode!="Simulation").ToList();
        return Results.Ok(new {
            item.CreatedUtc,item.CreatedBy,modifiedUtc=time,modifiedBy=actor,
            completed=live.Count(r=>r.Outcome=="Completed"),failed=live.Count(r=>r.Outcome=="Failed"),
            simulated=runs.Count-live.Count,lastAppliedUtc=live.Max(r=>r.AppliedUtc)
        });
    }

    public static void Log(Catalog db,int id,string description) =>
        db.Movements.Add(new Movement{ ItemId=id,Description=description });

    static async Task<IResult> Edit(int id,EditRecord input,Catalog db,HttpRequest req)
    {
        var row=await db.Drafts.FindAsync(id);
        if(row==null)return Results.NotFound();
        if(!Fresh(req,row))return Stale();
        if(!Text(input.Collection,60)||string.IsNullOrWhiteSpace(input.Collection)||
            !Text(input.ItemType,80)||!Text(input.Location,100)||!Text(input.Notes,1200)||
            input.Details==null||!input.Details.Valid(input.Collection))
            return Results.BadRequest("Check the item fields, quantities and HTTPS references.");
        if(!CollectionRules.Compatible(input.Collection,input.ItemType))
            return Results.BadRequest(CollectionRules.Mismatch);
        if(row.ParentId!=null && input.Location.Trim()!=row.Location)
            return Results.BadRequest("Remove the part before moving it to storage.");
        if(input.Details.Quantity!=1 && (row.ParentId!=null||await db.Drafts.AnyAsync(d=>d.ParentId==id)))
            return Results.BadRequest("Track installed components and assemblies individually.");
        // A type correction can introduce a second board without moving a part.
        var newType=input.ItemType.Trim();
        bool checkAssembly=(!IsBoard(row.ItemType)&&IsBoard(newType))||(!IsSystem(row.ItemType)&&IsSystem(newType));
        await using var tx=checkAssembly?await db.Database.BeginTransactionAsync():null;
        if(checkAssembly){
            var rows=await db.Drafts.FromSqlRaw("SELECT * FROM dbo.Drafts WITH (UPDLOCK,HOLDLOCK) WHERE InInventory=1")
                .ToDictionaryAsync(d=>d.Id);
            if(!rows.ContainsKey(id))return Stale();
            row.ItemType=newType;
            if(CheckSystem(row,null,rows) is string problem)return Results.Conflict(problem);
        }
        var old=row.EditableFields().Details;
        if(!BoardSpecs.Valid(input.ItemType,input.Details.Specs) ||
           !await ItemConditions.Allowed(db,input.Collection,input.Details.Condition,old.Condition))
            return Results.BadRequest("Check the board rows and select a condition from Manage dropdowns.");
        if(input.Details.ListedOn!=old.ListedOn)
            return Results.BadRequest("Change the listing through catalog status.");
        if(old.ReviewReason!=input.Details.ReviewReason)
            Log(db,id,input.Details.ReviewReason==null?"Marked reviewed.":"Flagged for review.");
        var location=row.Location;
        row.Collection=input.Collection.Trim();
        row.ItemType=newType;
        row.Location=input.Location.Trim();
        row.Notes=input.Notes.Trim();
        if(await SharedModel.Apply(db,row,input.Shared,input.Details) is IResult issue)return issue;
        row.Details=input.Details.Encode();
        if(!db.Entry(row).Properties.Any(p=>p.IsModified))return Results.Ok(row.Summary());
        if(row.Location!=location)Log(db,id,$"Moved from {Place(location)} to {Place(row.Location)}.");
        if(old.Quantity!=input.Details.Quantity)
            Log(db,id,$"Quantity changed from {old.Quantity} to {input.Details.Quantity}.");
        if(old.Condition!=input.Details.Condition)
            Log(db,id,$"Condition changed from {old.Condition} to {input.Details.Condition}.");
        if(input.AcceptedRuns is {Length:>40})return Results.BadRequest("Check research references.");
        await Research.Link(db,row,input.AcceptedRuns);
        Log(db,id,"Updated catalog details.");
        var result=await Commit(db,row);
        if(tx!=null&&result is IStatusCodeHttpResult { StatusCode:200 })await tx.CommitAsync();
        return result;
    }

    const string BoardLimit="A system can have only one motherboard. Remove the current board before installing another.";
    static bool IsBoard(string type)=>type.Trim().Equals("Motherboard",StringComparison.OrdinalIgnoreCase);
    static bool IsSystem(string type)=>type.Trim().Equals("Computer",StringComparison.OrdinalIgnoreCase);

    // A board travels with its assembly. Include every descendant, even when
    // only the loose assembly's ID appears in the build or installation request.
    static bool MultipleBoards(IEnumerable<Draft> items,IEnumerable<Draft> roots)
    {
        var children=items.ToLookup(d=>d.ParentId);
        var pending=new Stack<Draft>(roots);
        var seen=new HashSet<int>();
        var boards=0;
        while(pending.TryPop(out var row)){
            if(!seen.Add(row.Id))continue;
            if(IsBoard(row.ItemType)&&++boards>1)return true;
            foreach(var child in children[row.Id])pending.Push(child);
        }
        return false;
    }

    static string? CheckSystem(Draft parent,Draft? part,IReadOnlyDictionary<int,Draft> items)
    {
        for(Draft? current=parent;current!=null;current=current.ParentId is int next?items[next]:null){
            if(IsSystem(current.ItemType)&&MultipleBoards(items.Values,part==null?[current]:[current,part]))
                return BoardLimit;
        }
        return null;
    }

    static string Place(string value) => string.IsNullOrWhiteSpace(value)?"unspecified location":value;
    internal static IResult Stale()=>Results.Conflict("Another device changed this item. Refresh before saving.");

    public static string? CheckMove(Draft part,Draft? parent,string slot,IReadOnlyDictionary<int,Draft> items)
    {
        if(!part.InInventory || parent is {InInventory:false})return "Only inventory items can be installed or removed.";
        var partInfo=Details.Parse(part.Details);
        var hostInfo=parent==null?null:Details.Parse(parent.Details);
        if(partInfo.ListedOn!=null || hostInfo?.ListedOn!=null)
            return "Remove the listing before changing installed parts.";
        if(partInfo.Quantity!=1 || hostInfo is { Quantity:not 1 })
            return "Track a single physical item before installation.";
        if(parent==null)return part.ParentId==null?"This part is already loose.":null;
        if(part.ParentId!=null)return "Remove this part first.";
        if(IsSystem(parent.ItemType) &&
           !CollectionRules.SystemPart(parent.Collection,part.Collection,part.ItemType))
            return "Choose a hardware part from this system's collection.";
        var seen=new HashSet<int>{part.Id};
        for(Draft? current=parent;current!=null;current=current.ParentId is int next?items[next]:null)
            if(!seen.Add(current.Id))return "An item cannot contain itself or an ancestor.";
        if(CheckSystem(parent,part,items) is string problem)return problem;
        if(slot.Length>0 && items.Values.Any(r=>r.ParentId==parent.Id &&
            string.Equals(slot,r.Slot,StringComparison.OrdinalIgnoreCase)))return "This slot is occupied.";
        return null;
    }

    static async Task<IResult> Transfer(int id,Move move,HttpRequest req,Catalog db)
    {
        if(!Text(move.Slot,64)||!Text(move.Location,100))return Results.BadRequest("Check the slot and location.");
        // Lock the small, single-owner assembly graph for the cycle check and the move.
        await using var tx=await db.Database.BeginTransactionAsync();
        var rows=await db.Drafts.FromSqlRaw("SELECT * FROM dbo.Drafts WITH (UPDLOCK,HOLDLOCK) WHERE InInventory=1")
            .ToDictionaryAsync(x=>x.Id);
        if(!rows.TryGetValue(id,out var item))return Results.NotFound();
        if(!Fresh(req,item))return Stale();
        Draft? parent=null;
        if(move.Parent!=null){
            parent=rows.Values.SingleOrDefault(x=>Draft.Code(x.Id)==move.Parent);
            if(parent==null)return Results.BadRequest("Choose a saved inventory item.");
        }
        var slot=move.Slot.Trim();
        var problem=CheckMove(item,parent,slot,rows);
        if(problem!=null)return Results.Conflict(problem);
        if(parent==null){
            var prior=rows[item.ParentId!.Value];
            var from=Draft.Code(prior.Id)+(item.Slot==null?"":" · "+item.Slot);
            item.Location=move.Location.Trim();
            Log(db,id,$"Removed from {from} to {Place(item.Location)}.");
            Log(db,prior.Id,$"Removed {Draft.Code(id)} to {Place(item.Location)}.");
        }else{
            var where=Draft.Code(parent.Id)+(slot.Length==0?"":" · "+slot);
            Log(db,id,$"Installed in {where} from {Place(item.Location)}.");
            Log(db,parent.Id,$"Installed {Draft.Code(id)}"+(slot.Length==0?".":" in "+slot+"."));
            item.Location="";
        }
        item.ParentId=parent?.Id;
        item.Slot=parent==null||slot.Length==0?null:slot;
        var response=await Commit(db,item);
        if(response is IStatusCodeHttpResult { StatusCode:200 })await tx.CommitAsync();
        return response;
    }

    static async Task<IResult> Assemble(BuildRequest build,Catalog db)
    {
        if(!Text(build.Title,150)||string.IsNullOrWhiteSpace(build.Title)||!Text(build.Location,100)
            ||!Text(build.Collection,60)||string.IsNullOrWhiteSpace(build.Collection)||build.Key==Guid.Empty
            ||build.Components is not {Count:>0 and <=100})return Results.BadRequest("Name the system and choose its parts.");
        if(!CollectionRules.Compatible(build.Collection,"Computer"))
            return Results.BadRequest(CollectionRules.Mismatch);
        await using var tx=await db.Database.BeginTransactionAsync();
        var rows=await db.Drafts.FromSqlRaw("SELECT * FROM dbo.Drafts WITH (UPDLOCK,HOLDLOCK)")
            .ToDictionaryAsync(x=>Draft.Code(x.Id));
        var prior=rows.Values.SingleOrDefault(x=>x.RequestId==build.Key);
        if(prior!=null)return Results.Ok(prior.Summary());
        foreach(var (code,version) in build.Components){
            if(!rows.TryGetValue(code,out var part)||!part.InInventory||part.ParentId!=null||
                !CollectionRules.SystemPart(build.Collection,part.Collection,part.ItemType)||
                Convert.ToHexString(part.Revision)!=version||Details.Parse(part.Details) is not {Quantity:1,ListedOn:null})
                return Results.Conflict("A selected part changed. Refresh available parts.");
        }
        if(MultipleBoards(rows.Values,build.Components.Keys.Select(code=>rows[code])))
            return Results.Conflict(BoardLimit);
        var host=new Draft { RequestId=build.Key,InInventory=true,Location=build.Location.Trim(),
            Notes="",ItemType="Computer",Collection=build.Collection.Trim(),Photos="",
            Details=new Details{ Title=build.Title.Trim() }.Encode() };
        db.Add(host);
        await db.SaveChangesAsync();
        foreach(var code in build.Components.Keys){
            var part=rows[code];
            part.ParentId=host.Id;
            Log(db,part.Id,$"Installed in {Draft.Code(host.Id)} from {Place(part.Location)}.");
            part.Location="";
            Log(db,host.Id,$"Installed {code} during assembly.");
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.Ok(host.Summary());
    }

    static async Task<IResult> Commit(Catalog db,Draft row)
    {
        try {await db.SaveChangesAsync();}
        catch(DbUpdateConcurrencyException){return Stale();}
        return Results.Ok(row.Summary());
    }
}
