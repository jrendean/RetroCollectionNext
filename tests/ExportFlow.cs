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
            Photos="front.png",InInventory=true
        };
        db.Drafts.Add(parent);
        await db.SaveChangesAsync();
        var incomplete=await CatalogExport.Download(context,db,store,true);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(incomplete).StatusCode);
        byte[] data=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLgAAAABJRU5ErkJggg==");
        await store.Write(parent.RequestId,"front.png",new MemoryStream(data));
        await store.Write(parent.RequestId,"nested/back.png",new MemoryStream(data));
        var child=new Draft {
            RequestId=Guid.NewGuid(),Collection="PC",ItemType="CPU",Location="",
            Notes="",Photos="",ParentId=parent.Id,Slot="CPU 1",Details="""{"title":"Chip"}""",InInventory=true
        };
        db.Drafts.Add(child);
        await db.SaveChangesAsync();
        var move=new Movement {ItemId=child.Id,Description="Installed on board"};
        var run=new ResearchRun {Id=Guid.NewGuid(),ItemId=child.Id,Mode="Simulation",Outcome="Completed",InputTokens=12,OutputTokens=4};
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
        Assert.Equal(await db.Drafts.CountAsync(),catalog.RootElement.GetProperty("Drafts").GetArrayLength());
        Assert.Equal(await db.Movements.CountAsync(),catalog.RootElement.GetProperty("Movements").GetArrayLength());
        Assert.Equal(await db.ResearchRuns.CountAsync(),catalog.RootElement.GetProperty("ResearchRuns").GetArrayLength());
        Assert.Equal(2,catalog.RootElement.GetProperty("CatalogVersions").GetArrayLength());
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
        Assert.Equal(parent.Photos,board.Photos);
        Assert.Equal(parent.CreatedUtc,board.CreatedUtc);
        var cpu=await restored.Drafts.SingleAsync(d=>d.Id==child.Id);
        Assert.Equal(board.Id,cpu.ParentId);
        Assert.Equal(child.Slot,cpu.Slot);
        Assert.Equal(child.Details,cpu.Details);
        Assert.Equal(move.Description,(await restored.Movements.SingleAsync(m=>m.Id==move.Id)).Description);
        Assert.Equal(run.InputTokens,(await restored.ResearchRuns.SingleAsync(r=>r.Id==run.Id)).InputTokens);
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

    internal static async Task CheckSandbox(IServiceProvider services)
    {
        await using var scope=services.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<Catalog>();
        var store=scope.ServiceProvider.GetRequiredService<PhotoStore>();
        Assert.StartsWith("Sandbox_",db.Database.GetDbConnection().Database);
        Assert.Equal(2,await db.Drafts.CountAsync());
        var board=await db.Drafts.SingleAsync(x=>x.ParentId==null);
        Assert.Contains("DROP TABLE",board.Notes);
        var cpu=await db.Drafts.SingleAsync(x=>x.ParentId==board.Id);
        Assert.Equal("CPU 1",cpu.Slot);
        Assert.Equal(cpu.Id,(await db.Movements.SingleAsync()).ItemId);
        Assert.Equal(12,(await db.ResearchRuns.SingleAsync()).InputTokens);
        foreach(var name in new[]{"front.png","nested/back.png"})
            Assert.Equal(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLgAAAABJRU5ErkJggg==").Length,await store.Size(board.RequestId,name));
        Assert.Equal(2,await db.Database.SqlQueryRaw<int>("SELECT Version AS [Value] FROM dbo.CatalogVersions").CountAsync());
    }
}
