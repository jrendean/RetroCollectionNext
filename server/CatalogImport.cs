using System.Data;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Azure;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

// Only registered for a named, loopback-only Development sandbox.
public static class CatalogImport
{
    private const long MaxZip=16L*1024*1024*1024;
    private const int MaxCatalog=64*1024*1024;
    private const int MaxPhoto=20*1024*1024;
    private static readonly JsonSerializerOptions Strict=new() {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false, RespectNullableAnnotations=true, RespectRequiredConstructorParameters=true
    };

    public static void Configure(string name,IConfiguration config,SqlConnectionStringBuilder sql,PhotoStore storage)
    {
        var host=sql.DataSource.ToLowerInvariant().Split(',')[0];
        var blob=storage.Originals.Uri;
        if(name.Length is <1 or >32 || !char.IsAsciiLetterOrDigit(name[0]) ||
           name.Any(ch=>!char.IsAsciiLetterOrDigit(ch)&&ch!='-') || name!=name.ToLowerInvariant() || name.EndsWith('-') || name.Contains("--") ||
           config["LanAddress"]!="127.0.0.1" || config.GetValue<bool>("Research:Enabled") ||
           host is not ("localhost" or "127.0.0.1" or "tcp:localhost" or "tcp:127.0.0.1") ||
           !blob.IsLoopback || blob.Scheme!="http" || storage.Originals.Name!="sandbox-"+name)
            throw new InvalidOperationException("Use a named sandbox on loopback with Aspire SQL, Azurite and research disabled.");
        sql.InitialCatalog="Sandbox_"+name;
    }

    public static void Map(WebApplication app,PhotoStore store,string name)
    {
        var gate=new SemaphoreSlim(1,1);
        app.MapPost("/api/import",async (HttpContext ctx,Catalog db)=>{
            var req=ctx.Request;
            if(!CatalogExport.Allowed(ctx,true)||req.Headers["X-Sandbox"]!=name ||
               req.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site")
                return Results.StatusCode(403);
            if(req.ContentType!="application/zip" || req.ContentLength is null or <=0 or >MaxZip)
                return Results.BadRequest("Choose a RetroCollection ZIP up to 16 GiB.");
            if(!await gate.WaitAsync(0))return Results.Conflict("An import is running. Wait for it to finish.");
            try{
                var limit=ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
                if(limit is { IsReadOnly:false })limit.MaxRequestBodySize=MaxZip;
                // ZIP needs random access. ASP.NET owns the spill file and removes it at request end.
                req.EnableBuffering(bufferThreshold:128*1024,bufferLimit:MaxZip);
                await req.Body.CopyToAsync(Stream.Null,ctx.RequestAborted);
                req.Body.Position=0;
                return await Restore(req.Body,db,store,ctx.RequestAborted);
            }catch(Exception ex) when(ex is InvalidOperationException or InvalidDataException or JsonException or EndOfStreamException or SqlException){
                return Results.BadRequest("The ZIP is incomplete, damaged or incompatible. Choose an intact RetroCollection export.");
            }catch(RequestFailedException){
                return Results.Conflict("Could not save the photos. Check Azurite and use a fresh sandbox if files remain.");
            }finally{gate.Release();}
        });
    }

    private sealed record Snapshot(DateTime ExportedUtc,Draft[] Drafts,Movement[] Movements,
        ResearchRun[] ResearchRuns,CatalogExport.CatalogVersion[] CatalogVersions,SharedModel[]? SharedModels=null,DropdownValue[]? DropdownValues=null);
    private sealed record Photo(string Name,string ContentType,long ContentLength,string? Sha256=null);

    private static async Task<T> Read<T>(ZipArchiveEntry entry,int limit,CancellationToken cancel)
    {
        if(entry.Length>limit)throw new InvalidDataException();
        await using var input=await entry.OpenAsync(cancel);
        var bytes=new byte[checked((int)entry.Length)];
        await input.ReadExactlyAsync(bytes,cancel);
        if(await input.ReadAsync(new byte[1],cancel)!=0)throw new InvalidDataException();
        return JsonSerializer.Deserialize<T>(bytes,Strict)??throw new InvalidDataException();
    }

    private static void Check([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool valid)
    {
        if(!valid)throw new InvalidDataException();
    }

    private static void Validate(Snapshot data,Photo[] files,ZipArchive archive)
    {
        Check(data.ExportedUtc!=default && data.CatalogVersions.All(v=>v!=null) &&
            data.CatalogVersions.Select(v=>v.Version).Order().ToArray() is [1] or [2,3] or [2,3,4]);
        Check(data.CatalogVersions.Length>1 || data.SharedModels!=null);
        var values=data.DropdownValues??[];
        Check(values.All(v=>v!=null&&v.Valid())&&values.DistinctBy(v=>v.Id).Count()==values.Length&&
            values.DistinctBy(v=>v.Key()).Count()==values.Length);
        var models=new Dictionary<Guid,SharedModel>();
        foreach(var model in data.SharedModels??[]){
            Check(model!=null && model.Id!=Guid.Empty && models.TryAdd(model.Id,model) &&
                model.ItemType is {Length:<=80} && model.Definition!=null && Details.Parse(model.Definition) is { } spec &&
                spec.Valid() && !string.IsNullOrWhiteSpace(spec.Model) && SharedModel.Matches(model,model.ItemType,spec));
        }
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total=0;
        foreach(var file in files){
            Check(file!=null && !string.IsNullOrEmpty(file.Name) && CatalogExport.SafePath(file.Name) &&
                paths.Add(file.Name) && file.ContentLength is >=3 and <=MaxPhoto &&
                archive.GetEntry("originals/"+file.Name)?.Length==file.ContentLength);
            total+=file.ContentLength;
        }
        Check(total<=MaxZip);
        var available=files.Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
        var parents=new Dictionary<int,int?>();
        foreach(var item in data.Drafts){
            Check(item!=null && item.Id>0 && parents.TryAdd(item.Id,item.ParentId) && item.RequestId!=Guid.Empty &&
                item.CreatedBy is null or {Length:<=128} && item.ModifiedBy is null or {Length:<=128} &&
                item.CreatedUtc!=default && item.Collection!=null && item.ItemType!=null && item.Location!=null &&
                item.Notes!=null && item.Photos is {Length:<=500} && item.Slot is null or {Length:<=64} &&
                item.Details!=null && Details.Parse(item.Details) is { Specs:not null } details && details.Valid(item.Collection) &&
                (details.ListedOn==null||item.Ownership=="Owned"));
            Check(Lifecycle.States.Contains(item.Ownership) &&
                (item.ModelId==null || models.TryGetValue(item.ModelId.Value,out var shared) &&
                    SharedModel.Matches(shared,item.ItemType,Details.Parse(item.Details))));
            var names=item.PhotoFiles();
            Check(names.Length<=8 && names.All(n=>!n.Contains('/') && Capture.Formats.ContainsKey(Path.GetExtension(n)) &&
                available.Contains($"{item.RequestId:N}/{n}")));
        }
        var byId=data.Drafts.ToDictionary(i=>i.Id);
        foreach(var item in data.Drafts.Where(i=>i.ParentId!=null)){
            Check(byId.TryGetValue(item.ParentId!.Value,out var host)&&host.Ownership==item.Ownership &&
                host.TrashedUtc==item.TrashedUtc && Details.Parse(host.Details).ListedOn==Details.Parse(item.Details).ListedOn &&
                Details.Parse(host.Details).Quantity==1 && Details.Parse(item.Details).Quantity==1);
        }
        // Reject cycles without recursively walking an untrusted tree.
        var complete=new HashSet<int>();
        foreach(var key in parents.Keys){
            var chain=new HashSet<int>();
            int? id=key;
            while(id.HasValue && !complete.Contains(id.Value)){
                Check(chain.Add(id.Value) && parents.ContainsKey(id.Value));
                id=parents[id.Value];
            }
            complete.UnionWith(chain);
        }
        Check(data.Movements.All(m=>m!=null&&m.Id>0&&m.CreatedUtc!=default&&m.Description is {Length:<=1600}&&m.Actor is null or {Length:<=128}) &&
            data.ResearchRuns.All(r=>r!=null&&r.Id!=Guid.Empty&&r.CreatedUtc!=default&&
                r.Mode is {Length:<=24}&&r.Outcome is {Length:<=24}));
    }

    internal static async Task<IResult> Restore(Stream zip,Catalog db,PhotoStore store,CancellationToken cancel)
    {
        using var archive=new ZipArchive(zip,ZipArchiveMode.Read,leaveOpen:true);
        Check(archive.Entries.Count is >=4 and <=100004 &&
            archive.Entries.Select(e=>e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==archive.Entries.Count);
        var data=await Read<Snapshot>(archive.GetEntry("catalog.json")??throw new InvalidDataException(),MaxCatalog,cancel);
        var files=await Read<Photo[]>(archive.GetEntry("photos.json")??throw new InvalidDataException(),32*1024*1024,cancel);
        Check(archive.Entries.Count==files.Length+4 && archive.GetEntry("restore.sql")!=null && archive.GetEntry("README.txt")!=null);
        Validate(data,files,archive);

        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,cancel);
        if(await db.Drafts.IgnoreQueryFilters().AnyAsync(cancel)||await db.SharedModels.AnyAsync(cancel)||await db.Movements.AnyAsync(cancel)||await db.ResearchRuns.AnyAsync(cancel))
            return Results.Conflict("This sandbox already has records. Start a fresh sandbox to import.");
        await foreach(var _ in store.Originals.GetBlobsAsync(cancellationToken:cancel))
            return Results.Conflict("This sandbox already has photos. Start a fresh sandbox to import.");

        // Bind the parsed values to a fixed command. Never execute restore.sql or use paths from the ZIP on disk.
        const string sql="DELETE FROM dbo.DropdownValues; DELETE FROM dbo.CatalogVersions;\n"+CatalogExport.InsertRows;
        if(data.CatalogVersions.Length>1)
            data=data with { CatalogVersions=[new CatalogExport.CatalogVersion(1,DateTime.UtcNow)] };
        var param=new SqlParameter("@catalog",SqlDbType.NVarChar,-1){Value=JsonSerializer.Serialize(data)};
        await db.Database.ExecuteSqlRawAsync(sql,[param],cancel);
        if(data.DropdownValues==null)await DropdownValue.Populate(db,true);
        else await ItemConditions.Initialize(db);

        var created=new List<(string Name,ETag Tag)>();
        try{
            foreach(var file in files){
                await using var input=await archive.GetEntry("originals/"+file.Name)!.OpenAsync(cancel);
                var bytes=new byte[(int)file.ContentLength];
                await input.ReadExactlyAsync(bytes,cancel);
                Check(await input.ReadAsync(new byte[1],cancel)==0);
                if(file.Sha256!=null)
                    Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))==file.Sha256);
                var ext=Path.GetExtension(file.Name).ToLowerInvariant();
                if(ext==".jpeg")ext=".jpg";
                Check(Capture.Extension(bytes)==ext && (file.ContentType==Capture.Formats[ext] ||
                    file.ContentType=="application/octet-stream"));
                var blob=store.Originals.GetBlobClient(file.Name);
                var result=await blob.UploadAsync(new MemoryStream(bytes),new BlobUploadOptions{
                    Conditions=new BlobRequestConditions {IfNoneMatch=ETag.All},
                    HttpHeaders=new BlobHttpHeaders {ContentType=Capture.Formats[ext]}
                },cancel);
                created.Add((file.Name,result.Value.ETag));
            }
        }catch{
            foreach(var file in created){
                try{await store.Originals.GetBlobClient(file.Name).DeleteIfExistsAsync(
                    conditions:new BlobRequestConditions{IfMatch=file.Tag});}
                catch(RequestFailedException){ /* A nonempty container blocks reuse on retry. */ }
            }
            throw;
        }
        // After commit starts its outcome can be ambiguous. Keep originals on connection loss.
        await tx.CommitAsync(CancellationToken.None);
        return Results.Ok(new {items=data.Drafts.Length,photos=files.Length,
            movements=data.Movements.Length,research=data.ResearchRuns.Length});
    }
}
