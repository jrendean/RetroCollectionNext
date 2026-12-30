using Microsoft.AspNetCore.Antiforgery;
using System.Text;

// Explicit anonymous surface. Nothing from the catalog's web root or stores is eligible.
internal static class Welcome
{
    static readonly Lazy<string> Template=new(()=>{
        using var reader=new StreamReader(Resource("index.html"));
        return reader.ReadToEnd();
    });

    public static IResult? PublicFile(HttpContext context,bool owner)
    {
        var request=context.Request;
        if(!HttpMethods.IsGet(request.Method)&&!HttpMethods.IsHead(request.Method))return null;
        return request.Path.Value switch {
            "/" => Landing(context,owner),
            "/favicon.svg" or "/favicon.ico" => Read("favicon.svg","image/svg+xml"),
            "/robots.txt" => Read("robots.txt","text/plain; charset=utf-8"),
            "/.well-known/tdmrep.json" => Read("tdmrep.json","application/json"),
            "/art/workbench.jpg" => Read("workbench.jpg","image/jpeg"),
            "/art/collection.jpg" => Read("collection.jpg","image/jpeg"),
            "/art/assembly.jpg" => Read("assembly.jpg","image/jpeg"),
            "/art/stock.jpg" => Read("stock.jpg","image/jpeg"),
            _ => null
        };
    }

    static IResult Landing(HttpContext context,bool owner)
    {
        var controls="";
        if(owner){
            var antiforgery=context.RequestServices.GetRequiredService<IAntiforgery>();
            var tokens=antiforgery.GetAndStoreTokens(context);
            var value=System.Text.Encodings.Web.HtmlEncoder.Default.Encode(tokens.RequestToken!);
            controls=$"""
                <form method="post" action="/sign-out">
                  <input type="hidden" name="{tokens.FormFieldName}" value="{value}">
                  <button type="submit">Sign out</button>
                </form>
                """;
        }
        var page=Template.Value.Replace("{{year}}",DateTime.UtcNow.Year.ToString())
            .Replace("{{account}}",owner?"Open catalog":"Sign in")
            .Replace("{{logout}}",controls);
        return Results.Bytes(Encoding.UTF8.GetBytes(page),"text/html; charset=utf-8");
    }

    static Stream Resource(string asset) =>
        typeof(Welcome).Assembly.GetManifestResourceStream("Welcome."+asset)
            ??throw new InvalidOperationException("Missing public artwork or page.");

    static IResult Read(string asset,string type) => Results.Stream(Resource(asset),type);
}
