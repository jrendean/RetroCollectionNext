using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;

// One allowed owner. The opaque provisioning name is shared by a dedicated SQL
// database and a private container. A name is a locator, never a credential.
internal sealed class OwnerCatalog
{
    public string Name {get;}

    private OwnerCatalog(Guid tenant,Guid owner)
    {
        if(tenant==Guid.Empty||owner==Guid.Empty)
            throw new InvalidOperationException("Nonempty Entra directory and owner IDs required.");
        var pair=$"{tenant:N}-{owner:N}";
        Name="rc-"+Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(pair)))[..56];
    }

    public static OwnerCatalog Configured(IConfiguration config) =>
        new(Guid.Parse(config["Entra:Tenant"]??""),Guid.Parse(config["Entra:Owner"]??""));

    public static OwnerCatalog? Authorize(ClaimsPrincipal? principal,OwnerCatalog expected)
    {
        if(principal?.Identity is not ClaimsIdentity { IsAuthenticated:true } identity ||
            principal.Identities.Count()!=1)return null;
        var tenants=identity.FindAll("tid").ToArray();
        var users=identity.FindAll("oid").ToArray();
        if(tenants.Length!=1 || users.Length!=1 ||
           !Guid.TryParseExact(tenants[0].Value,"D",out var tenant) || tenant==Guid.Empty ||
           !Guid.TryParseExact(users[0].Value,"D",out var owner) || owner==Guid.Empty)return null;
        var scope=new OwnerCatalog(tenant,owner);
        return scope.Name==expected.Name?scope:null;
    }

    // Use a fresh builder per request. Never change a global/pool connection in place.
    public string Connection(string template)
    {
        var sql=new SqlConnectionStringBuilder(template);
        if(sql.InitialCatalog.Length>0 && sql.InitialCatalog!=Name)
            throw new InvalidOperationException("SQL configuration does not match the catalog owner.");
        sql.InitialCatalog=Name;
        return sql.ConnectionString;
    }
}
