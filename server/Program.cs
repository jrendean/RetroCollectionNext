using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Http.Features;

if(args is ["catalog-name"] or ["upgrade-catalog",_] or ["init-catalog",_,_]){
    var config=new ConfigurationBuilder().AddEnvironmentVariables().Build();
    var selected=OwnerCatalog.Configured(config);
    if(args[0]=="catalog-name")Console.WriteLine(selected.Name);
    else await Provision.Apply(args[1],args.Length==3?Guid.Parse(args[2]):null,selected.Name);
    return;
}
await using var app = await Program.Create(WebApplication.CreateBuilder(args));
await app.RunAsync();

public partial class Program
{
    public static async Task<WebApplication> Create(WebApplicationBuilder builder)
    {
        var local=Access.IsLocalTrial(builder);
        var sandbox=local ? builder.Configuration["LocalSandbox"]??"" : "";
        var certificate=Access.Listen(builder,local) as System.Security.Cryptography.X509Certificates.X509Certificate2;
        var photos=builder.Configuration.GetConnectionString("photos")
            ?? throw new InvalidOperationException("Start the photo service through Aspire.");
        var trial=local?new PhotoStore(photos,true,builder.Configuration,sandbox):null;
        var sql = new SqlConnectionStringBuilder(builder.Configuration.GetConnectionString("Catalog")
            ?? throw new InvalidOperationException("Start through the Aspire host."));
        if(sandbox.Length>0)CatalogImport.Configure(sandbox,builder.Configuration,sql,trial!);
        if(!local){
            if(!sql.DataSource.Split(',')[0].EndsWith(".database.windows.net",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Azure SQL endpoint required.");
            sql.Authentication=SqlAuthenticationMethod.ActiveDirectoryManagedIdentity;
            sql.UserID=builder.Configuration["AZURE_CLIENT_ID"]??"";
            sql.Remove("Password");
            sql.Encrypt=SqlConnectionEncryptOption.Mandatory;
            sql.TrustServerCertificate=false;
            // The free serverless database can take a minute to resume. Retry connection opens only.
            sql.ConnectTimeout=80;
            sql.ConnectRetryCount=12;
            sql.ConnectRetryInterval=5;
        }
        builder.Services.AddHttpContextAccessor();
        if(local){
            builder.Services.AddDbContext<Catalog>(options=>options.UseSqlServer(sql.ConnectionString));
            builder.Services.AddSingleton(trial!);
        }else{
            // The configured owner is pinned at startup. Only the validated session
            // supplies each request's SQL database and private photo container.
            var owner=OwnerCatalog.Configured(builder.Configuration);
            var template=sql.ConnectionString;
            var photoService=PhotoStore.Cloud(photos,builder.Configuration);
            builder.Services.AddScoped(sp=>{
                var principal=sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User;
                return OwnerCatalog.Authorize(principal,owner)
                    ?? throw new UnauthorizedAccessException("Catalog owner required.");
            });
            builder.Services.AddDbContext<Catalog>((sp,opt)=>
                opt.UseSqlServer(sp.GetRequiredService<OwnerCatalog>().Connection(template)));
            builder.Services.AddScoped(sp=>new PhotoStore(photoService,sp.GetRequiredService<OwnerCatalog>()));
        }
        builder.Services.AddSingleton(new ResearchProvider(builder.Configuration,local));
        builder.Services.AddSingleton<Research>();
        BoardLookup.Register(builder.Services);
        builder.Services.AddHttpClient("research",c=>{
            c.Timeout=TimeSpan.FromSeconds(60); c.MaxResponseContentBufferSize=512*1024;
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
          .RemoveAllLoggers();
        builder.Services.Configure<FormOptions>(o=>{
            o.MultipartBodyLengthLimit=20L*1024*1024;
            o.ValueLengthLimit=1024*1024;
            o.ValueCountLimit=80;
        });
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command",LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics",LogLevel.Warning);
        var app=builder.Build();
        if(certificate!=null)app.Lifetime.ApplicationStopped.Register(certificate.Dispose);
        if(local){
            using var scope=app.Services.CreateScope();
            var db=scope.ServiceProvider.GetRequiredService<Catalog>();
            await db.Initialize();
            await trial!.Initialize(db,sandbox.Length==0);
        }else{
            // Startup may verify the pinned store, but must never provision a cloud catalog.
            var configured=OwnerCatalog.Configured(builder.Configuration);
            await using var db=new Catalog(new DbContextOptionsBuilder<Catalog>()
                .UseSqlServer(configured.Connection(sql.ConnectionString)).Options);
            if(await db.Database.SqlQueryRaw<int>("SELECT Version AS [Value] FROM dbo.CatalogVersions WHERE Version=1").SingleAsync()!=1)
                throw new InvalidOperationException("Apply the catalog schema before the app starts.");
            await new PhotoStore(PhotoStore.Cloud(photos,builder.Configuration),configured).CheckPrivate();
            await ItemConditions.EnsureLists(db);
        }
        app.Use(async(ctx,next)=>{
            // Allow for escaping HTML in JSON while bounding the body before model binding.
            if(ctx.Request.Path.StartsWithSegments("/api/boards")&&
               ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limit)
                limit.MaxRequestBodySize=2*1024*1024;
            try{await next();}
            catch(BadHttpRequestException ex) when(!ctx.Response.HasStarted){ctx.Response.StatusCode=ex.StatusCode;}
            catch(InvalidDataException) when(!ctx.Response.HasStarted){ctx.Response.StatusCode=400;await ctx.Response.WriteAsync("Invalid upload.");}
            catch(Exception e) when(!ctx.Response.HasStarted){
                app.Logger.LogError("Request failed: {Kind}, {Trace}",e.GetType().Name,ctx.TraceIdentifier);
                ctx.Response.StatusCode=500;
            }
        });
        Access.Protect(app,certificate);
        Inventory.Map(app);
        app.MapGet("/api/choices",async (Catalog db)=>await db.DropdownValues.AsNoTracking().OrderBy(x=>x.Value)
            .Select(x=>new {x.Kind,x.ItemType,x.Field,x.Value,version=Convert.ToHexString(x.Revision)}).ToListAsync());
        app.MapPost("/api/boards/lookup",(BoardRequest input,BoardLookup lookup,CancellationToken token)=>lookup.Fetch(input,token));
        app.MapPost("/api/choices",ChoiceEdit.Apply);
        SharedModel.Map(app);
        Lifecycle.Map(app);
        app.Services.GetRequiredService<Research>().Map(app);
        if(sandbox.Length>0)CatalogImport.Map(app,trial!,sandbox);
        app.MapGet("/api/access",(HttpContext ctx)=>new {
            local,canExport=CatalogExport.Allowed(ctx,local),sandbox,
            ownerName=local?null:Catalog.Actor(ctx),rememberedUntil=local?null:Access.RememberedUntil(ctx)
        });
        app.MapGet("/api/export",(HttpContext ctx,Catalog db,PhotoStore storage)=>CatalogExport.Download(ctx,db,storage,local));
        app.MapGet("/api/items",async (Catalog db)=>{
            var results=await db.Drafts.AsNoTracking().OrderByDescending(x=>x.Id).ToListAsync();
            return results.Select(x=>x.Summary());
        });
        app.MapPost("/api/items",(HttpRequest req,Catalog db,PhotoStore storage)=>Capture.Save(req,db,storage));
        // Preserve the camera trial API for already open devices.
        app.MapGet("/api/drafts",async (Catalog db,bool inventory=false,bool all=false)=>{
            var items=await db.Drafts.AsNoTracking().Where(d=>all||d.InInventory==inventory)
                .OrderByDescending(d=>d.Id).ToListAsync();
            return items.Select(d=>d.Summary());
        });
        app.MapPost("/api/drafts",(HttpRequest req,Catalog db,PhotoStore storage)=>Capture.Save(req,db,storage));
        app.MapPut("/api/items/RC-{id:int}/photos",(int id,HttpRequest req,Catalog db,PhotoStore storage)=>Capture.EditPhotos(id,req,db,storage));
        app.MapPost("/api/items/RC-{id:int}/inventory",async (int id,Catalog db,HttpContext context)=>{
            var item=await db.Drafts.SingleOrDefaultAsync(d=>d.Id==id);
            if (item==null) return Results.NotFound();
            if(item.InInventory)return Results.Ok(item.Summary());
            if(context.Request.Headers.IfMatch.Count>0 && context.Request.Headers.IfMatch.ToString()!= "\""+Convert.ToHexString(item.Revision)+"\"")return Results.Conflict("Refresh the changed draft first.");
            item.InInventory=true;
            Inventory.Log(db,id,"Added to inventory.");
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) {return Results.Conflict("The item changed. Refresh before adding it to inventory.");}
            return Results.Ok(item.Summary());
        });
        app.MapGet("/api/thumbnails/{id:guid}/{file}",async (Guid id,string file,Catalog db,PhotoStore storage,CancellationToken cancel)=>{
            // A storage key alone never grants access, even to an already rendered preview.
            var photos=await db.Drafts.IgnoreQueryFilters().Where(d=>d.RequestId==id).Select(d=>d.Photos).SingleOrDefaultAsync(cancel);
            if(photos==null||!photos.Split(',').Contains(file)||!Capture.Formats.ContainsKey(Path.GetExtension(file)))
                return Results.NotFound();
            return await storage.Thumbnail(id,file,cancel);
        });
        app.MapGet("/api/photos/{id:guid}/{file}",async (Guid id,string file,Catalog db,PhotoStore storage,HttpRequest req)=>{
            var photos=await db.Drafts.IgnoreQueryFilters().Where(d=>d.RequestId==id).Select(d=>d.Photos).SingleOrDefaultAsync();
            if(photos==null||!photos.Split(',').Contains(file)||!Capture.Formats.TryGetValue(Path.GetExtension(file),out var mime))
                return Results.NotFound();
            if(req.Query["view"]=="jpeg"&&Path.GetExtension(file) is ".heic" or ".heif")
                return await storage.Display(id,file,req.HttpContext.RequestAborted);
            return await storage.Read(id,file,mime,app.Logger);
        });
        // Cloud requests reach this endpoint only after the owner's cookie is verified.
        app.MapGet("/catalog",(IWebHostEnvironment env)=>
            Results.Stream(env.WebRootFileProvider.GetFileInfo("index.html").CreateReadStream(),"text/html; charset=utf-8"));
        app.UseDefaultFiles();
        app.UseStaticFiles();

        return app;
    }
}
