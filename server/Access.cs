using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

public static class Access
{
    public static void Cloud(WebApplicationBuilder builder)
    {
        string Need(string key) => Guid.Parse(builder.Configuration["Entra:"+key]??throw new InvalidOperationException("Missing owner sign-in configuration.")).ToString();
        var tenant=Need("Tenant");
        var owner=Need("Owner");
        var client=Need("Client");
        var identity=Identity(builder.Configuration);
        builder.Services.AddAuthentication(opts=>{
            opts.DefaultScheme=CookieAuthenticationDefaults.AuthenticationScheme;
            opts.DefaultChallengeScheme=OpenIdConnectDefaults.AuthenticationScheme;
        }).AddCookie(opt=>{
            opt.Cookie.Name="__Host-RetroOwner";
            opt.Cookie.HttpOnly=true;
            opt.Cookie.SameSite=SameSiteMode.Lax;
            opt.Cookie.SecurePolicy=CookieSecurePolicy.Always;
            opt.ExpireTimeSpan=TimeSpan.FromHours(8);
            opt.SlidingExpiration=false;
        }).AddOpenIdConnect(opt=>{
            opt.Authority=$"https://login.microsoftonline.com/{tenant}/v2.0";
            opt.ClientId=client;
            opt.ResponseType=OpenIdConnectResponseType.Code;
            opt.UsePkce=true;
            opt.MapInboundClaims=false;
            opt.SaveTokens=false;
            opt.DisableTelemetry=true;
            opt.PushedAuthorizationBehavior=PushedAuthorizationBehavior.Disable;
            opt.SignedOutCallbackPath="/signout-callback-oidc";
            opt.Scope.Clear();
            opt.Scope.Add("openid");
            opt.Scope.Add("profile");
            opt.Events.OnAuthorizationCodeReceived=async context=>{
                // Federated client credential. No Entra password in the image or settings.
                var proof=await identity.GetTokenAsync(new TokenRequestContext(
                    ["api://AzureADTokenExchange/.default"]),context.HttpContext.RequestAborted);
                context.TokenEndpointRequest!.ClientAssertionType="urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                context.TokenEndpointRequest.ClientAssertion=proof.Token;
            };
            opt.Events.OnTokenValidated=context=>{
                var user=context.Principal!;
                if(user.FindFirst("tid")?.Value!=tenant||user.FindFirst("oid")?.Value!=owner)
                    context.Fail("This account is not the catalog owner.");
                return Task.CompletedTask;
            };
            opt.Events.OnRemoteFailure=ctx=>{
                ctx.HandleResponse();
                ctx.Response.StatusCode=403;
                return ctx.Response.WriteAsync("Unable to sign in as the catalog owner.");
            };
        });
        builder.Services.AddAuthorization();
    }

    public static ManagedIdentityCredential Identity(IConfiguration config) =>
        new(config["AZURE_CLIENT_ID"] is {Length:>0} client?
            ManagedIdentityId.FromUserAssignedClientId(client):ManagedIdentityId.SystemAssigned);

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
            res.Headers.XContentTypeOptions="nosniff";
            res.Headers["Referrer-Policy"]="no-referrer";
            res.Headers["Permissions-Policy"]="camera=(self), microphone=(), geolocation=()";
            res.Headers.ContentSecurityPolicy="default-src 'self'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
            if(req.Path=="/healthz" && req.Method=="GET"){res.StatusCode=200;return;}
            if(!string.Equals(req.Host.Host,host,StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(req.Host.Host,azureHost,StringComparison.OrdinalIgnoreCase) &&
               !(local && req.Host.Host is "localhost" or "127.0.0.1")){
                res.StatusCode=400;return;
            }
            // The App Service HTTPS front end terminates TLS and redirects cleartext at the edge.
            if(!local){
                req.Scheme="https";
                res.Headers.StrictTransportSecurity="max-age=31536000";
            }
            if(!HttpMethods.IsGet(req.Method)&&!HttpMethods.IsHead(req.Method)&&
               !(req.Path=="/signin-oidc"&&!local)&&req.Headers["X-Retro"]!="capture"){
                res.StatusCode=403;return;
            }
            await next();
        });
        if(!local){
            app.UseAuthentication();
            app.Use(async (ctx,next)=>{
                if(ctx.User.Identity?.IsAuthenticated==true)await next();
                else if(ctx.Request.Path.StartsWithSegments("/api"))ctx.Response.StatusCode=401;
                else await ctx.ChallengeAsync();
            });
            app.MapPost("/api/logout",async (HttpContext ctx)=>{
                await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.NoContent();
            });
            return;
        }
        Pair(app,host,cert!);
    }

    static void Pair(WebApplication app,string host,X509Certificate2 cert)
    {
        var pin=RandomNumberGenerator.GetInt32(10000000,100000000).ToString();
        var session=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        const string cookie="__Host-RetroCapture";
        var attempts=new Queue<DateTime>();
        app.Use(async (ctx,next)=>{
            var req=ctx.Request;
            if(req.Path.StartsWithSegments("/api") && req.Path!="/api/pair" && req.Cookies[cookie]!=session){
                ctx.Response.StatusCode=401;return;
            }
            await next();
        });
        app.MapPost("/api/pair",(HttpContext ctx)=>{
            lock(attempts){
                var now=DateTime.UtcNow;
                while(attempts.TryPeek(out var first)&&first<now.AddMinutes(-1))attempts.Dequeue();
                if(attempts.Count>=12)return Results.StatusCode(429);
                if(ctx.Request.Headers["X-Pair-Code"]!=pin){
                    attempts.Enqueue(now);
                    return Results.Unauthorized();
                }
                ctx.Response.Cookies.Append(cookie,session,new CookieOptions{
                    HttpOnly=true,Secure=true,SameSite=SameSiteMode.Strict,Path="/",MaxAge=TimeSpan.FromDays(7)
                });
                return Results.NoContent();
            }
        });
        app.Lifetime.ApplicationStarted.Register(()=>{
            Console.WriteLine($"RetroCollection · https://{host}:{app.Configuration.GetValue("TrialPort",7443)}/ · Pairing code {pin}");
            Console.WriteLine($"Certificate SHA-256 {cert.GetCertHashString(HashAlgorithmName.SHA256)}");
        });
    }
}
