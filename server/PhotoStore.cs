using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;

public sealed partial class PhotoStore
{
    private readonly BlobContainerClient container;

    public PhotoStore(string connection, bool local, IConfiguration config,string sandbox="")
    {
        if(!local)throw new InvalidOperationException("Use an owner-scoped store for hosted originals.");
        container=new BlobContainerClient(connection,sandbox==""?"originals":"sandbox-"+sandbox,Options());
    }

    internal static BlobClientOptions Options()=>new(BlobClientOptions.ServiceVersion.V2024_11_04);

    internal static BlobServiceClient Cloud(string connection,IConfiguration config)
    {
        if(!Uri.TryCreate(connection,UriKind.Absolute,out var endpoint)||endpoint.Scheme!="https"||
           endpoint.Query.Length!=0||endpoint.UserInfo.Length!=0||endpoint.AbsolutePath!="/"||
           endpoint.Fragment.Length!=0||!endpoint.IsDefaultPort||
           !endpoint.Host.EndsWith(".blob.core.windows.net",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Production needs the Azure Blob service URI.");
        return new BlobServiceClient(endpoint,Access.Identity(config),Options());
    }

    internal PhotoStore(BlobServiceClient service,OwnerCatalog owner)
    {
        container=service.GetBlobContainerClient(owner.Name);
    }

    internal async Task CheckPrivate()
    {
        var result=await container.GetPropertiesAsync();
        if(result.Value.PublicAccess!=PublicAccessType.None)
            throw new InvalidOperationException("The catalog container must be private.");
    }

    internal BlobContainerClient Originals => container;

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
        // A redirected local application-data directory must not enable imports from another account.
        var profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if(!Path.IsPathFullyQualified(profile)||!Path.IsPathFullyQualified(root))return;
        var allowed=Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile))+Path.DirectorySeparatorChar;
        root=Path.GetFullPath(root);
        if(!root.StartsWith(allowed,StringComparison.Ordinal)||!Directory.Exists(root))return;
        var relative=Path.GetRelativePath(profile,root);
        foreach(var segment in relative.Split(Path.DirectorySeparatorChar)){
            profile=Path.Combine(profile,Path.GetFileName(segment));
            if((File.GetAttributes(profile)&FileAttributes.ReparsePoint)!=0)return;
        }
        var rows = await db.Drafts.AsNoTracking().Select(x=>new { x.RequestId,x.Photos }).ToListAsync();
        var catalogued=rows.ToDictionary(r=>r.RequestId,
            r=>r.Photos.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal));
        foreach(var (id,path) in LocalOriginals(root,catalogued)){
            if(!Path.GetFullPath(path).StartsWith(root+Path.DirectorySeparatorChar,StringComparison.Ordinal))continue;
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
        var directory=new DirectoryInfo(root);
        if((directory.Attributes&FileAttributes.ReparsePoint)!=0)yield break;
        foreach(var folder in directory.EnumerateDirectories("*",options)){
            if(!Guid.TryParseExact(folder.Name,"N",out var id) ||
                !catalogued.TryGetValue(id,out var files))continue;
            foreach(var photo in folder.EnumerateFiles("*",options)){
                if(files.Contains(photo.Name) && Capture.Formats.ContainsKey(photo.Extension))
                    yield return (id,photo.FullName);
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
        try {
            await Blob(id,file).DeleteIfExistsAsync();
            await Small(id,file).DeleteIfExistsAsync();
        }
        catch(RequestFailedException ex) {
            // SQL remains the access boundary. A cleanup failure must not turn a saved edit into a retry.
            System.Diagnostics.Trace.TraceWarning("Unreferenced original pending cleanup for {0}: {1}",id,ex.Status);
        }
    }
}
