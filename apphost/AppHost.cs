using Microsoft.Extensions.Configuration;
using Aspire.Hosting.Azure;
using Azure.Provisioning.Sql;
using Azure.Provisioning.Storage;

var builder=DistributedApplication.CreateBuilder(args);
bool local=builder.ExecutionContext.IsRunMode;
bool isolated=builder.Configuration["Isolated"]=="true";
var verify=local && builder.Configuration["Verify"]=="true";
var name=isolated?"retrocollectionnext-tests":"retrocollectionnext";
if(local)Environment.SetEnvironmentVariable("ASPIRE_CONTAINER_RUNTIME","wslc");
else builder.AddAzureContainerAppEnvironment("environment");

var sql=builder.AddAzureSqlServer("sql")
    .RunAsContainer(c=>{if(!verify)c.WithDataVolume(name+"-sql");});
var catalog=sql.AddDatabase("Catalog","RetroCollectionNext");
catalog.WithDefaultAzureSku();
sql.ConfigureInfrastructure(infra=>{
    var db=infra.GetProvisionableResources().OfType<SqlDatabase>().Single();
    db.Sku=new SqlSku {Name="Basic",Tier="Basic",Capacity=5};
    db.MaxSizeBytes=2147483648L;
});
var storage=builder.AddAzureStorage("storage")
    .RunAsEmulator(e=>{if(!verify)e.WithDataVolume(name+"-azurite");});
storage.ConfigureInfrastructure(infra=>{
    var account=infra.GetProvisionableResources().OfType<StorageAccount>().Single();
    account.AllowBlobPublicAccess=false;
    account.AllowSharedKeyAccess=false;
    account.Sku=new StorageSku { Name=StorageSkuName.StandardLrs };
});
var photos=storage.AddBlobs("photos");
// Test services are ephemeral. Keep their generated credentials inside Aspire.
if(verify){
    builder.AddExecutable("checks","dotnet","..","test","tests","-c","Release","--no-restore","--logger:trx;LogFileName=checks.trx","--collect:XPlat Code Coverage",
        "--results-directory","work/coverage","--settings","tests/coverage.runsettings")
        .WithReference(catalog).WithReference(photos).WaitFor(photos).WaitFor(catalog)
        .WithEnvironment("CATALOG_INTEGRATION","true");
    builder.Build().Run();
    return;
}
var app=builder.AddDotnetProject("capture","../server/RetroCollection.Api.csproj")
    .WithReference(catalog).WithReference(photos).WaitFor(photos).WaitFor(catalog);
// Simulation is opt-in on loopback. Never propagate live identities or cloud accounts to a trial.
var loopback=(builder.Configuration["LanAddress"]??"127.0.0.1")=="127.0.0.1";
var sandbox=local&&!isolated ? builder.Configuration["LocalSandbox"]??"" : "";
if(sandbox.Length>0&&!loopback)throw new InvalidOperationException("Backup sandboxes require loopback.");
var simulate=local&&!isolated&&loopback&&sandbox.Length==0&&builder.Configuration["Research:Provider"]=="Simulation";
void ResearchSetting(string name,string fallback)
{
    var value=simulate?builder.Configuration["Research:"+name]:null;
    app.WithEnvironment("Research__"+name,value??fallback);
}
ResearchSetting("Provider","AzureOpenAI");
ResearchSetting("AzureResourceName","");
ResearchSetting("Deployment","catalog-nano");
ResearchSetting("Enabled","false");
ResearchSetting("CallsPerDay","0");
ResearchSetting("AllowSearch","false");
if(local){
    app.WithEnvironment("TrialPort",isolated?"7744":sandbox.Length>0?"7444":"7443")
       .WithEnvironment("LocalSandbox",sandbox)
       .WithEnvironment("LocalTrial","true")
       .WithEnvironment("ASPNETCORE_ENVIRONMENT","Development")
       .WithEnvironment("LanAddress",isolated?"127.0.0.1":builder.Configuration["LanAddress"]??"127.0.0.1");
}else{
    app.WithHttpEndpoint(targetPort:8080,name:"http")
        .WithExternalHttpEndpoints()
        .WithEnvironment("ASPNETCORE_ENVIRONMENT","Production")
        .WithEnvironment("Entra__Tenant",builder.AddParameter("tenant"))
        .WithEnvironment("Entra__Owner",builder.AddParameter("owner"))
        .WithEnvironment("Entra__Client",builder.AddParameter("client"))
        .PublishAsAzureContainerApp((infra,aca)=>{
            aca.Template.Scale.MinReplicas=0;
            aca.Template.Scale.MaxReplicas=1;
        });
}
builder.Build().Run();
