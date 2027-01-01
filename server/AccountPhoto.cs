using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Caching.Memory;
using System.Net.Http.Headers;

internal static class AccountPhoto
{
    const string SessionKey="retro:avatar";
    const string Client="owner-photo";
    const int Limit=64*1024;
    public const string Permission="https://graph.microsoft.com/User.Read";

    public static void Configure(IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddHttpClient(Client,client=>{
            client.Timeout=TimeSpan.FromSeconds(2);
            client.MaxResponseContentBufferSize=Limit;
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
          .RemoveAllLoggers();
    }

    // Only a validated owner reaches this point. Use the one-time delegated grant
    // immediately. The protected ticket carries just an opaque, per-login cache key.
    public static async Task Load(TokenValidatedContext context)
    {
        var token=context.TokenEndpointResponse?.AccessToken;
        if(string.IsNullOrWhiteSpace(token)||context.Properties==null)return;
        var services=context.HttpContext.RequestServices;
        try{
            using var client=services.GetRequiredService<IHttpClientFactory>().CreateClient(Client);
            using var request=new HttpRequestMessage(HttpMethod.Get,"https://graph.microsoft.com/v1.0/me/photos/96x96/$value");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
            using var response=await client.SendAsync(request,context.HttpContext.RequestAborted);
            if(!response.IsSuccessStatusCode||response.Content.Headers.ContentType?.MediaType!="image/jpeg")return;
            var bytes=await response.Content.ReadAsByteArrayAsync(context.HttpContext.RequestAborted);
            if(bytes.Length is <4 or >Limit || bytes[0]!=0xff || bytes[1]!=0xd8 ||
               bytes[^2]!=0xff || bytes[^1]!=0xd9)return;
            var key=Guid.NewGuid().ToString("N");
            services.GetRequiredService<IMemoryCache>().Set(key,bytes,TimeSpan.FromHours(8));
            context.Properties.Items[SessionKey]=key;
        }catch(HttpRequestException){ /* A missing or unavailable photo cannot block sign-in. */ }
         catch(OperationCanceledException){ /* Optional lookup timed out. */ }
    }

    public static IResult Get(HttpContext ctx,IMemoryCache cache)
    {
        var ticket=ctx.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties;
        if(ticket?.Items.TryGetValue(SessionKey,out var key)==true&&key!=null&&
           cache.TryGetValue<byte[]>(key,out var photo)&&photo!=null)
            return Results.Bytes(photo,"image/jpeg");
        return Results.NoContent();
    }

    public static void SetExpiration(AuthenticationProperties ticket,IMemoryCache cache)
    {
        if(ticket.Items.TryGetValue(SessionKey,out var key)&&key!=null&&
           cache.TryGetValue<byte[]>(key,out var photo)&&photo!=null&&ticket.ExpiresUtc is DateTimeOffset end)
            cache.Set(key,photo,end);
    }

    public static void Forget(AuthenticationProperties? ticket,IMemoryCache cache)
    {
        if(ticket?.Items.TryGetValue(SessionKey,out var key)==true&&key!=null)cache.Remove(key);
    }
}
