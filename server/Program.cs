using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Http.Features;

if(args is ["upgrade-catalog",var sqlHost]){
    await Provision.Apply(sqlHost,null);
    return;
}
if(args is ["init-catalog",var endpoint,var principal]){
    await Provision.Apply(endpoint,Guid.Parse(principal));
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
        var storage=new PhotoStore(builder.Configuration.GetConnectionString("photos")
            ?? throw new InvalidOperationException("Start the photo service through Aspire."),local,builder.Configuration,sandbox);
        var sql = new SqlConnectionStringBuilder(builder.Configuration.GetConnectionString("Catalog")
            ?? throw new InvalidOperationException("Start through the Aspire host."));
        if(sandbox.Length>0)CatalogImport.Configure(sandbox,builder.Configuration,sql,storage);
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
        builder.Services.AddDbContext<Catalog>(options=>options.UseSqlServer(sql.ConnectionString));
        builder.Services.AddSingleton(storage);
        builder.Services.AddSingleton(new ResearchProvider(builder.Configuration,local));
        builder.Services.AddSingleton<Research>();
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
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<Catalog>();
            if(local)await db.Initialize();
            else if(await db.Database.SqlQueryRaw<int>("SELECT Version AS [Value] FROM dbo.CatalogVersions WHERE Version=1").SingleAsync()!=1)
                throw new InvalidOperationException("Apply the catalog schema before the app starts.");
            await storage.Initialize(db,local && sandbox.Length==0);
        }
        app.Use(async(ctx,next)=>{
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
        SharedModel.Map(app);
        Lifecycle.Map(app);
        app.Services.GetRequiredService<Research>().Map(app);
        if(sandbox.Length>0)CatalogImport.Map(app,storage,sandbox);
        app.MapGet("/api/access",(HttpContext ctx)=>new {local,canExport=CatalogExport.Allowed(ctx,local),sandbox});
        app.MapGet("/api/export",(HttpContext ctx,Catalog db)=>CatalogExport.Download(ctx,db,storage,local));
        app.MapGet("/api/items",async (Catalog db)=>{
            var results=await db.Drafts.AsNoTracking().OrderByDescending(x=>x.Id).ToListAsync();
            return results.Select(x=>x.Summary());
        });
        app.MapPost("/api/items",(HttpRequest req,Catalog db)=>Capture.Save(req,db,storage));
        // Preserve the camera trial API for already open devices.
        app.MapGet("/api/drafts",async (Catalog db,bool inventory=false,bool all=false)=>{
            var items=await db.Drafts.AsNoTracking().Where(d=>all||d.InInventory==inventory)
                .OrderByDescending(d=>d.Id).ToListAsync();
            return items.Select(d=>d.Summary());
        });
        app.MapPost("/api/drafts",(HttpRequest req,Catalog db)=>Capture.Save(req,db,storage));
        app.MapPut("/api/items/RC-{id:int}/photos",(int id,HttpRequest req,Catalog db)=>Capture.EditPhotos(id,req,db,storage));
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
        app.MapGet("/api/photos/{id:guid}/{file}",async (Guid id,string file,Catalog db)=>{
            var photos=await db.Drafts.IgnoreQueryFilters().Where(d=>d.RequestId==id).Select(d=>d.Photos).SingleOrDefaultAsync();
            if(photos==null||!photos.Split(',').Contains(file)||!Capture.Formats.TryGetValue(Path.GetExtension(file),out var mime))
                return Results.NotFound();
            return await storage.Read(id,file,mime,app.Logger);
        });
        app.UseDefaultFiles();
        app.UseStaticFiles();

        return app;
    }
}
