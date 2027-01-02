using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;
using Microsoft.EntityFrameworkCore;

public sealed class BrowserTests
{
    [Fact]
    public async Task CatalogWorkflows()
    {
        // Ordinary unit tests can run offline. The release gate also requires browser reports.
        if (Environment.GetEnvironmentVariable("CATALOG_INTEGRATION") != "true") return;
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var sql = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__Catalog"));
        Assert.Contains(sql.DataSource.Split(',')[0], new[] {"localhost","127.0.0.1","tcp:localhost","tcp:127.0.0.1"});
        sql.InitialCatalog = "Checks_" + Guid.NewGuid().ToString("N");
        var photos = Environment.GetEnvironmentVariable("ConnectionStrings__photos") ?? "";
        Assert.True(photos.StartsWith("UseDevelopmentStorage=true",StringComparison.OrdinalIgnoreCase)
            || photos.Contains("BlobEndpoint=http://127.0.0.1:",StringComparison.OrdinalIgnoreCase)
            || photos.Contains("BlobEndpoint=http://localhost:",StringComparison.OrdinalIgnoreCase));
        async Task<WebApplication> Start(string sandbox,string port)
        {
            var builder=WebApplication.CreateBuilder(new WebApplicationOptions{
                ApplicationName=typeof(Program).Assembly.GetName().Name,
                ContentRootPath=Path.Combine(root,"server"), WebRootPath=Path.Combine(root,"work","browser-site"),
                EnvironmentName="Development"
            });
            builder.Configuration["ConnectionStrings:Catalog"]=sql.ConnectionString;
            builder.Configuration["ConnectionStrings:photos"]=photos;
            builder.Configuration["LocalTrial"]="true";
            builder.Configuration["TrialPort"]=port;
            builder.Configuration["LocalSandbox"]=sandbox;
            builder.Configuration["LanAddress"]="127.0.0.1";
            builder.Configuration["Research:Enabled"]="false";
            builder.Logging.ClearProviders();
            var app=await Program.Create(builder);
            // Development static asset manifests can take precedence over an alternate web root.
            app.Environment.WebRootFileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(
                Path.Combine(root,"work","browser-site"));
            await app.StartAsync();
            return app;
        }

        async Task Run(string script,byte[]? zip=null,bool legacy=false){
            var run=new ProcessStartInfo("node"){
                RedirectStandardInput=zip!=null,WorkingDirectory=root, UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true
            };
            run.ArgumentList.Add("web/"+script);
            if(legacy)run.ArgumentList.Add("--legacy");
            run.Environment.Clear();
            foreach(var key in new[]{"PATH","SystemRoot","USERPROFILE","HOME","TMP","TEMP","LOCALAPPDATA","ProgramFiles","ProgramFiles(x86)","CI","PLAYWRIGHT_BROWSERS_PATH"})
                if(Environment.GetEnvironmentVariable(key) is string value)run.Environment[key]=value;
            run.Environment["CATALOG_COVERAGE"]="true";
            using var child=Process.Start(run)!;
            var stdout=child.StandardOutput.ReadToEndAsync();
            var stderr=child.StandardError.ReadToEndAsync();
            if(zip!=null){
                await child.StandardInput.BaseStream.WriteAsync(zip);
                child.StandardInput.Close();
            }
            using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(4));
            try{await child.WaitForExitAsync(limit.Token);}
            finally{if(!child.HasExited)child.Kill(true);}
            Assert.True(child.ExitCode==0,(await stdout)+(await stderr));
        }
        await VerifyCatalogBoundaries(sql.ConnectionString,photos);
        await using var app=await Start("","7744");
        var backup=await ExportFlow.Verify(app.Services);
        await Run("collections-check.cjs");
        await Run("acceptance.cjs");
        await Run("lifecycle-check.cjs");
        await app.StopAsync();
        await ResearchFlow.Verify(sql.ConnectionString);
        await using var sandbox=await Start("restore-"+Guid.NewGuid().ToString("N")[..12],"7745");
        await Run("import-check.cjs",backup);
        await ExportFlow.CheckSandbox(sandbox.Services);
        await sandbox.StopAsync();
        await using var earlier=await Start("restore-"+Guid.NewGuid().ToString("N")[..12],"7745");
        await Run("import-check.cjs",ExportFlow.EarlierBackup(backup),legacy:true);
        await ExportFlow.CheckSandbox(earlier.Services,legacy:true);
        await earlier.StopAsync();
    }

    // Both accounts deliberately have the same numeric record ID and original path.
    // Isolation comes from physical stores, even when a query ignores lifecycle filters.
    private static async Task VerifyCatalogBoundaries(string template,string photos)
    {
        var actors=Enumerable.Range(0,2).Select(_=>OwnerCatalog.Configured(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
                ["Entra:Tenant"]=Guid.NewGuid().ToString(),["Entra:Owner"]=Guid.NewGuid().ToString()
            }).Build())).ToArray();
        var service=new Azure.Storage.Blobs.BlobServiceClient(photos,PhotoStore.Options());
        var key=Guid.NewGuid();
        var sql=new SqlConnectionStringBuilder(template){InitialCatalog=""};
        // Local SQL/Azurite test run only. Keep each generated store for the lifetime of this test.
        foreach(var scope in actors){
            var address=scope.Connection(sql.ConnectionString);
            await using var db=new Catalog(new DbContextOptionsBuilder<Catalog>().UseSqlServer(address).Options);
            await db.Initialize();
            var container=service.GetBlobContainerClient(scope.Name);
            await container.CreateAsync();
            var blob=container.GetBlobClient($"{key:N}/sample.jpg");
            await blob.UploadAsync(BinaryData.FromString(scope.Name));
            var entry=new Draft{ RequestId=key,Collection="PC",ItemType="Part",Location="",Notes="",
                Details=new Details{Title=scope.Name}.Encode(),Photos="sample.jpg",InInventory=true };
            db.Add(entry);
            await db.SaveChangesAsync();
            Assert.Equal(1,entry.Id);
            // Local administrator credentials would otherwise hide missing runtime permissions.
            await using var roleCheck=await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE USER [retro_capture] WITHOUT LOGIN;");
            await db.Database.ExecuteSqlRawAsync(Provision.LibraryAccess);
            await db.Database.ExecuteSqlRawAsync("""
                EXECUTE AS USER='retro_capture';
                IF COALESCE(HAS_PERMS_BY_NAME('dbo.SharedModels','OBJECT','DELETE'),0)<>1
                    THROW 51080,'Runtime cannot delete shared templates',1;
                DELETE FROM dbo.SharedModels WHERE 1=0;
                REVERT;
                """);
            await roleCheck.RollbackAsync();
        }
        foreach(var scope in actors){
            var address=scope.Connection(sql.ConnectionString);
            await using var db=new Catalog(new DbContextOptionsBuilder<Catalog>().UseSqlServer(address).Options);
            var draft=await db.Drafts.IgnoreQueryFilters().SingleAsync();
            Assert.Equal(scope.Name,Details.Parse(draft.Details).Title);
            var photosForUser=new PhotoStore(service,scope);
            await photosForUser.CheckPrivate();
            var data=await photosForUser.Originals.GetBlobClient($"{key:N}/sample.jpg").DownloadContentAsync();
            Assert.Equal(scope.Name,data.Value.Content.ToString());
        }
    }
}
