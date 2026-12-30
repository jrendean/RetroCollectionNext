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
using Microsoft.Extensions.Configuration;

public class CloudAccessTests
{
    [Fact]
    public void OnlyAUniqueValidatedOwnerCanChooseBothStores()
    {
        var tenant=Guid.NewGuid();
        var owner=Guid.NewGuid();
        OwnerCatalog Pin(Guid directory,Guid subject)=>OwnerCatalog.Configured(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
                ["Entra:Tenant"]=directory.ToString(),["Entra:Owner"]=subject.ToString()
            }).Build());
        ClaimsPrincipal Session(Guid tid,Guid oid)=>new(new ClaimsIdentity(
            [new Claim("tid",tid.ToString()),new Claim("oid",oid.ToString())],"cookie"));
        var pinned=Pin(tenant,owner);
        var user=Session(tenant,owner);
        var scope=Assert.IsType<OwnerCatalog>(OwnerCatalog.Authorize(user,pinned));
        Assert.NotSame(scope,pinned);
        Assert.Matches("^rc-[a-f0-9]{56}$",scope.Name);
        var another=Pin(tenant,Guid.NewGuid());
        var foreign=Pin(Guid.NewGuid(),owner);
        Assert.NotEqual(another.Name,scope.Name);
        Assert.NotEqual(foreign.Name,scope.Name);
        Assert.Null(OwnerCatalog.Authorize(user,another));
        Assert.Null(OwnerCatalog.Authorize(user,foreign));
        Assert.Null(OwnerCatalog.Authorize(null,pinned));
        Assert.Null(OwnerCatalog.Authorize(new ClaimsPrincipal(),pinned));
        var duplicate=Session(tenant,owner);
        ((ClaimsIdentity)duplicate.Identity!).AddClaim(new Claim("oid",owner.ToString()));
        Assert.Null(OwnerCatalog.Authorize(duplicate,pinned));
        var unsigned=new ClaimsPrincipal(new ClaimsIdentity(user.Claims));
        Assert.Null(OwnerCatalog.Authorize(unsigned,pinned));
        var sql=new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(scope.Connection("Server=localhost;Encrypt=True"));
        Assert.Equal(scope.Name,sql.InitialCatalog);
        Assert.Throws<InvalidOperationException>(()=>scope.Connection("Server=localhost;Database="+another.Name));
        Assert.Throws<InvalidOperationException>(()=>Pin(tenant,Guid.Empty));
        var endpoint=new Uri("https://example.blob.core.windows.net/");
        var storage=new Azure.Storage.Blobs.BlobServiceClient(endpoint);
        Assert.Equal(scope.Name,new PhotoStore(storage,scope).Originals.Name);
        Assert.NotEqual(scope.Name,new PhotoStore(storage,another).Originals.Name);
        Assert.Throws<InvalidOperationException>(()=>PhotoStore.Cloud("http://localhost/",new ConfigurationBuilder().Build()));
    }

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
        app.MapGet("/",()=>"private catalog");
        app.MapGet("/api/drafts",()=>"private");
        app.MapGet("/api/export",()=>"private");
        await app.StartAsync();
        using var client=app.GetTestClient();
        client.BaseAddress=new Uri("https://example.org");
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/drafts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync("/api/logout",null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("https://untrusted.example/api/drafts")).StatusCode);
        using var welcome=await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK,welcome.StatusCode);
        Assert.True(welcome.Headers.CacheControl!.NoStore);
        Assert.Contains("default-src 'none'",welcome.Headers.GetValues("Content-Security-Policy").Single());
        var html=await welcome.Content.ReadAsStringAsync();
        Assert.Contains("href=\"https://demo.retrocollection.app/\"",html);
        Assert.Contains("href=\"/catalog\"",html);
        Assert.DoesNotContain("private catalog",html);
        Assert.DoesNotContain("/api/",html);
        Assert.DoesNotContain("<script",html);
        using var head=await client.SendAsync(new HttpRequestMessage(HttpMethod.Head,"/"));
        Assert.Equal(HttpStatusCode.OK,head.StatusCode);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
        foreach(var art in new[]{"workbench","collection","assembly","stock"}){
            Assert.Contains($"/art/{art}.jpg",html);
            using var picture=await client.GetAsync($"/art/{art}.jpg");
            Assert.Equal(HttpStatusCode.OK,picture.StatusCode);
            Assert.Equal("image/jpeg",picture.Content.Headers.ContentType!.MediaType);
            Assert.True((await picture.Content.ReadAsByteArrayAsync()).Length>1000);
        }
        foreach(var path in new[]{"/index.html","/art/extra.jpg","/art/workbench.jpg/private","/collection-icons.png"}){
            Assert.Equal(HttpStatusCode.Redirect,(await client.GetAsync(path)).StatusCode);
        }
        foreach(var path in new[]{"/api/items","/api/access","/api/photos/11111111-1111-1111-1111-111111111111/test.jpg","/api/research"}){
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("https://untrusted.example/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("https://catalog-test.azurewebsites.net/")).StatusCode);
        var alias=await client.GetAsync("https://catalog-test.azurewebsites.net/catalog");
        Assert.Equal(HttpStatusCode.Redirect,alias.StatusCode);
        Assert.Contains("https%3A%2F%2Fcatalog-test.azurewebsites.net%2Fsignin-oidc",alias.Headers.Location!.Query,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("https://another.azurewebsites.net/")).StatusCode);
        var login=await client.GetAsync("/catalog?returnUrl=https://untrusted.example/");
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

        // A correctly protected cookie can still contain an earlier owner's claims.
        var cookies=app.Services.GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get("Cookies");
        async Task<HttpResponseMessage> AsAccount(string id,string path="/api/export")
        {
            var principal=new ClaimsPrincipal(new ClaimsIdentity([new Claim("tid",tenant),new Claim("oid",id)],"cookie"));
            using var message=new HttpRequestMessage(HttpMethod.Get,path);
            var ticket=cookies.TicketDataFormat.Protect(new AuthenticationTicket(principal,"Cookies"));
            message.Headers.Add("Cookie",cookies.Cookie.Name+"="+ticket);
            return await client.SendAsync(message);
        }
        using var staleExport=await AsAccount(Guid.NewGuid().ToString());
        using var ownerExport=await AsAccount(owner);
        Assert.Equal(HttpStatusCode.Forbidden,staleExport.StatusCode);
        Assert.Equal(HttpStatusCode.OK,ownerExport.StatusCode);

        using var staleHome=await AsAccount(Guid.NewGuid().ToString(),"/");
        Assert.Equal(HttpStatusCode.Forbidden,staleHome.StatusCode);
        Assert.DoesNotContain("private catalog",await staleHome.Content.ReadAsStringAsync());
        using var ownerLogin=await AsAccount(owner,"/catalog?returnUrl=https://untrusted.example/");
        Assert.Equal(HttpStatusCode.Redirect,ownerLogin.StatusCode);
        Assert.Equal("/",ownerLogin.Headers.Location!.OriginalString);
        using var home=await AsAccount(owner,"/");
        Assert.Equal(HttpStatusCode.OK,home.StatusCode);
        Assert.True(home.Headers.CacheControl!.NoStore);
        Assert.Equal("private catalog",await home.Content.ReadAsStringAsync());
    }
}
