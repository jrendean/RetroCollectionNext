using Microsoft.EntityFrameworkCore;

// The SQL list and its item snapshots change together. The preview identifies
// exactly which versions the owner agreed to change, including linked copies.
public sealed record ChoiceEdit(string Kind,string ItemType,string Field,string Value,string Replacement,
    Dictionary<string,string> Versions,string? OptionVersion=null)
{
    public static async Task<IResult> Apply(ChoiceEdit edit,Catalog db)
    {
        var limit=DropdownValue.Limit(edit.Kind);
        if(limit==0 || edit.Replacement==null || edit.Replacement.Length>limit ||
           edit.Replacement.Any(char.IsControl) || edit.Value==null || edit.Value.Length>limit ||
           edit.Versions==null || edit.ItemType is not {Length:<=80} || edit.Field==null ||
           (edit.Kind=="spec" ? string.IsNullOrWhiteSpace(edit.ItemType) || !Details.ValidSpecKey(edit.Field)
                              : edit.ItemType!="" || edit.Field!=""))
            return Results.BadRequest("Choose a saved field and a valid replacement.");
        var next=edit.Replacement.Trim();
        if(edit is {Kind:"spec",ItemType:"Motherboard",Field:"RAM sockets" or "Expansion slots"} &&
           (next.Length>100||next.Contains('·')||next.Contains(" × ",StringComparison.Ordinal)))
            return Results.BadRequest("Enter a type only. Set counts and sizes on the board.");
        var adding=edit.Value=="";
        var option=new DropdownValue{Kind=edit.Kind,ItemType=edit.ItemType,Field=edit.Field,Value=adding?next:edit.Value};
        if(!option.Valid() || (adding&&(edit.Versions.Count!=0||edit.OptionVersion!=null)))
            return Results.BadRequest("Enter a valid dropdown value.");
        if(edit.Kind=="condition" && next!="" && !ItemConditions.ValidLabel(next))
            return Results.BadRequest("Choose a condition name distinct from a catalog filter.");
        if(next==edit.Value)return Results.BadRequest("Enter a different value.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var options=await db.DropdownValues.Where(x=>x.Kind==edit.Kind&&x.ItemType==edit.ItemType&&x.Field==edit.Field).ToListAsync();
        var original=options.SingleOrDefault(x=>string.Equals(x.Value,edit.Value,StringComparison.OrdinalIgnoreCase));
        var target=options.SingleOrDefault(x=>string.Equals(x.Value,next,StringComparison.OrdinalIgnoreCase));
        if(adding){
            if(target!=null)return Results.Conflict("That value is already in this dropdown.");
            db.DropdownValues.Add(option);
        }else{
            if(original==null||original.Value!=edit.Value ||
               (edit.OptionVersion!=null && edit.OptionVersion!=Convert.ToHexString(original.Revision)) ||
               (edit.OptionVersion==null && edit.Versions.Count==0))return Inventory.Stale();
            if(edit.Kind=="condition"&&next==""&&(edit.Versions.Count>0||options.Count==1))
                return Results.Conflict("Rename or merge a condition in use. Keep at least one condition.");
            if(next=="" || (target!=null&&target!=original))db.DropdownValues.Remove(original);
            else original.Value=next;
        }
        var query=db.Drafts.AsQueryable();
        if(adding)query=query.Where(_=>false);
        if(edit.Kind=="condition")query=query.Where(d=>d.Collection!=CollectionRules.Components);
        if(edit.Kind=="spec")query=query.Where(d=>d.ItemType==edit.ItemType);
        var rows=await query.ToListAsync();
        var linked=new Dictionary<Guid,int>();
        var count=0;
        var label=edit.Kind=="spec"?edit.Field:edit.Kind;
        foreach(var row in rows){
            var details=Details.Parse(row.Details);
            var current=edit.Kind switch {
                "condition"=>details.Condition,
                "spec" when BoardSpecs.RefersTo(details,edit.Field,edit.Value,row.ItemType)=>edit.Value,
                "location"=>row.Location,
                "manufacturer"=>details.Manufacturer,
                _=>row.ItemType==edit.ItemType?details.Specs.GetValueOrDefault(edit.Field):null
            };
            if(!string.Equals(current?.Trim(),edit.Value,StringComparison.OrdinalIgnoreCase))continue;
            if(!edit.Versions.TryGetValue(Draft.Code(row.Id),out var version) ||
               version!=Convert.ToHexString(row.Revision))return Inventory.Stale();
            count++;
            if(edit.Kind=="location"){
                if(row.ParentId!=null)return Results.Conflict("Remove the part before moving it to storage.");
                row.Location=next;
            }
            else{
                if(edit.Kind=="condition"){
                    if(next=="")return Results.Conflict("Merge the condition into another value first.");
                    details=details with {Condition=next};
                }
                else if(edit.Kind=="manufacturer")details=details with {Manufacturer=next};
                else if(BoardSpecs.RefersTo(details,edit.Field,edit.Value,row.ItemType)){
                    if(!BoardSpecs.Replace(details,edit.Field,edit.Value,next))
                        return Results.Conflict("Edit the individual layout first. A row would exceed its length limit.");
                }
                else if(next=="")details.Specs.Remove(edit.Field);
                else details.Specs[edit.Field]=next;
                if(edit.Kind!="condition"&&row.ModelId is Guid id&&
                   !(edit.Kind=="spec"&&SharedModel.Configured(row.ItemType,edit.Field))){
                    var model=await db.SharedModels.FindAsync(id);
                    if(model==null)return Inventory.Stale();
                    if(!linked.ContainsKey(id))model.Definition=SharedModel.Signature(details,row.ItemType);
                    linked[id]=linked.GetValueOrDefault(id)+1;
                }
                row.Details=details.Encode();
            }
            Inventory.Log(db,row.Id,next==""?$"Cleared {label}: {edit.Value}.":$"Changed {label} from {edit.Value} to {next}.");
        }
        if(count!=edit.Versions.Count)return Inventory.Stale();
        foreach(var (id,copies) in linked){
            if(await db.Drafts.IgnoreQueryFilters().CountAsync(d=>d.ModelId==id)!=copies)
                return Results.Conflict("A shared model also has archived copies. Restore them or unlink the active copies first.");
        }
        try{await db.SaveChangesAsync();}
        catch(DbUpdateConcurrencyException){return Inventory.Stale();}
        catch(DbUpdateException ex) when(ex.InnerException is Microsoft.Data.SqlClient.SqlException {Number:2601 or 2627}){
            return Results.Conflict("That value already exists. Refresh the dropdown.");
        }
        await tx.CommitAsync();
        return Results.Ok(new {count});
    }
}
