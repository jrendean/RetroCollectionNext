using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Azure.Identity;
using Azure.Core;

// One-time local operator command. The App Service identity cannot create tables or grant access.
internal static class Provision
{
    internal const string LibraryAccess="GRANT SELECT,INSERT,UPDATE,DELETE ON dbo.SharedModels TO retro_capture;";

    public static async Task Apply(string server,Guid? identity,string catalog)
    {
        if(!server.EndsWith(".database.windows.net",StringComparison.OrdinalIgnoreCase)
            || Uri.CheckHostName(server)!=UriHostNameType.Dns || identity==Guid.Empty)
            throw new ArgumentException("Specify the Azure SQL host and catalog identity.");
        var admin=new AzureCliCredential();
        var token=await admin.GetTokenAsync(new TokenRequestContext(["https://database.windows.net/.default"]));
        await using var connection=new SqlConnection(new SqlConnectionStringBuilder {
            DataSource=server,InitialCatalog=catalog,Encrypt=SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate=false,ConnectTimeout=20
        }.ConnectionString){AccessToken=token.Token};
        await connection.OpenAsync();
        await using var db=new Catalog(new DbContextOptionsBuilder<Catalog>().UseSqlServer(connection).Options);
        await db.Initialize();
        // Additive upgrades reuse the existing runtime principal.
        if(identity==null){
            await db.Database.ExecuteSqlRawAsync("""
                IF DATABASE_PRINCIPAL_ID('retro_capture') IS NULL THROW 51020,'Verify the runtime identity.',1;
                GRANT SELECT,INSERT,UPDATE,DELETE ON dbo.DropdownValues TO retro_capture;
                """);
            await db.Database.ExecuteSqlRawAsync(LibraryAccess);
            Console.WriteLine("Catalog upgrade access verified.");
            return;
        }
        await using var tx=await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @sid varbinary(16) = CONVERT(binary(16),{identity.Value});
            IF EXISTS(SELECT 1 FROM sys.database_principals WHERE name='retro_capture' AND sid<>@sid)
                THROW 51002,'Resolve the existing database principal before changing identities.',1;
            IF DATABASE_PRINCIPAL_ID('retro_capture') IS NULL BEGIN
                DECLARE @ddl nvarchar(200)='CREATE USER [retro_capture] WITH SID = '+CONVERT(varchar(34),@sid,1)+', TYPE = E';
                EXEC(@ddl);
            END
            GRANT SELECT,INSERT,UPDATE,DELETE ON dbo.Drafts TO retro_capture;
            GRANT SELECT,INSERT,DELETE ON dbo.Movements TO retro_capture;
            GRANT SELECT,INSERT,UPDATE ON dbo.ResearchRuns TO retro_capture;
            GRANT SELECT,INSERT,UPDATE,DELETE ON dbo.DropdownValues TO retro_capture;
            GRANT SELECT ON dbo.CatalogVersions TO retro_capture;
            """);
        await db.Database.ExecuteSqlRawAsync(LibraryAccess);
        await tx.CommitAsync();
        Console.WriteLine("Schema verified. Application granted catalog data access.");
    }
}
