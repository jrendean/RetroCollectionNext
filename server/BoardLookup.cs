using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using System.Text.RegularExpressions;

internal sealed record BoardRequest(string Slug,string? Html=null);
internal sealed record BoardPreview(string Source,Dictionary<string,string> Fields);

internal sealed partial class BoardLookup(IHttpClientFactory clients,TimeProvider clock)
{
    internal const int PageLimit=512*1024;
    internal const string Root="https://theretroweb.com/motherboards/s/";
    private readonly object gate=new();
    private DateTimeOffset next;

    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton(provider=>new BoardLookup(provider.GetRequiredService<IHttpClientFactory>(),TimeProvider.System));
        services.AddHttpClient("boards",client=>{
            client.Timeout=TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize=PageLimit;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("RetroCollection/1.0 (+https://retrocollection.app/)");
            client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
          .RemoveAllLoggers();
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9_.,-]{0,145}\z",RegexOptions.CultureInvariant)]
    private static partial Regex BoardName();

    internal static IResult Problem(string source,string stage,string message,int? upstream=null,int hops=0,int status=502)=>
        Results.Json(new {source,stage,message,upstream,hops},statusCode:status);

    private static string Advice(int code)=>code switch {
        403=>"The site refused the catalog server’s request. Try from this browser or open the reference.",
        404 or 410=>"The board page is missing. Check the name and revision in the link.",
        429=>"The site is limiting requests. Wait a minute before trying again.",
        >=500=>"The site is temporarily unavailable. Try again later.",
        _=>"The site did not return a board page. Check the reference."
    };

    private static IResult Preview(string url,string html,int? code=null,int hops=0)
    {
        var preview=Parse(url,html);
        if(preview.Fields.Count>0)return Results.Ok(preview);
        return Problem(url,"Read specifications",html.Length==0?"The page was empty.":
            "The page loaded but contained no recognized specification rows. Verify the revision or send the board link for review.",code,hops,422);
    }

    internal async Task<IResult> Fetch(BoardRequest input,CancellationToken token)
    {
        if(input.Slug is null||!BoardName().IsMatch(input.Slug))
            return Results.BadRequest("Use a motherboard page from The Retro Web.");
        var url=Root+input.Slug;
        // The owner can supply an anonymous public page for the same inert parser.
        // This path makes no outbound requests, including for redirects or embedded resources.
        if(input.Html is {} document){
            if(System.Text.Encoding.UTF8.GetByteCount(document)>PageLimit)
                return Problem(url,"Browser preview","The page exceeded the 512 KiB limit.",status:413);
            return Preview(url,document);
        }
        lock(gate){
            var now=clock.GetUtcNow();
            if(now<next)return Problem(url,"Request limit",$"Try again in {Math.Ceiling((next-now).TotalSeconds)} seconds.",status:429);
            next=now.AddSeconds(6);
        }
        int? code=null;
        var stage="Download";
        int hop=0;
        try{
            using var client=clients.CreateClient("boards");
            for(;;){
                code=null;
                string destination;
                using(var response=await client.GetAsync(url,token)){
                    code=(int)response.StatusCode;
                    if(response.IsSuccessStatusCode){
                        if(response.Content.Headers.ContentType?.MediaType is not ("text/html" or "application/xhtml+xml"))
                            return Problem(url,"Response format","Expected an HTML board page. Open the reference to check it.",code,hop);
                        stage="Read specifications";
                        var html=await response.Content.ReadAsStringAsync(token);
                        return Preview(url,html,code,hop);
                    }
                    if(code is <300 or >=400)return Problem(url,stage,Advice(code.Value),code,hop);
                    if(hop==2)return Problem(url,"Redirect","The two-redirect limit was reached. Paste the final board page instead.",code,hop);
                    if(!Redirect(url,response,out destination))
                        return Problem(url,"Redirect","The redirect was missing, repeated, or outside the allowed motherboard pages. Paste the final board link.",code,hop);
                }
                hop++;
                url=destination;
                await Task.Delay(TimeSpan.FromSeconds(6),clock,token);
            }
        }catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException or InvalidOperationException or IOException){
            token.ThrowIfCancellationRequested();
            // Never send exception text, request headers or third-party page bodies to the client.
            var reason=ex switch {
                OperationCanceledException=>"The board site did not respond within 10 seconds. Try again later.",
                HttpRequestException {HttpRequestError:HttpRequestError.NameResolutionError}=>"DNS could not resolve the board site.",
                HttpRequestException {HttpRequestError:HttpRequestError.SecureConnectionError}=>"Unable to establish a secure TLS connection to the site.",
                HttpRequestException {HttpRequestError:HttpRequestError.ConfigurationLimitExceeded}=>"The page exceeded the 512 KiB download limit.",
                HttpRequestException {HttpRequestError:HttpRequestError.ConnectionError}=>"The connection to the board site failed.",
                _=>"The response was incomplete or unreadable. Check the public link and try again."
            };
            return Problem(url,stage,reason,code,hop,ex is OperationCanceledException?504:502);
        }
    }

    // A legacy board name can point to an ID and then to a revision-specific slug.
    // Rebuild either destination under the pinned origin, never forward a raw Location.
    internal static bool Redirect(string current,HttpResponseMessage response,out string target)
    {
        target="";
        if((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)||
           response.Headers.Location is not Uri location||!Uri.TryCreate(new Uri(current),location,out var uri)||
           uri.GetLeftPart(UriPartial.Authority)!=new Uri(Root).GetLeftPart(UriPartial.Authority)||
           uri.UserInfo!=""||uri.Query!=""||uri.Fragment!="")return false;
        var path=uri.AbsolutePath.TrimEnd('/');
        const string prefix="/motherboards/";
        if(!path.StartsWith(prefix,StringComparison.Ordinal))return false;
        var part=path[prefix.Length..];
        if(part.StartsWith("s/",StringComparison.Ordinal)&&BoardName().IsMatch(part[2..]))
            target=Root+part[2..];
        else if(part.Length is >0 and <=10&&part.All(char.IsAsciiDigit))
            target=new Uri(new Uri(Root),path).AbsoluteUri;
        return target!=""&&current!=target;
    }

    private static string Text(IElement? node)=>string.Join(' ',(node?.TextContent??"").Split(
        (char[]?)null,StringSplitOptions.RemoveEmptyEntries));

    // No browsing context, scripts, images or subrequests. Only read named technical fields.
    internal static BoardPreview Parse(string url,string html)
    {
        var doc=new HtmlParser().ParseDocument(html);
        var fields=new Dictionary<string,string>();
        void Offer(string key,string value){
            if(value.Length is >0 and <=300)fields.TryAdd(key,value);
        }
        foreach(var head in doc.QuerySelectorAll(".full-spec-head,.card-header,.quick-spec-head")){
            var list=head.NextElementSibling;
            if(list==null)continue;
            var label=Text(head);
            if(label=="Form factor"){
                Offer(label,Text(list).Split('(')[0].Trim());
                continue;
            }
            if(label is "CPU family support" or "CPU sockets" or "Chipset"){
                var field=label switch{"CPU family support"=>"Processor family","CPU sockets"=>"CPU socket",
                    _=>label};
                var values=list.QuerySelectorAll("a").Select(Text).Where(x=>x.Length>0).Distinct();
                Offer(field,string.Join(", ",values));
            }
            if(label is not ("RAM slots" or "Expansion slots"))continue;
            var key=label=="RAM slots"?"RAM sockets":label;
            var lines=new List<string>();
            foreach(var cell in list.QuerySelectorAll(".list-table-head")){
                var count=Text(cell).TrimEnd('x','×');
                if(count=="")continue;
                if(!count.All(char.IsAsciiDigit)){lines.Clear();break;}
                var entry=cell.NextElementSibling;
                var type=Text(entry?.QuerySelector("a"));
                if(type.Length==0){lines.Clear();break;}
                // A local bus may have a vendor-specific qualifier.
                var details=entry?.NextElementSibling?.NextElementSibling;
                if(key=="Expansion slots"&&details?.ClassList.Contains("list-table-details")==true&&Text(details)!="")
                    type+=" ("+Text(details)+")";
                lines.Add(count+" × "+type);
            }
            var result=string.Join('\n',lines);
            if(lines.Count>0&&BoardSpecs.Valid("Motherboard",new(){[key]=result}))Offer(key,result);
        }
        return new(url,fields);
    }
}
