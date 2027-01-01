using Microsoft.EntityFrameworkCore;

// A saved dropdown value is the field on its items. The preview identifies
// exactly which versions the owner agreed to change, including linked copies.
public sealed record ChoiceEdit(string Kind,string ItemType,string Field,string Value,string Replacement,
    Dictionary<string,string> Versions)
{
    public static async Task<IResult> Apply(ChoiceEdit edit,Catalog db)
    {
        var limit=edit.Kind switch {"location"=>100,"manufacturer"=>90,"spec"=>300,_=>0};
        if(limit==0 || edit.Replacement==null || edit.Replacement.Length>limit ||
           edit.Replacement.Any(char.IsControl) || string.IsNullOrWhiteSpace(edit.Value) || edit.Value.Length>limit ||
           edit.Versions is not {Count:>0} || edit.ItemType is not {Length:<=80} || edit.Field==null ||
           (edit.Kind=="spec" ? string.IsNullOrWhiteSpace(edit.ItemType) || !Details.ValidSpecKey(edit.Field)
                              : edit.ItemType!="" || edit.Field!=""))
            return Results.BadRequest("Choose a saved field and a valid replacement.");
        var next=edit.Replacement.Trim();
        if(next==edit.Value)return Results.BadRequest("Enter a different value.");
        var query=db.Drafts.AsQueryable();
        if(edit.Kind=="spec")query=query.Where(d=>d.ItemType==edit.ItemType);
        var rows=await query.ToListAsync();
        var linked=new Dictionary<Guid,int>();
        var count=0;
        var label=edit.Kind=="spec"?edit.Field:edit.Kind;
        foreach(var row in rows){
            var details=Details.Parse(row.Details);
            var current=edit.Kind switch {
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
                if(edit.Kind=="manufacturer")details=details with {Manufacturer=next};
                else if(next=="")details.Specs.Remove(edit.Field);
                else details.Specs[edit.Field]=next;
                if(row.ModelId is Guid id){
                    var model=await db.SharedModels.FindAsync(id);
                    if(model==null)return Inventory.Stale();
                    if(!linked.ContainsKey(id))model.Definition=SharedModel.Signature(details);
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
        return Results.Ok(new {count});
    }
}
