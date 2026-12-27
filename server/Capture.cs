using Microsoft.EntityFrameworkCore;

public static class Capture
{
    // Keep phone originals outside wwwroot. Only serve known image formats from saved drafts.
    public static readonly Dictionary<string,string> Formats = new() {
        [".jpg"]="image/jpeg", [".png"]="image/png", [".webp"]="image/webp",
        [".heic"]="image/heic", [".heif"]="image/heif", [".avif"]="image/avif"
    };
    internal static string? Extension(byte[] h)
    {
        if (h.AsSpan().StartsWith(new byte[]{255,216,255})) return ".jpg";
        if (h.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})) return ".png";
        if(h.Length<12)return null;
        if (h.AsSpan(0,4).SequenceEqual("RIFF"u8) && h.AsSpan(8,4).SequenceEqual("WEBP"u8)) return ".webp";
        if (!h.AsSpan(4,4).SequenceEqual("ftyp"u8)) return null;
        return System.Text.Encoding.ASCII.GetString(h,8,4) switch {
            "heic" or "heix" or "hevc" or "hevx" => ".heic",
            "mif1" or "msf1" => ".heif", "avif" => ".avif", _ => null
        };
    }

    public static async Task<IResult> Save(HttpRequest request, Catalog db, PhotoStore storage)
    {
        if (!request.HasFormContentType) return Results.BadRequest();
        var form = await request.ReadFormAsync();
        if (!Guid.TryParse(form["requestId"], out var key)||key==Guid.Empty) return Results.BadRequest();
        var prior = await db.Drafts.SingleOrDefaultAsync(d=>d.RequestId==key);
        if (prior != null) return Results.Ok(prior.Summary());
        Details? details;
        try {
            details=form.ContainsKey("details") ? Details.Parse(form["details"].ToString()) : new Details();
        } catch (System.Text.Json.JsonException) {
            return Results.BadRequest("Invalid item details.");
        }
        if(details==null||details.ListedOn!=null||!details.Valid(form["collection"].ToString()))return Results.BadRequest("Check the item fields, quantities and HTTPS references.");
        var draft = new Draft {
            InInventory=true, Details=details.Encode(),
            RequestId=key, Collection=form["collection"].ToString().Trim(),
            ItemType=form["itemType"].ToString().Trim(), Location=form["location"].ToString().Trim(),
            Notes=form["notes"].ToString().Trim(), Photos=""
        };
        if (form.Files.Count>8) return Results.BadRequest("Choose up to eight photos.");
        if (draft.Collection.Length is 0 or >60 || draft.ItemType.Length>80 ||
            draft.Location.Length>100 || draft.Notes.Length>1200)
            return Results.BadRequest("Please check the length of the item fields.");
        if (!CollectionRules.Compatible(draft.Collection,draft.ItemType))
            return Results.BadRequest(CollectionRules.Mismatch);
        if (details.Title.Trim().Length==0 && details.Model.Trim().Length==0 && details.Manufacturer.Trim().Length==0 && details.PartNumber.Trim().Length==0 && form.Files.Count==0 && string.IsNullOrWhiteSpace(draft.ItemType) && string.IsNullOrWhiteSpace(draft.Notes))
            return Results.BadRequest("Enter a name, type, marking or note, or add a photo.");
        var used=form["acceptedRuns"].Select(v=>Guid.TryParse(v,out var id)?id:Guid.Empty).ToArray();
        if(used.Length>40||used.Contains(Guid.Empty))return Results.BadRequest("Check research references.");
        if(form.ContainsKey("sharedId")){
            if(!Guid.TryParse(form["sharedId"],out var sharedId))return Results.BadRequest("Choose a shared model.");
            var link=new ModelLink(sharedId,form["modelVersion"].ToString());
            if(await SharedModel.Apply(db,draft,link,details) is IResult error)return error;
        }
        await Research.Link(db,draft,used);
        return await SavePhotos(db,storage,draft,form.Files,[],creating:true);
    }

    public static async Task<IResult> EditPhotos(int id, HttpRequest request, Catalog db, PhotoStore storage)
    {
        if (!request.HasFormContentType) return Results.BadRequest();
        var form = await request.ReadFormAsync();
        var item = await db.Drafts.SingleOrDefaultAsync(d=>d.Id==id);
        if (item == null) return Results.NotFound();
        if (form["version"]!=item.PhotoVersion()) return Changed();

        var original = item.PhotoFiles();
        var removed = form["remove"].ToArray();
        if (removed.Any(file=>!original.Contains(file))) return Results.BadRequest("Unknown photo.");
        if (removed.Length==0 && form.Files.Count==0) return Results.Ok(item.Summary());
        var keep = original.Where(file=>!removed.Contains(file)).ToArray();
        return await SavePhotos(db,storage,item,form.Files,keep,creating:false);
    }

    private static IResult Changed() => Results.Conflict(
        "These photos changed on another device. Cancel and refresh the list before editing again.");

    private static async Task<IResult> SavePhotos(Catalog db, PhotoStore storage, Draft draft,
        IFormFileCollection photos, string[] keep, bool creating)
    {
        if (keep.Length+photos.Count>8 || photos.Any(f=>f.Length is <12 or >20971520))
            return Results.BadRequest("Use up to eight photos, up to 20 MB each.");
        var key = draft.RequestId;
        var removed = draft.PhotoFiles().Except(keep).ToArray();
        long total = photos.Sum(p=>p.Length);
        if (photos.Count>0) {
            foreach (var file in keep) total += await storage.Size(key,file);
            if (total>100L*1024*1024) return Results.BadRequest("Keep the photos under 100 MB in total.");
        }
        var written = new List<string>();
        try {
            foreach (var photo in photos) {
                await using var input = photo.OpenReadStream();
                var header = new byte[12];
                await input.ReadExactlyAsync(header);
                var ext = Extension(header);
                if (ext == null) return Results.BadRequest("Choose JPEG, PNG, HEIC, HEIF, AVIF or WebP.");
                var filename = Guid.NewGuid().ToString("N")+ext;
                input.Position = 0;
                written.Add(filename);
                await storage.Write(key,filename,input);
            }
            draft.Photos=string.Join(',',keep.Concat(written));
            if (creating) db.Add(draft);
            else Inventory.Log(db,draft.Id,$"Photos: added {written.Count}, removed {removed.Length}.");
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { return Changed(); }
            catch (DbUpdateException) when (creating) {
                var existing = await db.Drafts.AsNoTracking().SingleOrDefaultAsync(d=>d.RequestId==key);
                if (existing == null) throw;
                return Results.Ok(existing.Summary());
            }
            // Only remove old originals after SQL has committed the replacement list.
            written.Clear();
            foreach (var file in removed) await storage.Discard(key,file);
            return Results.Ok(draft.Summary());
        }
        finally {
            foreach (var file in written) await storage.Discard(key,file);
        }
    }
}
