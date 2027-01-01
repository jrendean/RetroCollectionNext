using System.Data;
using System.IO.Compression;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;

public static class CatalogExport
{
    // A LAN trial permits unauthenticated capture. Never expose a bulk backup to the rest of the LAN.
    internal static bool Allowed(HttpContext context,bool local) =>
        !local || context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);

    internal sealed record CatalogVersion(int Version,DateTime AppliedUtc);

    public static async Task<IResult> Download(HttpContext context,Catalog db,PhotoStore store,bool local)
    {
        if(!Allowed(context,local) || context.Request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site")
            return Results.StatusCode(403);
        var cancel=context.RequestAborted;
        var now=DateTime.UtcNow;
        List<DropdownValue> dropdowns;
        List<SharedModel> models;
        List<Draft> drafts;
        List<Movement> movements;
        List<ResearchRun> research;
        List<CatalogVersion> versions;
        // Release SQL locks before spending time transferring the images.
        await using(var transaction=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,cancel)){
            dropdowns=await db.DropdownValues.AsNoTracking().OrderBy(v=>v.Id).ToListAsync(cancel);
            models=await db.SharedModels.AsNoTracking().OrderBy(m=>m.Id).ToListAsync(cancel);
            drafts=await db.Drafts.IgnoreQueryFilters().AsNoTracking().OrderBy(i=>i.Id).ToListAsync(cancel);
            movements=await db.Movements.AsNoTracking().OrderBy(m=>m.Id).ToListAsync(cancel);
            research=await db.ResearchRuns.AsNoTracking().OrderBy(r=>r.Id).ToListAsync(cancel);
            versions=await db.Database.SqlQueryRaw<CatalogVersion>(
                "SELECT Version,AppliedUtc FROM dbo.CatalogVersions ORDER BY Version").ToListAsync(cancel);
            await transaction.CommitAsync(cancel);
        }

        var files=new List<BlobItem>();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach(var blob in store.Originals.GetBlobsAsync(cancellationToken:cancel)){
            if(blob.Name.StartsWith(PhotoStore.PreviewFolder,StringComparison.Ordinal))continue;
            if(!SafePath(blob.Name)||!paths.Add(blob.Name))
                return Results.Conflict("An original photo path cannot be safely extracted. Check storage before retrying.");
            files.Add(blob);
        }
        var available=files.Select(f=>f.Name).ToHashSet(StringComparer.Ordinal);
        if(drafts.Any(d=>d.PhotoFiles().Any(f=>!available.Contains($"{d.RequestId:N}/{f}"))))
            return Results.Conflict("A saved photo is missing. Check photo storage before exporting.");

        var json=JsonSerializer.Serialize(new {
            ExportedUtc=now,DropdownValues=dropdowns,SharedModels=models,Drafts=drafts,Movements=movements,ResearchRuns=research,CatalogVersions=versions
        });
        var schema=db.Database.GenerateCreateScript();
        context.Response.Headers.CacheControl="private, no-store";
        return Results.Stream(async body=>{
            // ZIP entry trailers may use synchronous writes. A bounded pipe keeps those writes
            // off the HTTP response stream and applies backpressure as each photo is copied.
            var pipe=new Pipe();
            await Task.WhenAll(Produce(),Consume());

            async Task Produce(){
                try{
                    await WriteArchive(pipe.Writer.AsStream(leaveOpen:true));
                    await pipe.Writer.CompleteAsync();
                }catch(Exception failure){
                    context.Abort();
                    await pipe.Writer.CompleteAsync(failure);
                    throw;
                }
            }

            async Task Consume(){
                try{await pipe.Reader.CopyToAsync(body,cancel);}
                finally{await pipe.Reader.CompleteAsync();}
            }
        },"application/zip",$"RetroCollection-{now:yyyyMMdd-HHmmss}Z.zip");

        async Task WriteArchive(Stream body){
            await using var archive=await ZipArchive.CreateAsync(body,ZipArchiveMode.Create,leaveOpen:true,
                entryNameEncoding:Encoding.UTF8,cancellationToken:cancel);
            await Text("catalog.json",json);
            await Text("restore.sql",Restore(schema,json));
            var manifest=new List<object>();
            foreach(var file in files){
                var source=store.Originals.GetBlobClient(file.Name);
                var options=new BlobDownloadOptions { Conditions=new BlobRequestConditions {IfMatch=file.Properties.ETag} };
                var image=(await source.DownloadStreamingAsync(options,cancel)).Value;
                await using var input=image.Content;
                var entry=archive.CreateEntry("originals/"+file.Name,CompressionLevel.NoCompression);
                await using var photo=await entry.OpenAsync(cancel);
                using var hash=SHA256.Create();
                await using var output=new CryptoStream(photo,hash,CryptoStreamMode.Write,leaveOpen:true);
                await input.CopyToAsync(output,cancel);
                await output.FlushFinalBlockAsync(cancel);
                manifest.Add(new {file.Name,image.Details.ContentType,image.Details.ContentLength,
                    Sha256=Convert.ToHexString(hash.Hash!) });
            }
            await Text("photos.json",JsonSerializer.Serialize(manifest));
            await Text("README.txt",$"""
                Private catalog backup, UTC {now:O}
                {drafts.Count} saved rows including archived and trashed items, {movements.Count} history rows, {research.Count} research rows,
                {versions.Count} catalog versions and {files.Count} original photos.
                This ZIP is unencrypted. Protect the extracted files, notes and original photo metadata.

                For a local test copy, run .\Start-Capture.ps1 -Sandbox test1 with a fresh name.
                Open https://127.0.0.1:7444/ and select Import backup, then choose the intact ZIP.

                Open restore.sql in SQL Server Management Studio, select a new blank SQL Server or Azure SQL
                database (compatibility 130 or newer), review and run the script as the database owner.
                The script includes all rows and creates the schema. It refuses an existing database with user tables.
                SQL generates fresh rowversion values. catalog.json preserves the original values for reference.
                Run the usual project provisioning for identity grants before using a new hosted database.

                Upload the CONTENTS of originals/ recursively to a new private originals container.
                Preserve file names, subfolders and the content types recorded in photos.json.
                Keep that container private. Verify counts, installations and photos before switching the app.
                """);

            async Task Text(string name,string value){
                await using var target=await archive.CreateEntry(name,CompressionLevel.Fastest).OpenAsync(cancel);
                await using var writer=new StreamWriter(target,new UTF8Encoding(false),leaveOpen:true);
                await writer.WriteAsync(value.AsMemory(),cancel);
            }
        }
    }

    internal static bool SafePath(string name)
    {
        if(!Capture.Formats.ContainsKey(Path.GetExtension(name).ToLowerInvariant())
            && !name.EndsWith(".jpeg",StringComparison.OrdinalIgnoreCase))return false;
        foreach(var part in name.Split('/')){
            if(part.Length is 0 or >255 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(c=>char.IsControl(c)||"\\:*?\"<>|".Contains(c)))return false;
            var device=part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if(device is "CON" or "NUL" or "AUX" or "PRN" ||
                device.Length==4&&char.IsAsciiDigit(device[3])&&device[..3] is "COM" or "LPT")return false;
        }
        return true;
    }

    private static string Restore(string schema,string json)
    {
        // GO is an editor separator. Keep the EF schema and all data in one executable batch.
        var tables=string.Join("\n",schema.ReplaceLineEndings("\n").Split('\n')
            .Where(line=>!line.Trim().Equals("GO",StringComparison.OrdinalIgnoreCase)));
        return $$"""
            -- Select a NEW empty database, SQL Server 2016+ / Azure SQL, compatibility level >= 130.
            -- Self-contained: inventory is JSON data. Only the app-generated schema is executed as DDL.
            SET XACT_ABORT ON;
            SET NOCOUNT ON;
            IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped=0)
                THROW 51000, 'Restore requires an empty database. No changes made.', 1;
            BEGIN TRANSACTION;
            EXEC sys.sp_executesql N'{{(tables+"\n"+Upgrade.VersionsTable+"\n"+DropdownValue.Schema).Replace("'","''")}}';

            DECLARE @catalog nvarchar(max)=N'{{json.Replace("'","''")}}';
            {{InsertRows}}
            COMMIT;
            """;
    }

    // Both restore paths share the column mapping. The local importer binds @catalog as data.
    internal const string InsertRows="""
            INSERT dbo.CatalogVersions ([Version],AppliedUtc)
              SELECT [Version],AppliedUtc FROM OPENJSON(@catalog,'$.CatalogVersions')
              WITH ([Version] int, AppliedUtc datetime2(7));

            INSERT dbo.DropdownValues (Id,Kind,ItemType,Field,Value)
              SELECT Id,Kind,ItemType,Field,Value FROM OPENJSON(@catalog,'$.DropdownValues')
              WITH (Id uniqueidentifier,Kind nvarchar(12),ItemType nvarchar(80),Field nvarchar(60),Value nvarchar(300));

            INSERT dbo.SharedModels (Id,ItemType,Definition)
              SELECT Id,ItemType,Definition FROM OPENJSON(@catalog,'$.SharedModels')
              WITH (Id uniqueidentifier, ItemType nvarchar(80), Definition nvarchar(max));

            -- Restore all installations together. SQL generates new rowversions.
            SET IDENTITY_INSERT dbo.Drafts ON;
            INSERT dbo.Drafts (Id,RequestId,CreatedUtc,Collection,ItemType,Location,Notes,Photos,InInventory,Details,ParentId,Slot,CreatedBy,ModifiedBy,ModifiedUtc,ModelId,Ownership,StatusDate,TrashedUtc)
              SELECT Id,RequestId,CreatedUtc,Collection,ItemType,Location,Notes,Photos,InInventory,Details,ParentId,Slot,CreatedBy,ModifiedBy,ModifiedUtc,ModelId,Ownership,StatusDate,TrashedUtc
              FROM OPENJSON(@catalog,'$.Drafts') WITH (
                Id int, RequestId uniqueidentifier, CreatedUtc datetime2(7), Collection nvarchar(max),
                ItemType nvarchar(max), Location nvarchar(max), Notes nvarchar(max), Photos nvarchar(max),
                InInventory bit, Details nvarchar(max), ParentId int, Slot nvarchar(64),
                CreatedBy nvarchar(128), ModifiedBy nvarchar(128), ModifiedUtc datetime2(7),
                ModelId uniqueidentifier, Ownership nvarchar(12), StatusDate date, TrashedUtc datetime2(7)
              );
            SET IDENTITY_INSERT dbo.Drafts OFF;

            SET IDENTITY_INSERT dbo.Movements ON;
            INSERT dbo.Movements (Id,ItemId,CreatedUtc,Description,Actor)
              SELECT Id,ItemId,CreatedUtc,Description,Actor FROM OPENJSON(@catalog,'$.Movements')
              WITH (Id int, ItemId int, CreatedUtc datetime2(7), Description nvarchar(max), Actor nvarchar(128));
            SET IDENTITY_INSERT dbo.Movements OFF;

            INSERT dbo.ResearchRuns (Id,ItemId,CreatedUtc,Mode,Outcome,InputTokens,OutputTokens,PendingKey,AppliedUtc)
              SELECT Id,ItemId,CreatedUtc,Mode,Outcome,InputTokens,OutputTokens,PendingKey,AppliedUtc FROM OPENJSON(@catalog,'$.ResearchRuns')
              WITH (Id uniqueidentifier, ItemId int, CreatedUtc datetime2(7), Mode nvarchar(24),
                    Outcome nvarchar(24), InputTokens int, OutputTokens int, PendingKey uniqueidentifier, AppliedUtc datetime2(7));
            """;
}
