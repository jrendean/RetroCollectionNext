using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

public class CloudAccessTests
{
    [Theory]
    [InlineData("Development", "true", null, true)]
    [InlineData("Development", null, null, false)]
    [InlineData("Production", "true", null, false)]
    [InlineData("Development", "true", "WEBSITE_SITE_NAME", false)]
    [InlineData("Development", "true", "WEBSITE_HOSTNAME", false)]
    [InlineData("Development", "true", "CONTAINER_APP_NAME", false)]
    public void TrustedAccessRequiresAnExplicitLocalDevelopmentTrial(string environment, string? trial, string? marker, bool expected)
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName=environment});
        builder.Configuration["LocalTrial"]=trial;
        foreach(var key in new[]{"WEBSITE_SITE_NAME","WEBSITE_HOSTNAME","CONTAINER_APP_NAME"})
            builder.Configuration[key]=key==marker?"deployed":null;
        Assert.Equal(expected,Access.IsLocalTrial(builder));
    }

    [Theory]
    [InlineData("test1","127.0.0.1","localhost",false,false)]
    [InlineData("test1","192.168.1.10","localhost",false,false)]
    [InlineData("test1","127.0.0.1","catalog.database.windows.net",false,false)]
    [InlineData("test1","127.0.0.1","localhost",true,false)]
    [InlineData("test1","127.0.0.1","localhost",false,true)]
    [InlineData("bad--name","127.0.0.1","localhost",false,false)]
    [InlineData("..","127.0.0.1","localhost",false,false)]
    public void BackupSandboxRequiresPrivateLocalServices(string name,string address,string host,bool remoteBlob,bool enabled)
    {
        var config=WebApplication.CreateBuilder().Configuration;
        config["LanAddress"]=address;
        config["Research:Enabled"]=enabled.ToString();
        var connection=new Microsoft.Data.SqlClient.SqlConnectionStringBuilder { DataSource=host,InitialCatalog="Normal" };
        var endpoint=remoteBlob?"BlobEndpoint=https://sample.blob.core.windows.net/;AccountName=sample;AccountKey="+Convert.ToBase64String(Guid.NewGuid().ToByteArray()):"UseDevelopmentStorage=true";
        var storage=new PhotoStore(endpoint,true,config,name);
        void Configure()=>CatalogImport.Configure(name,config,connection,storage);
        if(name=="test1" && address=="127.0.0.1" && host=="localhost" && !remoteBlob && !enabled){
            Configure();
            Assert.Equal("Sandbox_test1",connection.InitialCatalog);
            return;
        }
        Assert.Throws<InvalidOperationException>(Configure);
        Assert.Equal("Normal",connection.InitialCatalog);
    }

    [Fact]
    public void PublicInterfaceCannotBeUsedForTrustedDeviceAccess()
    {
        var builder=WebApplication.CreateBuilder();
        builder.Configuration["LanAddress"]="0.0.0.0";
        Assert.Throws<InvalidOperationException>(()=>Access.Listen(builder,true));
    }

    [Fact]
    public void MissingOwnerCannotFallBackToLocalAccess()
    {
        var builder=WebApplication.CreateBuilder();
        builder.Configuration["Entra:Owner"]="";
        Assert.ThrowsAny<Exception>(()=>Access.Cloud(builder));
    }

    [Fact]
    public async Task OwnerGateRequiresBothTenantAndObjectId()
    {
        var builder=WebApplication.CreateBuilder();
        var tenant=Guid.NewGuid().ToString();
        var owner=Guid.NewGuid().ToString();
        builder.Configuration["Entra:Tenant"]=tenant;
        builder.Configuration["Entra:Owner"]=owner;
        builder.Configuration["Entra:Client"]=Guid.NewGuid().ToString();
        builder.Configuration["PublicHost"]="example.org";
        builder.Configuration["WEBSITE_HOSTNAME"]="catalog-test.azurewebsites.net";
        builder.WebHost.UseTestServer();
        Access.Cloud(builder);
        builder.Services.Configure<OpenIdConnectOptions>("OpenIdConnect",options=>{
            options.Configuration=new(){
                AuthorizationEndpoint="https://login.microsoftonline.com/"+tenant+"/oauth2/v2.0/authorize"
            };
        });
        await using var app=builder.Build();
        Access.Protect(app,null);
        app.MapGet("/api/drafts",()=>"private");
        app.MapGet("/api/export",()=>"private");
        await app.StartAsync();
        using var client=app.GetTestClient();
        client.BaseAddress=new Uri("https://example.org");
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/drafts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync("/api/logout",null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("https://untrusted.example/api/drafts")).StatusCode);
        var alias=await client.GetAsync("https://catalog-test.azurewebsites.net/");
        Assert.Equal(HttpStatusCode.Redirect,alias.StatusCode);
        Assert.Contains("https%3A%2F%2Fcatalog-test.azurewebsites.net%2Fsignin-oidc",alias.Headers.Location!.Query,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("https://another.azurewebsites.net/")).StatusCode);
        var login=await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect,login.StatusCode);
        Assert.Equal("login.microsoftonline.com",login.Headers.Location!.Host);
        Assert.Contains("code_challenge=",login.Headers.Location.Query);
        Assert.Contains("https%3A%2F%2Fexample.org%2Fsignin-oidc",login.Headers.Location.Query,StringComparison.OrdinalIgnoreCase);
        var options=app.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get("OpenIdConnect");
        async Task<bool> Reject(string tid,string oid)
        {
            var context=new TokenValidatedContext(new DefaultHttpContext(),new AuthenticationScheme(
                "OpenIdConnect",null,typeof(OpenIdConnectHandler)),options,
                new ClaimsPrincipal(new ClaimsIdentity([new Claim("tid",tid),new Claim("oid",oid)],"id_token")),
                new AuthenticationProperties());
            await options.Events.OnTokenValidated(context);
            return context.Result?.Failure!=null;
        }
        Assert.True(await Reject(tenant,Guid.NewGuid().ToString()));
        Assert.True(await Reject(Guid.NewGuid().ToString(),owner));
        Assert.False(await Reject(tenant,owner));
    }
}
