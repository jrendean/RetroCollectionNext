using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

public static class Access
{
    static readonly TimeSpan Standard=TimeSpan.FromHours(8);
    static readonly TimeSpan Remembered=TimeSpan.FromDays(7);

    public static DateTimeOffset? RememberedUntil(HttpContext ctx)
    {
        var session=ctx.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties;
        return session?.IsPersistent==true?session.ExpiresUtc:null;
    }

    static async Task<IResult> SetPersistence(bool remember,HttpContext ctx)
    {
        const string scheme=CookieAuthenticationDefaults.AuthenticationScheme;
        var ticket=await ctx.AuthenticateAsync(scheme);
        var session=ticket.Properties;
        if(!ticket.Succeeded||ticket.Principal==null||session?.IssuedUtc is not DateTimeOffset start ||
           session.ExpiresUtc==null)return Results.Unauthorized();
        if(remember!=session.IsPersistent){
            // Anchor the maximum to the original sign-in, even after repeated toggles.
            var end=start+Remembered;
            var normal=DateTimeOffset.UtcNow+Standard;
            session.ExpiresUtc=remember||normal>end?end:normal;
            session.IsPersistent=remember;
            session.AllowRefresh=false;
            await ctx.SignInAsync(scheme,ticket.Principal,session);
            AccountPhoto.SetExpiration(session,ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>());
        }
        return Results.Ok(new {rememberedUntil=remember?session.ExpiresUtc:null});
    }

    public static bool IsLocalTrial(WebApplicationBuilder builder) =>
        builder.Environment.IsDevelopment() && builder.Configuration["LocalTrial"]=="true" &&
        string.IsNullOrWhiteSpace(builder.Configuration["WEBSITE_SITE_NAME"]) &&
        string.IsNullOrWhiteSpace(builder.Configuration["WEBSITE_HOSTNAME"]) &&
        string.IsNullOrWhiteSpace(builder.Configuration["CONTAINER_APP_NAME"]);

    public static void Cloud(WebApplicationBuilder builder)
    {
        string Need(string key) => Guid.Parse(builder.Configuration["Entra:"+key]??throw new InvalidOperationException("Missing owner sign-in configuration.")).ToString();
        var tenant=Need("Tenant");
        var expected=OwnerCatalog.Configured(builder.Configuration);
        var client=Need("Client");
        var identity=Identity(builder.Configuration);
        AccountPhoto.Configure(builder.Services);
        builder.Services.AddAntiforgery(options=>{
            options.Cookie.Name="__Host-RetroForm";
            options.Cookie.SecurePolicy=CookieSecurePolicy.Always;
        });
        builder.Services.AddAuthentication(opts=>{
            opts.DefaultScheme=CookieAuthenticationDefaults.AuthenticationScheme;
            opts.DefaultChallengeScheme=OpenIdConnectDefaults.AuthenticationScheme;
        }).AddCookie(opt=>{
            opt.Cookie.Name="__Host-RetroOwner";
            opt.Cookie.HttpOnly=true;
            opt.Cookie.SameSite=SameSiteMode.Lax;
            opt.Cookie.SecurePolicy=CookieSecurePolicy.Always;
            opt.ExpireTimeSpan=Standard;
            opt.SlidingExpiration=false;
            opt.Events.OnSigningOut=ctx=>{
                var ticket=ctx.HttpContext.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties;
                AccountPhoto.Forget(ticket,ctx.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>());
                return Task.CompletedTask;
            };
        }).AddOpenIdConnect(opt=>{
            opt.Authority=$"https://login.microsoftonline.com/{tenant}/v2.0";
            opt.ClientId=client;
            opt.ResponseType=OpenIdConnectResponseType.Code;
            opt.UsePkce=true;
            opt.Prompt="login"; // Closing a catalog session must require an explicit next sign-in.
            opt.MapInboundClaims=false;
            opt.SaveTokens=false;
            opt.DisableTelemetry=true;
            opt.PushedAuthorizationBehavior=PushedAuthorizationBehavior.Disable;
            opt.SignedOutCallbackPath="/signout-callback-oidc";
            opt.Scope.Clear();
            opt.Scope.Add("openid");
            opt.Scope.Add("profile");
            opt.Events.OnRedirectToIdentityProvider=context=>{
                if(context.Request.Query["photo"]!="off")
                    context.ProtocolMessage.Scope+=" "+AccountPhoto.Permission;
                return Task.CompletedTask;
            };
            opt.Events.OnAuthorizationCodeReceived=async context=>{
                // Federated client credential. No Entra password in the image or settings.
                var proof=await identity.GetTokenAsync(new TokenRequestContext(
                    ["api://AzureADTokenExchange/.default"]),context.HttpContext.RequestAborted);
                context.TokenEndpointRequest!.ClientAssertionType="urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                context.TokenEndpointRequest.ClientAssertion=proof.Token;
            };
            opt.Events.OnTokenValidated=async context=>{
                if(OwnerCatalog.Authorize(context.Principal,expected)==null){
                    context.Fail("This account is not the catalog owner.");
                    return;
                }
                await AccountPhoto.Load(context);
            };
            opt.Events.OnRemoteFailure=ctx=>{
                ctx.HandleResponse();
                ctx.Response.StatusCode=403;
                ctx.Response.ContentType="text/html; charset=utf-8";
                return ctx.Response.WriteAsync("""
                    <!doctype html><html lang="en"><meta charset="utf-8">
                    <meta name="viewport" content="width=device-width,initial-scale=1">
                    <title>Sign in · RetroCollection</title>
                    <p>Unable to sign in as the catalog owner.</p>
                    <p>If Microsoft blocked profile photo access, <a href="/catalog?photo=off">sign in with initials only</a>.</p>
                    <a href="/">Return home</a></html>
                    """);
            };
        });
        builder.Services.AddAuthorization();
    }

    public static ManagedIdentityCredential Identity(IConfiguration config) =>
        new(config["AZURE_CLIENT_ID"] is {Length:>0} client?
            ManagedIdentityId.FromUserAssignedClientId(client):ManagedIdentityId.SystemAssigned);

    private static bool IsPrivateV4(IPAddress address) =>
        address.GetAddressBytes() is [10,_,_,_] or [172,>=16 and <=31,_,_] or [192,168,_,_];

    public static IDisposable? Listen(WebApplicationBuilder builder,bool local)
    {
        builder.WebHost.ConfigureKestrel(k=>{
            k.AddServerHeader=false;
            k.Limits.MaxRequestBodySize=105L*1024*1024;
        });
        if(!local) {
            Cloud(builder);
            return null;
        }
        int port=builder.Configuration.GetValue("TrialPort",7443);
        var lan = IPAddress.Parse(builder.Configuration["LanAddress"] ?? "127.0.0.1");
        if (!IPAddress.IsLoopback(lan) && !IsPrivateV4(lan))
            throw new InvalidOperationException("Phone access requires a private IPv4 address.");
        if (!IPAddress.IsLoopback(lan) && !System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Any(n=>n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(lan))))
            throw new InvalidOperationException("Specify a local network address.");
        using var key=RSA.Create(2048);
        var req=new CertificateRequest("CN=RetroCollection",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        if(!IPAddress.IsLoopback(lan))names.AddIpAddress(lan);
        req.CertificateExtensions.Add(names.Build());
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection {new Oid("1.3.6.1.5.5.7.3.1")},false));
        using var generated=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(7));
        var cert=X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx),null,
            X509KeyStorageFlags.UserKeySet);
        builder.WebHost.ConfigureKestrel(k=>{
            k.Listen(IPAddress.Loopback,port,x=>x.UseHttps(cert));
            if (!IPAddress.IsLoopback(lan))k.Listen(lan,port,x=>x.UseHttps(cert));
        });
        return cert;
    }

    public static void Protect(WebApplication app,X509Certificate2? cert)
    {
        var local=cert!=null;
        var host=local?app.Configuration["LanAddress"]??"127.0.0.1":
            app.Configuration["PublicHost"]??Environment.GetEnvironmentVariable("CONTAINER_APP_NAME")+"."+
            Environment.GetEnvironmentVariable("CONTAINER_APP_ENV_DNS_SUFFIX");
        // Keep the App Service address usable while DNS and certificate bindings propagate.
        var azureHost=app.Configuration["WEBSITE_HOSTNAME"];
        if(local || azureHost?.EndsWith(".azurewebsites.net",StringComparison.OrdinalIgnoreCase)!=true)
            azureHost=null;
        app.Use(async (ctx,next)=>{
            var req=ctx.Request;
            var res=ctx.Response;
            res.Headers.CacheControl="no-store";
            res.Headers["X-Robots-Tag"]="noindex, nofollow, noarchive, nosnippet, noimageindex";
            res.Headers["TDM-Reservation"]="1";
            res.Headers.XContentTypeOptions="nosniff";
            res.Headers["Referrer-Policy"]="no-referrer";
            res.Headers["Permissions-Policy"]="camera=(self), microphone=(), geolocation=()";
            res.Headers.ContentSecurityPolicy=$"default-src 'self'; connect-src 'self' {BoardLookup.Root}; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
            if(req.Path=="/healthz" && req.Method=="GET"){res.StatusCode=200;return;}
            if(!string.Equals(req.Host.Host,host,StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(req.Host.Host,azureHost,StringComparison.OrdinalIgnoreCase) &&
               !(local && req.Host.Host is "localhost" or "127.0.0.1")){
                res.StatusCode=400;return;
            }
            if(local && req.Headers["Sec-Fetch-Site"]=="cross-site" && req.Path.StartsWithSegments("/api")){
                res.StatusCode=403;return;
            }
            // The App Service HTTPS front end terminates TLS and redirects cleartext at the edge.
            if(!local){
                req.Scheme="https";
                res.Headers.StrictTransportSecurity="max-age=31536000";
            }
            if(!HttpMethods.IsGet(req.Method)&&!HttpMethods.IsHead(req.Method)&&
               !(req.Path=="/signin-oidc"&&!local)&&
               !(req.Path=="/sign-out"&&!local&&HttpMethods.IsPost(req.Method)&&req.HasFormContentType)&&
               req.Headers["X-Retro"]!="capture"){
                res.StatusCode=403;return;
            }
            await next();
        });
        if(!local){
            var expected=OwnerCatalog.Configured(app.Configuration);
            app.UseAuthentication();
            app.Use(async (ctx,next)=>{
                var owner=ctx.User.Identity?.IsAuthenticated==true;
                // Re-check both tenant and object on every signed request, even with an old cookie.
                if(owner&&OwnerCatalog.Authorize(ctx.User,expected)==null){
                    ctx.Response.StatusCode=403;
                    return;
                }
                if(Welcome.PublicFile(ctx,owner) is { } page){
                    ctx.Response.Headers.ContentSecurityPolicy="default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
                    await page.ExecuteAsync(ctx);
                }
                else if(owner)await next();
                else if(ctx.Request.Path.StartsWithSegments("/api")||ctx.Request.Path=="/sign-out")
                    ctx.Response.StatusCode=401;
                else await ctx.ChallengeAsync(new AuthenticationProperties{RedirectUri="/catalog"});
            });
            app.MapGet("/api/account-photo",AccountPhoto.Get);
            app.MapPost("/api/session/{remember:bool}",SetPersistence);
            app.MapPost("/sign-out",async (HttpContext ctx,IAntiforgery antiforgery)=>{
                // Check the script-free form token against the already authenticated owner.
                if(!await antiforgery.IsRequestValidAsync(ctx))return Results.StatusCode(403);
                await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.Redirect("/");
            });
            app.MapPost("/api/logout",async (HttpContext ctx)=>{
                await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.NoContent();
            });
            return;
        }
        // Trusted development devices connect directly. Cloud authentication above is mandatory.
        app.Lifetime.ApplicationStarted.Register(()=>{
            Console.WriteLine($"RetroCollection · https://{host}:{app.Configuration.GetValue("TrialPort",7443)}/");
            Console.WriteLine($"Certificate SHA-256 {cert!.GetCertHashString(HashAlgorithmName.SHA256)}");
        });
    }
}
