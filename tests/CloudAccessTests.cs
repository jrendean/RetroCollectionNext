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
    sealed class ProfileHandler : HttpMessageHandler
    {
        public int Calls {get;private set;}
        public Func<HttpResponseMessage> Respond {get;set;}=()=>new(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("https://graph.microsoft.com/v1.0/me/photos/96x96/$value",request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer",request.Headers.Authorization?.Scheme);
            return Task.FromResult(Respond());
        }
    }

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
        var photos=new ProfileHandler();
        builder.Services.AddHttpClient("owner-photo").ConfigurePrimaryHttpMessageHandler(()=>photos);
        builder.Services.Configure<OpenIdConnectOptions>("OpenIdConnect",options=>{
            options.Configuration=new(){
                AuthorizationEndpoint="https://login.microsoftonline.com/"+tenant+"/oauth2/v2.0/authorize"
            };
        });
        await using var app=builder.Build();
        Access.Protect(app,null);
        app.MapGet("/catalog",()=>"private catalog");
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
        Assert.Contains("Sign in",html);
        Assert.DoesNotContain("Sign out",html);
        Assert.DoesNotContain("{{",html);
        Assert.Contains($"© {DateTime.UtcNow.Year} RetroCollection",html);
        Assert.Contains("href=\"/favicon.svg\"",html);
        Assert.Contains("src=\"/favicon.svg\"",html);
        Assert.Contains("noindex",welcome.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Contains("name=\"robots\"",html);
        Assert.Equal("1",welcome.Headers.GetValues("TDM-Reservation").Single());
        foreach(var favicon in new[]{"/favicon.ico","/favicon.svg"}){
            using var icon=await client.GetAsync(favicon);
            Assert.Equal(HttpStatusCode.OK,icon.StatusCode);
            Assert.Equal("image/svg+xml",icon.Content.Headers.ContentType!.MediaType);
            Assert.Contains("<svg",await icon.Content.ReadAsStringAsync());
            Assert.Contains("noindex",icon.Headers.GetValues("X-Robots-Tag").Single());
            Assert.False(icon.Headers.Contains("Set-Cookie"));
        }
        using var bots=await client.GetAsync("/robots.txt");
        Assert.Equal("text/plain",bots.Content.Headers.ContentType!.MediaType);
        var rules=await bots.Content.ReadAsStringAsync();
        Assert.Contains("User-agent: *",rules);
        Assert.Contains("Disallow: /",rules);
        Assert.DoesNotContain("Allow:",rules);
        using var rights=await client.GetAsync("/.well-known/tdmrep.json");
        Assert.Equal("application/json",rights.Content.Headers.ContentType!.MediaType);
        using var policy=System.Text.Json.JsonDocument.Parse(await rights.Content.ReadAsStringAsync());
        Assert.Equal("/",policy.RootElement[0].GetProperty("location").GetString());
        Assert.Equal(1,policy.RootElement[0].GetProperty("tdm-reservation").GetInt32());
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
        foreach(var path in new[]{"/catalog/","/catalog/index.html","/favicon.svg/private","/.well-known/private.json","/robots.txt/private","/index.html","/art/extra.jpg","/art/workbench.jpg/private","/collection-icons.png"}){
            Assert.Equal(HttpStatusCode.Redirect,(await client.GetAsync(path)).StatusCode);
        }
        foreach(var path in new[]{"/api/items","/api/account-photo","/api/thumbnails/11111111-1111-1111-1111-111111111111/sample.png","/api/access","/api/photos/11111111-1111-1111-1111-111111111111/test.jpg","/api/research"}){
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("https://untrusted.example/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("https://catalog-test.azurewebsites.net/")).StatusCode);
        var alias=await client.GetAsync("https://catalog-test.azurewebsites.net/catalog");
        Assert.Equal(HttpStatusCode.Redirect,alias.StatusCode);
        Assert.Contains("https%3A%2F%2Fcatalog-test.azurewebsites.net%2Fsignin-oidc",alias.Headers.Location!.Query,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("https://another.azurewebsites.net/")).StatusCode);
        using var direct=await client.GetAsync("/catalog");
        Assert.Equal(HttpStatusCode.Redirect,direct.StatusCode);
        Assert.Equal("login.microsoftonline.com",direct.Headers.Location!.Host);
        Assert.DoesNotContain("private catalog",await direct.Content.ReadAsStringAsync());
        var login=await client.GetAsync("/catalog?returnUrl=https://untrusted.example/");
        Assert.Equal(HttpStatusCode.Redirect,login.StatusCode);
        Assert.Equal("login.microsoftonline.com",login.Headers.Location!.Host);
        Assert.Contains("prompt=login",login.Headers.Location.Query);
        Assert.Contains("noindex",login.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Contains("code_challenge=",login.Headers.Location.Query);
        Assert.Contains("https%3A%2F%2Fexample.org%2Fsignin-oidc",login.Headers.Location.Query,StringComparison.OrdinalIgnoreCase);
        var options=app.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get("OpenIdConnect");
        Assert.False(options.SaveTokens);
        Assert.Contains("https://graph.microsoft.com/User.Read",Uri.UnescapeDataString(login.Headers.Location.Query));
        using var initials=await client.GetAsync("/catalog?photo=off");
        Assert.Equal(HttpStatusCode.Redirect,initials.StatusCode);
        Assert.DoesNotContain("User.Read",initials.Headers.Location!.Query);
        async Task<bool> Reject(string tid,string oid,AuthenticationProperties? session=null)
        {
            var context=new TokenValidatedContext(new DefaultHttpContext{RequestServices=app.Services},new AuthenticationScheme(
                "OpenIdConnect",null,typeof(OpenIdConnectHandler)),options,
                new ClaimsPrincipal(new ClaimsIdentity([new Claim("tid",tid),new Claim("oid",oid)],"id_token")),
                session??new AuthenticationProperties()){
                TokenEndpointResponse=new(){AccessToken="synthetic"}
            };
            await options.Events.OnTokenValidated(context);
            return context.Result?.Failure!=null;
        }
        Assert.True(await Reject(tenant,Guid.NewGuid().ToString()));
        Assert.True(await Reject(Guid.NewGuid().ToString(),owner));
        Assert.Equal(0,photos.Calls);
        Assert.False(await Reject(tenant,owner));
        Assert.Equal(1,photos.Calls);

        // A correctly protected cookie can still contain an earlier owner's claims.
        var cookies=app.Services.GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get("Cookies");
        async Task<HttpResponseMessage> AsAccount(string id,string path="/api/export",HttpContent? form=null,string? antiCookie=null,bool apiLogout=false,AuthenticationProperties? session=null)
        {
            var principal=new ClaimsPrincipal(new ClaimsIdentity([new Claim("tid",tenant),new Claim("oid",id)],"cookie"));
            using var message=new HttpRequestMessage(form!=null||apiLogout?HttpMethod.Post:HttpMethod.Get,path){Content=form};
            if(apiLogout)message.Headers.Add("X-Retro","capture");
            var ticket=cookies.TicketDataFormat.Protect(new AuthenticationTicket(principal,session,"Cookies"));
            message.Headers.Add("Cookie",cookies.Cookie.Name+"="+ticket+(antiCookie==null?"":"; "+antiCookie));
            return await client.SendAsync(message);
        }
        const string avatar="/api/account-photo";
        Assert.Equal(TimeSpan.FromHours(8),cookies.ExpireTimeSpan);
        Assert.False(cookies.SlidingExpiration);
        const string persistent="/api/session/true";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(persistent,null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await AsAccount(owner,persistent,new StringContent(""))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await AsAccount(Guid.NewGuid().ToString(),persistent,apiLogout:true)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,(await AsAccount(owner,persistent)).StatusCode);
        var signedInAt=DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).AddHours(-2);
        var standard=new AuthenticationProperties {IssuedUtc=signedInAt,ExpiresUtc=signedInAt.AddHours(8)};
        async Task<AuthenticationProperties> Persist(bool enabled,AuthenticationProperties prior)
        {
            using var reply=await AsAccount(owner,enabled?persistent:"/api/session/false",apiLogout:true,session:prior);
            Assert.Equal(HttpStatusCode.OK,reply.StatusCode);
            var header=reply.Headers.GetValues("Set-Cookie").Single(c=>c.StartsWith(cookies.Cookie.Name+"="));
            Assert.Equal(enabled,header.Contains("expires=",StringComparison.OrdinalIgnoreCase));
            Assert.Contains("secure",header,StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly",header,StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax",header,StringComparison.OrdinalIgnoreCase);
            var updated=cookies.TicketDataFormat.Unprotect(header.Split(';')[0].Split('=',2)[1])!;
            Assert.Equal(owner,updated.Principal.FindFirst("oid")!.Value);
            Assert.Equal(signedInAt,updated.Properties.IssuedUtc);
            Assert.Equal(enabled,updated.Properties.IsPersistent);
            Assert.Empty(updated.Properties.GetTokens());
            return updated.Properties;
        }
        var trusted=await Persist(true,standard);
        Assert.Equal(signedInAt.AddDays(7),trusted.ExpiresUtc);
        using var repeat=await AsAccount(owner,persistent,apiLogout:true,session:trusted);
        Assert.Equal(HttpStatusCode.OK,repeat.StatusCode);
        Assert.False(repeat.Headers.Contains("Set-Cookie"));
        var limited=await Persist(false,trusted);
        Assert.True(limited.ExpiresUtc<=DateTimeOffset.UtcNow.AddHours(8));
        Assert.Equal(signedInAt.AddDays(7),(await Persist(true,limited)).ExpiresUtc);
        var expired=new AuthenticationProperties{IssuedUtc=signedInAt.AddDays(-8),ExpiresUtc=signedInAt.AddDays(-1),IsPersistent=true};
        Assert.Equal(HttpStatusCode.Unauthorized,(await AsAccount(owner,persistent,apiLogout:true,session:expired)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await AsAccount(owner,avatar)).StatusCode);
        var thumbnail=new byte[]{0xff,0xd8,0x22,0xff,0xd9};
        HttpResponseMessage Image(byte[] data,string type="image/jpeg")
        {
            var result=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
            result.Content.Headers.ContentType=new(type);
            return result;
        }
        foreach(var failure in new Func<HttpResponseMessage>[]{
            ()=>new(HttpStatusCode.Forbidden),()=>new(HttpStatusCode.Redirect),
            ()=>Image(thumbnail,"text/html"),()=>Image([0,1,2,3]),()=>Image(new byte[65537]),
            ()=>throw new TaskCanceledException(),()=>throw new HttpRequestException()
        }){
            photos.Respond=failure;
            var fallback=new AuthenticationProperties();
            Assert.False(await Reject(tenant,owner,fallback));
            Assert.Empty(fallback.Items);
        }
        photos.Respond=()=>Image(thumbnail);
        var session=new AuthenticationProperties();
        Assert.False(await Reject(tenant,owner,session));
        Assert.Single(session.Items);
        Assert.Empty(session.GetTokens());
        Assert.Equal(HttpStatusCode.Forbidden,(await AsAccount(Guid.NewGuid().ToString(),avatar,session:session)).StatusCode);
        using var image=await AsAccount(owner,avatar,session:session);
        Assert.Equal(HttpStatusCode.OK,image.StatusCode);
        Assert.Equal("image/jpeg",image.Content.Headers.ContentType!.MediaType);
        Assert.True(image.Headers.CacheControl!.NoStore);
        Assert.Equal(thumbnail,await image.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NoContent,(await AsAccount(owner,avatar)).StatusCode);
        using var logoutPhoto=await AsAccount(owner,"/api/logout",apiLogout:true,session:session);
        Assert.Equal(HttpStatusCode.NoContent,(await AsAccount(owner,avatar,session:session)).StatusCode);
        using var staleExport=await AsAccount(Guid.NewGuid().ToString());
        using var ownerExport=await AsAccount(owner);
        Assert.Equal(HttpStatusCode.Forbidden,staleExport.StatusCode);
        Assert.Equal(HttpStatusCode.OK,ownerExport.StatusCode);

        using var foreignLogout=await AsAccount(Guid.NewGuid().ToString(),"/api/logout",apiLogout:true);
        Assert.Equal(HttpStatusCode.Forbidden,foreignLogout.StatusCode);
        using var staleHome=await AsAccount(Guid.NewGuid().ToString(),"/");
        Assert.Equal(HttpStatusCode.Forbidden,staleHome.StatusCode);
        Assert.DoesNotContain("private catalog",await staleHome.Content.ReadAsStringAsync());
        using var ownerLogin=await AsAccount(owner,"/catalog?returnUrl=https://untrusted.example/");
        Assert.Equal(HttpStatusCode.OK,ownerLogin.StatusCode);
        Assert.Equal("private catalog",await ownerLogin.Content.ReadAsStringAsync());
        Assert.True(ownerLogin.Headers.CacheControl!.NoStore);
        using var rejected=await AsAccount(Guid.NewGuid().ToString(),"/catalog");
        Assert.Equal(HttpStatusCode.Forbidden,rejected.StatusCode);
        Assert.DoesNotContain("private catalog",await rejected.Content.ReadAsStringAsync());

        using var home=await AsAccount(owner,"/");
        Assert.Equal(HttpStatusCode.OK,home.StatusCode);
        Assert.True(home.Headers.CacheControl!.NoStore);
        var signedHome=await home.Content.ReadAsStringAsync();
        Assert.Contains("Open catalog",signedHome);
        Assert.Contains("Sign out",signedHome);
        Assert.DoesNotContain("private catalog",signedHome);
        Assert.DoesNotContain(owner,signedHome);
        Assert.DoesNotContain(tenant,signedHome);

        var cookie=home.Headers.GetValues("Set-Cookie").Single(v=>v.StartsWith("__Host-RetroForm=")).Split(';')[0];
        var start=signedHome.IndexOf("type=\"hidden\"",StringComparison.Ordinal);
        Assert.True(start>0);
        var field=signedHome[start..].Split('"');
        FormUrlEncodedContent Form(string value)=>new(new Dictionary<string,string>{{field[3],value}});
        using var forged=await AsAccount(owner,"/sign-out",Form("wrong"),cookie);
        Assert.Equal(HttpStatusCode.Forbidden,forged.StatusCode);
        using var signOut=await AsAccount(owner,"/sign-out",Form(field[5]),cookie);
        Assert.Equal(HttpStatusCode.Redirect,signOut.StatusCode);
        Assert.Equal("/",signOut.Headers.Location!.OriginalString);
        Assert.Contains(signOut.Headers.GetValues("Set-Cookie"),s=>s.StartsWith("__Host-RetroOwner=;"));
        using var catalogLogout=await AsAccount(owner,"/api/logout",apiLogout:true);
        Assert.Equal(HttpStatusCode.NoContent,catalogLogout.StatusCode);
        Assert.Contains(catalogLogout.Headers.GetValues("Set-Cookie"),s=>s.StartsWith("__Host-RetroOwner=;"));
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/items")).StatusCode);
    }
}
