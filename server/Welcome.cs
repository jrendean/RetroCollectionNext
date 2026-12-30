// Explicit anonymous surface. Nothing from the catalog's web root or stores is eligible.
internal static class Welcome
{
    public static IResult? PublicFile(HttpRequest request)
    {
        if(!HttpMethods.IsGet(request.Method)&&!HttpMethods.IsHead(request.Method))return null;
        return request.Path.Value switch {
            "/" => Read("index.html","text/html; charset=utf-8"),
            "/art/workbench.jpg" => Read("workbench.jpg","image/jpeg"),
            "/art/collection.jpg" => Read("collection.jpg","image/jpeg"),
            "/art/assembly.jpg" => Read("assembly.jpg","image/jpeg"),
            "/art/stock.jpg" => Read("stock.jpg","image/jpeg"),
            _ => null
        };
    }

    static IResult Read(string asset,string type)
    {
        var content=typeof(Welcome).Assembly.GetManifestResourceStream("Welcome."+asset)
            ??throw new InvalidOperationException("Missing public artwork or page.");
        return Results.Stream(content,type);
    }
}
