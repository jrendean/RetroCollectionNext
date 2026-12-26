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
    [Fact]
    public void MissingOwnerCannotFallBackToLocalPairing()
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
        await app.StartAsync();
        using var client=app.GetTestClient();
        client.BaseAddress=new Uri("https://example.org");
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/drafts")).StatusCode);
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
