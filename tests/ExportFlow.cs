using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

internal static class ExportFlow
{
    // BrowserTests has already verified both services are disposable emulators.
    internal static async Task<byte[]> Verify(IServiceProvider services)
    {
        await using var scope=services.CreateAsyncScope();
        var source=new SqlConnectionStringBuilder(scope.ServiceProvider.GetRequiredService<Catalog>().Database.GetConnectionString()) {
            InitialCatalog="Export_"+Guid.NewGuid().ToString("N")
        };
        await using var db=new Catalog(new DbContextOptionsBuilder<Catalog>().UseSqlServer(source.ConnectionString).Options);
        await db.Initialize();
        var preset=await db.DropdownValues.FirstAsync(x=>x.Kind=="manufacturer");
        const string custom="Synthetic option for restore";
        preset.Value=custom;
        await db.SaveChangesAsync();
        await db.Initialize();
        Assert.True(await db.DropdownValues.AnyAsync(x=>x.Value==custom));
        var store=services.GetRequiredService<PhotoStore>();
        var context=new DefaultHttpContext { RequestServices=scope.ServiceProvider };
        context.Connection.RemoteIpAddress=IPAddress.Parse("192.168.1.10");
        var denied=await CatalogExport.Download(context,db,store,true);
        Assert.Equal(403,Assert.IsAssignableFrom<IStatusCodeHttpResult>(denied).StatusCode);
        context.Connection.RemoteIpAddress=IPAddress.Loopback;
        await using var bytes=new MemoryStream();
        context.Response.Body=bytes;
        var parent=new Draft {
            RequestId=Guid.NewGuid(),Collection="PC",ItemType="Motherboard",Location="Shelf",
            Notes="O'Brien ’ 東京\n'); DROP TABLE dbo.Drafts; -- "+new string('x',5000),
            CreatedBy="Initial owner",ModifiedBy="Restorer",ModifiedUtc=DateTime.UtcNow,
            Photos="front.png",InInventory=true
        };
        var model=new SharedModel{ItemType=parent.ItemType,Definition=new Details{Model="Vintage"}.Encode()};
        parent.Details=model.Definition;
        parent.ModelId=model.Id;
        db.SharedModels.Add(model);
        db.Drafts.Add(parent);
        await db.SaveChangesAsync();
        var incomplete=await CatalogExport.Download(context,db,store,true);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(incomplete).StatusCode);
        byte[] data=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLgAAAABJRU5ErkJggg==");
        await store.Write(parent.RequestId,"front.png",new MemoryStream(data));
        // Generated derivatives must not become originals or invalidate restores.
        await store.Originals.GetBlobClient($"{PhotoStore.PreviewFolder}{parent.RequestId:N}/front.png.jpg")
            .UploadAsync(BinaryData.FromBytes(data));
        await store.Write(parent.RequestId,"nested/back.png",new MemoryStream(data));
        var child=new Draft {
            RequestId=Guid.NewGuid(),Collection="PC",ItemType="CPU",Location="",
            Notes="",Photos="",ParentId=parent.Id,Slot="CPU 1",Details="""{"title":"Chip"}""",InInventory=true
        };
        db.Drafts.Add(child);
        var archived=new Draft {
            RequestId=Guid.NewGuid(),InInventory=true,Collection=parent.Collection,ItemType=parent.ItemType,
            Location="Previous shelf",Notes="Returned original",Photos="",Details=parent.Details,
            ModelId=model.Id,Ownership="Sold",StatusDate=new DateOnly(2024,6,12),TrashedUtc=DateTime.UtcNow
        };
        db.Add(archived);
        await db.SaveChangesAsync();
        var move=new Movement {ItemId=child.Id,Actor="Inventory owner",Description="Installed on board"};
        var run=new ResearchRun {Id=Guid.NewGuid(),ItemId=child.Id,Mode="Simulation",Outcome="Completed",AppliedUtc=DateTime.UtcNow,InputTokens=12,OutputTokens=4};
        db.Movements.Add(move);
        db.ResearchRuns.Add(run);
        await db.SaveChangesAsync();

        var result=await CatalogExport.Download(context,db,store,true);
        await result.ExecuteAsync(context);
        Assert.Equal("application/zip",context.Response.ContentType);
        Assert.Contains("no-store",context.Response.Headers.CacheControl.ToString());
        bytes.Position=0;
        using var archive=new ZipArchive(bytes);
        async Task<string> Read(string path){
            using var reader=new StreamReader(archive.GetEntry(path)!.Open());
            return await reader.ReadToEndAsync();
        }
        using var catalog=JsonDocument.Parse(await Read("catalog.json"));
        using var manifest=JsonDocument.Parse(await Read("photos.json"));
        Assert.Equal(await db.Drafts.IgnoreQueryFilters().CountAsync(),catalog.RootElement.GetProperty("Drafts").GetArrayLength());
        Assert.Equal(await db.Movements.CountAsync(),catalog.RootElement.GetProperty("Movements").GetArrayLength());
        Assert.Equal(await db.ResearchRuns.CountAsync(),catalog.RootElement.GetProperty("ResearchRuns").GetArrayLength());
        Assert.Contains(catalog.RootElement.GetProperty("DropdownValues").EnumerateArray(),x=>x.GetProperty("Value").GetString()==custom);
        Assert.Equal(1,catalog.RootElement.GetProperty("CatalogVersions").GetArrayLength());
        Assert.Equal(archive.Entries.Count-4,manifest.RootElement.GetArrayLength());
        Assert.Contains("restore.sql",await Read("README.txt"));
        foreach(var file in new[]{"front.png","nested/back.png"}){
            await using var input=archive.GetEntry($"originals/{parent.RequestId:N}/{file}")!.Open();
            using var copy=new MemoryStream();
            await input.CopyToAsync(copy);
            Assert.Equal(data,copy.ToArray());
        }

        var target=new SqlConnectionStringBuilder(db.Database.GetConnectionString()) {
            InitialCatalog="Restore_"+Guid.NewGuid().ToString("N")
        };
        await using var restored=new Catalog(new DbContextOptionsBuilder<Catalog>().UseSqlServer(target.ConnectionString).Options);
        await restored.Database.GetService<IRelationalDatabaseCreator>().CreateAsync();
        await restored.Database.OpenConnectionAsync();
        await using var command=restored.Database.GetDbConnection().CreateCommand();
        command.CommandText=await Read("restore.sql");
        await command.ExecuteNonQueryAsync();
        Assert.Equal(51000,(await Assert.ThrowsAsync<SqlException>(()=>command.ExecuteNonQueryAsync())).Number);
        await restored.Initialize();
        Assert.Equal(await db.Drafts.CountAsync(),await restored.Drafts.CountAsync());
        Assert.Equal(await db.Movements.CountAsync(),await restored.Movements.CountAsync());
        Assert.Equal(await db.ResearchRuns.CountAsync(),await restored.ResearchRuns.CountAsync());
        var board=await restored.Drafts.SingleAsync(d=>d.Id==parent.Id);
        Assert.Equal(parent.Notes,board.Notes);
        Assert.Equal(parent.RequestId,board.RequestId);
        Assert.Equal(model.Id,board.ModelId);
        var recovered=await restored.Drafts.IgnoreQueryFilters().SingleAsync(d=>d.Id==archived.Id);
        Assert.Equal(archived.StatusDate,recovered.StatusDate);
        Assert.Equal(archived.TrashedUtc,recovered.TrashedUtc);
        Assert.Equal(model.Id,recovered.ModelId);
        Assert.Equal("Sold",recovered.Ownership);
        Assert.Equal(model.Definition,(await restored.SharedModels.SingleAsync()).Definition);
        Assert.Equal(parent.Photos,board.Photos);
        Assert.Equal(parent.CreatedUtc,board.CreatedUtc);
        Assert.Equal("Initial owner",board.CreatedBy);
        Assert.Equal(parent.ModifiedUtc,board.ModifiedUtc);
        Assert.Equal("Restorer",board.ModifiedBy);
        Assert.Equal("Inventory owner",(await restored.Movements.SingleAsync()).Actor);
        Assert.Equal(run.AppliedUtc,(await restored.ResearchRuns.SingleAsync()).AppliedUtc);
        var cpu=await restored.Drafts.SingleAsync(d=>d.Id==child.Id);
        Assert.Equal(board.Id,cpu.ParentId);
        Assert.Equal(child.Slot,cpu.Slot);
        Assert.Equal(child.Details,cpu.Details);
        Assert.Equal(move.Description,(await restored.Movements.SingleAsync(m=>m.Id==move.Id)).Description);
        Assert.Equal(run.InputTokens,(await restored.ResearchRuns.SingleAsync(r=>r.Id==run.Id)).InputTokens);
        // Rehearse upgrading a populated version 3 restore in the disposable SQL instance.
        Assert.StartsWith("Restore_",restored.Database.GetDbConnection().Database);
        // Before removing columns, the synthetic pilot represents these records as owned.
        Assert.Equal(3,await restored.Drafts.IgnoreQueryFilters().CountAsync());
        await restored.Database.ExecuteSqlRawAsync("""
            ALTER TABLE dbo.Drafts DROP COLUMN CreatedBy,ModifiedBy,ModifiedUtc;
            ALTER TABLE dbo.Movements DROP COLUMN Actor;
            ALTER TABLE dbo.ResearchRuns DROP COLUMN PendingKey,AppliedUtc;
            ALTER TABLE dbo.Drafts DROP CONSTRAINT CK_Ownership;
            DECLARE @df sysname=OBJECT_NAME((SELECT default_object_id FROM sys.columns WHERE object_id=OBJECT_ID('dbo.Drafts') AND name='Ownership'));
            DECLARE @drop nvarchar(400)=N'ALTER TABLE dbo.Drafts DROP CONSTRAINT '+QUOTENAME(@df);
            EXEC(@drop);
            DECLARE @fk sysname=(SELECT name FROM sys.foreign_keys WHERE referenced_object_id=OBJECT_ID('dbo.SharedModels'));
            SET @drop=N'ALTER TABLE dbo.Drafts DROP CONSTRAINT '+QUOTENAME(@fk);
            EXEC(@drop);
            DROP INDEX IX_Drafts_ModelId ON dbo.Drafts;
            ALTER TABLE dbo.Drafts DROP COLUMN ModelId,Ownership,StatusDate,TrashedUtc;
            DROP TABLE dbo.DropdownValues;
            DROP TABLE dbo.SharedModels;
            DELETE FROM dbo.CatalogVersions WHERE Version=1;
            INSERT dbo.CatalogVersions(Version) VALUES(2),(3);
            """);
        restored.ChangeTracker.Clear();
        await restored.Initialize();
        await restored.Initialize();
        var previous=await restored.Drafts.SingleAsync(x=>x.Id==parent.Id);
        Assert.Equal(parent.CreatedUtc,previous.CreatedUtc);
        Assert.Equal(parent.Notes,previous.Notes);
        Assert.Null(previous.CreatedBy);
        Assert.Null(previous.ModifiedUtc);
        Assert.True(await restored.DropdownValues.AnyAsync(x=>x.Value=="Shelf"));
        Assert.Equal(3,await restored.Drafts.CountAsync());
        Assert.Equal(parent.Id,(await restored.Drafts.SingleAsync(x=>x.Id==child.Id)).ParentId);
        Assert.Equal(1,await restored.Database.SqlQueryRaw<int>("SELECT Version AS [Value] FROM dbo.CatalogVersions").CountAsync());

        // Rehearse signed-in edits after a restore. The owner comes from the trusted
        // request principal and the original creator on the legacy item remains unknown.
        var user=new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim("name","Test owner")],"Test"));
        var http=new HttpContextAccessor {HttpContext=new DefaultHttpContext {User=user}};
        try{
            await using var online=new Catalog(new DbContextOptionsBuilder<Catalog>()
                .UseSqlServer(restored.Database.GetDbConnection()).Options,http);
            var existing=await online.Drafts.SingleAsync(r=>r.Id==parent.Id);
            existing.Notes="Owner edit";
            var copy=new Draft {
                RequestId=Guid.NewGuid(),InInventory=true,Collection="PC",ItemType="CPU",
                Location="",Notes="",Photos="",CreatedBy="Spoofed",CreatedUtc=DateTime.UnixEpoch
            };
            online.Add(copy);
            var now=DateTime.UtcNow;
            await online.SaveChangesAsync();
            Assert.Equal("Test owner",copy.CreatedBy);
            Assert.True(copy.CreatedUtc>=now);
            Assert.Null(existing.CreatedBy);
            Assert.Equal("Test owner",existing.ModifiedBy);
            Assert.True(existing.ModifiedUtc>=now);
            var touched=existing.ModifiedUtc;
            await online.SaveChangesAsync();
            Assert.Equal(touched,existing.ModifiedUtc);
        }finally{http.HttpContext=null;}

        // An invalid SQL attachment proves that the local restore only consumes JSON and photos.
        using var browserFixture=new MemoryStream();
        bytes.Position=0;
        await bytes.CopyToAsync(browserFixture);
        using(var edited=new ZipArchive(browserFixture,ZipArchiveMode.Update,leaveOpen:true)){
            var script=edited.GetEntry("restore.sql")!;
            await using var output=await script.OpenAsync();
            output.SetLength(0);
            await output.WriteAsync("THROW 51009, 'This script must not be run.', 1;"u8.ToArray());
            // An incompressible ignored entry exercises disk buffering even with tiny test photos.
            await output.WriteAsync(System.Security.Cryptography.RandomNumberGenerator.GetBytes(150000));
        }
        return browserFixture.ToArray();
    }

    // First release ZIPs lack the optional integrity hash. Keep their manifest contract executable.
    internal static byte[] EarlierBackup(byte[] current)
    {
        using var bytes=new MemoryStream();
        bytes.Write(current);
        using(var archive=new ZipArchive(bytes,ZipArchiveMode.Update,leaveOpen:true)){
            var json=archive.GetEntry("catalog.json")!;
            using(var catalog=json.Open()){
                var original=System.Text.Json.Nodes.JsonNode.Parse(catalog)!;
                original.AsObject().Remove("DropdownValues");
                original.AsObject().Remove("SharedModels");
                original["Drafts"]!.AsArray().RemoveAt(2);
                original["CatalogVersions"]![0]!["Version"]=2;
                original["CatalogVersions"]!.AsArray().Add(new {Version=3,AppliedUtc=DateTime.UtcNow});
                foreach(var draft in original["Drafts"]!.AsArray()){
                    foreach(var prop in new[]{"CreatedBy","ModifiedBy","ModifiedUtc","Ownership","ModelId","StatusDate","TrashedUtc"})draft!.AsObject().Remove(prop);
                }
                foreach(var movement in original["Movements"]!.AsArray())movement!.AsObject().Remove("Actor");
                foreach(var run in original["ResearchRuns"]!.AsArray()){
                    run!.AsObject().Remove("PendingKey");
                    run.AsObject().Remove("AppliedUtc");
                }
                catalog.SetLength(0);
                catalog.Position=0;
                JsonSerializer.Serialize(catalog,original);
            }
            var entry=archive.GetEntry("photos.json")!;
            using var stream=entry.Open();
            using var files=JsonDocument.Parse(stream);
            var legacy=files.RootElement.EnumerateArray().Select(p=>new {
                Name=p.GetProperty("Name").GetString(),
                ContentType=p.GetProperty("ContentType").GetString(),
                ContentLength=p.GetProperty("ContentLength").GetInt64()
            }).ToArray();
            stream.SetLength(0);
            stream.Position=0;
            JsonSerializer.Serialize(stream,legacy);
        }
        return bytes.ToArray();
    }

    internal static async Task CheckSandbox(IServiceProvider services,bool legacy=false)
    {
        await using var scope=services.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<Catalog>();
        var store=scope.ServiceProvider.GetRequiredService<PhotoStore>();
        Assert.StartsWith("Sandbox_",db.Database.GetDbConnection().Database);
        Assert.Equal(2,await db.Drafts.CountAsync());
        Assert.Equal(legacy?2:3,await db.Drafts.IgnoreQueryFilters().CountAsync());
        if(!legacy){
            var recovered=await db.Drafts.IgnoreQueryFilters().SingleAsync(d=>d.TrashedUtc!=null);
            Assert.Equal("Sold",recovered.Ownership);
            Assert.Equal(new DateOnly(2024,6,12),recovered.StatusDate);
            Assert.Equal((await db.SharedModels.SingleAsync()).Id,recovered.ModelId);
        }
        var board=await db.Drafts.SingleAsync(x=>x.ParentId==null);
        Assert.Contains("DROP TABLE",board.Notes);
        Assert.Equal(!legacy,board.ModelId.HasValue);
        Assert.Equal(!legacy,await db.DropdownValues.AnyAsync(x=>x.Value=="Synthetic option for restore"));
        Assert.True(await db.DropdownValues.AnyAsync(x=>x.Kind=="location"&&x.Value=="Shelf"));
        Assert.Equal(legacy?0:1,await db.SharedModels.CountAsync());
        Assert.Equal(legacy?null:"Initial owner",board.CreatedBy);
        Assert.Equal(legacy?null:"Restorer",board.ModifiedBy);
        Assert.Equal(legacy?null:"Inventory owner",(await db.Movements.SingleAsync()).Actor);
        Assert.Equal(!legacy,(await db.ResearchRuns.SingleAsync()).AppliedUtc.HasValue);
        var cpu=await db.Drafts.SingleAsync(x=>x.ParentId==board.Id);
        Assert.Equal("CPU 1",cpu.Slot);
        Assert.Equal(cpu.Id,(await db.Movements.SingleAsync()).ItemId);
        Assert.Equal(12,(await db.ResearchRuns.SingleAsync()).InputTokens);
        foreach(var name in new[]{"front.png","nested/back.png"})
            Assert.Equal(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLgAAAABJRU5ErkJggg==").Length,await store.Size(board.RequestId,name));
        Assert.Equal(1,await db.Database.SqlQueryRaw<int>("SELECT Version AS [Value] FROM dbo.CatalogVersions").CountAsync());
    }
}
