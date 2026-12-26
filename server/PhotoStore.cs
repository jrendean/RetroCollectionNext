using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;

public sealed class PhotoStore
{
    private readonly BlobContainerClient container;

    public PhotoStore(string connection, bool local, IConfiguration config)
    {
        var options = new BlobClientOptions(BlobClientOptions.ServiceVersion.V2024_11_04);
        if (local) container = new BlobContainerClient(connection, "originals",options);
        else {
            if (!Uri.TryCreate(connection,UriKind.Absolute,out var endpoint) || endpoint.Scheme!="https" ||
                endpoint.Query.Length!=0 || endpoint.UserInfo.Length!=0 ||
                !endpoint.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Production needs the Azure Blob service URI.");
            container = new BlobServiceClient(endpoint,
                Access.Identity(config),options)
                .GetBlobContainerClient("originals");
        }
    }

    private BlobClient Blob(Guid id, string file) => container.GetBlobClient($"{id:N}/{file}");

    public async Task<long> Size(Guid id,string file) =>
        (await Blob(id,file).GetPropertiesAsync()).Value.ContentLength;

    public async Task Initialize(Catalog db, bool local)
    {
        await container.CreateIfNotExistsAsync(PublicAccessType.None);
        if (!local) return;
        // Import only catalogued files from the earlier local trial. Keep the originals intact.
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RetroCollectionNext","photos");
        if (!Directory.Exists(root)) return;
        var rows = await db.Drafts.AsNoTracking().Select(x=>new { x.RequestId,x.Photos }).ToListAsync();
        var catalogued=rows.ToDictionary(r=>r.RequestId,
            r=>r.Photos.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal));
        foreach(var (id,path) in LocalOriginals(root,catalogued)){
            var file=Path.GetFileName(path);
            if(await Blob(id,file).ExistsAsync()) continue;
            await using var source=File.OpenRead(path);
            await Write(id,file,source);
        }
    }

    // A legacy catalog can select an existing file by name. Only the filesystem supplies paths.
    public static IEnumerable<(Guid Id,string Path)> LocalOriginals(
        string root,IReadOnlyDictionary<Guid,HashSet<string>> catalogued)
    {
        var options=new EnumerationOptions { RecurseSubdirectories=false, AttributesToSkip=FileAttributes.ReparsePoint };
        foreach(var folder in Directory.EnumerateDirectories(root,"*",options)){
            if(!Guid.TryParseExact(Path.GetFileName(folder),"N",out var id) ||
                !catalogued.TryGetValue(id,out var files))continue;
            foreach(var path in Directory.EnumerateFiles(folder,"*",options)){
                if(files.Contains(Path.GetFileName(path)) && Capture.Formats.ContainsKey(Path.GetExtension(path)))
                    yield return (id,path);
            }
        }
    }

    public Task Write(Guid id, string file, Stream data) =>
        Blob(id,file).UploadAsync(data,new BlobUploadOptions {
            Conditions=new BlobRequestConditions { IfNoneMatch=ETag.All },
            HttpHeaders=new BlobHttpHeaders { ContentType=Capture.Formats[Path.GetExtension(file)] }
        });

    public async Task<IResult> Read(Guid id,string file,string mime,ILogger logger)
    {
        try {
            var stream=await Blob(id,file).OpenReadAsync();
            return Results.Stream(stream,mime,enableRangeProcessing:true);
        }
        catch(RequestFailedException e) when(e.Status==404) {
            logger.LogWarning("Original unavailable for draft {Id}",id);
            return Results.NotFound();
        }
    }

    public async Task Discard(Guid id,string file)
    {
        try { await Blob(id,file).DeleteIfExistsAsync(); }
        catch(RequestFailedException ex) {
            // SQL remains the access boundary. A cleanup failure must not turn a saved edit into a retry.
            System.Diagnostics.Trace.TraceWarning("Unreferenced original pending cleanup for {0}: {1}",id,ex.Status);
        }
    }
}
