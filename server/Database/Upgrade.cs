using Microsoft.EntityFrameworkCore;

internal static class Upgrade
{
    // Also used by the standalone ZIP restore script when creating a blank catalog.
    internal const string VersionsTable="""
        IF OBJECT_ID('dbo.CatalogVersions') IS NULL CREATE TABLE dbo.CatalogVersions
            (Version int PRIMARY KEY, AppliedUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
        """;

    // The camera pilot used EnsureCreated. Preserve its keys, foreign references and names.
    // New stores get the current EF model. Existing stores advance under the same deployment lock.
    public static async Task Apply(Catalog db)
    {
        await db.Database.EnsureCreatedAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @lock int;
            EXEC @lock = sys.sp_getapplock @Resource='RetroCollectionSchema', @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=20000;
            IF @lock < 0 THROW 51000, 'Could not lock the catalog schema.', 1;
            IF OBJECT_ID('dbo.Drafts') IS NULL THROW 51001, 'Unexpected catalog schema.', 1;
            """);
        await db.Database.ExecuteSqlRawAsync(VersionsTable);
        // Populate only on first creation. An intentionally emptied list must stay empty.
        var install=await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.DropdownValues') IS NULL THEN 1 ELSE 0 END AS [Value]").SingleAsync()==1;
        if(install)await db.Database.ExecuteSqlRawAsync(DropdownValue.Schema);

        // A current EF-created catalog already has the baseline. Published pilot catalogs
        // can still be opened and upgraded in place, including nonempty local volumes.
        if(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.CatalogVersions WHERE Version=1 AND COL_LENGTH('dbo.Drafts','Ownership') IS NOT NULL").SingleAsync()==1){
            if(install)await DropdownValue.Populate(db,true);
            else await ItemConditions.Initialize(db);
            await transaction.CommitAsync();
            return;
        }
        await db.Database.ExecuteSqlRawAsync("""
            IF NOT EXISTS(SELECT 1 FROM dbo.CatalogVersions WHERE Version=2)
            BEGIN
              IF COL_LENGTH('dbo.Drafts', 'InInventory') IS NULL
                  ALTER TABLE dbo.Drafts ADD InInventory bit NOT NULL DEFAULT (0);
              IF COL_LENGTH('dbo.Drafts', 'Revision') IS NULL
                  ALTER TABLE dbo.Drafts ADD Revision rowversion NOT NULL;
              IF COL_LENGTH('dbo.Drafts', 'Details') IS NULL
                  ALTER TABLE dbo.Drafts ADD Details nvarchar(max) NOT NULL DEFAULT N'{{}}';
              IF COL_LENGTH('dbo.Drafts', 'ParentId') IS NULL
                  ALTER TABLE dbo.Drafts ADD ParentId int NULL REFERENCES dbo.Drafts(Id);
              IF COL_LENGTH('dbo.Drafts', 'Slot') IS NULL
                  ALTER TABLE dbo.Drafts ADD Slot nvarchar(64) NULL;
              IF OBJECT_ID('dbo.Movements') IS NULL
                  CREATE TABLE dbo.Movements(
                      Id int IDENTITY PRIMARY KEY, ItemId int NOT NULL REFERENCES dbo.Drafts(Id),
                      CreatedUtc datetime2 NOT NULL, Description nvarchar(1600) NOT NULL);
              IF OBJECT_ID('dbo.ResearchRuns') IS NULL
                  CREATE TABLE dbo.ResearchRuns(
                      Id uniqueidentifier PRIMARY KEY, ItemId int NOT NULL REFERENCES dbo.Drafts(Id),
                      CreatedUtc datetime2 NOT NULL, Mode nvarchar(24) NOT NULL, Outcome nvarchar(24) NOT NULL,
                      InputTokens int NOT NULL, OutputTokens int NOT NULL);
              INSERT dbo.CatalogVersions (Version) VALUES (2);
            END
            """);
        await db.Database.ExecuteSqlRawAsync("""
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Drafts') AND name='UX_Installation')
                CREATE UNIQUE INDEX UX_Installation ON dbo.Drafts(ParentId,Slot)
                  WHERE ParentId IS NOT NULL AND Slot IS NOT NULL;
            """);
        // Existing photos and IDs belong to the same inventory as new records.
        // Unattached AI usage counts against the daily allowance even after deletion.
        await db.Database.ExecuteSqlRawAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.CatalogVersions WHERE Version=3)
            BEGIN
              UPDATE dbo.Drafts SET InInventory=1 WHERE InInventory=0;
              IF COLUMNPROPERTY(OBJECT_ID('dbo.ResearchRuns'),'ItemId','AllowsNull')=0
              BEGIN
                DECLARE @fk sysname;
                SELECT @fk=f.name FROM sys.foreign_keys f
                  JOIN sys.foreign_key_columns k ON k.constraint_object_id=f.object_id
                  WHERE f.parent_object_id=OBJECT_ID('dbo.ResearchRuns')
                    AND f.referenced_object_id=OBJECT_ID('dbo.Drafts')
                    AND COL_NAME(f.parent_object_id,k.parent_column_id)='ItemId';
                IF @fk IS NULL THROW 51004,'Unexpected research relationship.',1;
                DECLARE @sql nvarchar(300)=N'ALTER TABLE dbo.ResearchRuns DROP CONSTRAINT '+QUOTENAME(@fk);
                EXEC(@sql);
                DROP INDEX IF EXISTS IX_ResearchRuns_ItemId ON dbo.ResearchRuns;
                ALTER TABLE dbo.ResearchRuns ALTER COLUMN ItemId int NULL;
                CREATE INDEX IX_ResearchRuns_ItemId ON dbo.ResearchRuns(ItemId);
                ALTER TABLE dbo.ResearchRuns WITH CHECK ADD CONSTRAINT FK_ResearchItem
                    FOREIGN KEY(ItemId) REFERENCES dbo.Drafts(Id);
              END
              INSERT dbo.CatalogVersions(Version) VALUES(3);
            END
            """);
        // Older records retain NULL where the previous release had no attribution evidence.
        await db.Database.ExecuteSqlRawAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.CatalogVersions WHERE Version=4)
            BEGIN
              IF COL_LENGTH('dbo.Drafts','CreatedBy') IS NULL ALTER TABLE dbo.Drafts ADD CreatedBy nvarchar(128) NULL;
              IF COL_LENGTH('dbo.Drafts','ModifiedBy') IS NULL ALTER TABLE dbo.Drafts ADD ModifiedBy nvarchar(128) NULL;
              IF COL_LENGTH('dbo.Drafts','ModifiedUtc') IS NULL ALTER TABLE dbo.Drafts ADD ModifiedUtc datetime2(7) NULL;
              IF COL_LENGTH('dbo.Movements','Actor') IS NULL ALTER TABLE dbo.Movements ADD Actor nvarchar(128) NULL;
              IF COL_LENGTH('dbo.ResearchRuns','PendingKey') IS NULL ALTER TABLE dbo.ResearchRuns ADD PendingKey uniqueidentifier NULL;
              IF COL_LENGTH('dbo.ResearchRuns','AppliedUtc') IS NULL ALTER TABLE dbo.ResearchRuns ADD AppliedUtc datetime2(7) NULL;
              INSERT dbo.CatalogVersions(Version) VALUES(4);
            END
            """);
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.SharedModels') IS NULL CREATE TABLE dbo.SharedModels (
                Id uniqueidentifier NOT NULL PRIMARY KEY, ItemType nvarchar(80) NOT NULL,
                Definition nvarchar(max) NOT NULL, Revision rowversion NOT NULL);
            IF COL_LENGTH('dbo.Drafts','ModelId') IS NULL BEGIN
                ALTER TABLE dbo.Drafts ADD ModelId uniqueidentifier NULL REFERENCES dbo.SharedModels(Id);
                EXEC(N'CREATE INDEX IX_Drafts_ModelId ON dbo.Drafts(ModelId)');
            END
            IF COL_LENGTH('dbo.Drafts','Ownership') IS NULL BEGIN
                ALTER TABLE dbo.Drafts ADD Ownership nvarchar(12) NOT NULL DEFAULT N'Owned' WITH VALUES,
                    StatusDate date NULL, TrashedUtc datetime2(7) NULL;
            END
            """);
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.CK_Ownership') IS NULL
              ALTER TABLE dbo.Drafts WITH CHECK ADD CONSTRAINT CK_Ownership CHECK(Ownership IN ('Owned','Loaned','Sold','Retired'));
            DELETE FROM dbo.CatalogVersions WHERE Version IN (2,3,4);
            IF NOT EXISTS(SELECT 1 FROM dbo.CatalogVersions WHERE Version=1)
              INSERT dbo.CatalogVersions(Version) VALUES(1);
            """);
        if(install)await DropdownValue.Populate(db,true);
        await transaction.CommitAsync();
    }
}
