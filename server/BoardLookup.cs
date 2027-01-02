using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using System.Text.RegularExpressions;

internal sealed record BoardRequest(string Slug);
internal sealed record BoardPreview(string Source,Dictionary<string,string> Fields);

internal sealed partial class BoardLookup(IHttpClientFactory clients,TimeProvider clock)
{
    const string Root="https://theretroweb.com/motherboards/s/";
    private readonly object gate=new();
    private DateTimeOffset next;

    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton(provider=>new BoardLookup(provider.GetRequiredService<IHttpClientFactory>(),TimeProvider.System));
        services.AddHttpClient("boards",client=>{
            client.Timeout=TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize=512*1024;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("RetroCollection/1.0 (+https://retrocollection.app/)");
            client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
          .RemoveAllLoggers();
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9_.,-]{0,145}\z",RegexOptions.CultureInvariant)]
    private static partial Regex BoardName();

    internal async Task<IResult> Fetch(BoardRequest input,CancellationToken token)
    {
        if(input.Slug is null||!BoardName().IsMatch(input.Slug))
            return Results.BadRequest("Use a motherboard page from The Retro Web.");
        lock(gate){
            var now=clock.GetUtcNow();
            if(now<next)return Results.StatusCode(429);
            next=now.AddSeconds(6);
        }
        var url=Root+input.Slug;
        try{
            using var client=clients.CreateClient("boards");
            for(var hop=0;hop<=2;hop++){
                using var response=await client.GetAsync(url,token);
                if(response.IsSuccessStatusCode&&response.Content.Headers.ContentType?.MediaType=="text/html"){
                    var preview=Parse(url,await response.Content.ReadAsStringAsync(token));
                    if(preview.Fields.Count>0)return Results.Ok(preview);
                    break;
                }
                if(hop==2||!Redirect(url,response,out var destination))break;
                url=destination;
                response.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(6),clock,token);
            }
        }catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException or InvalidOperationException or IOException){
            token.ThrowIfCancellationRequested();
        }
        return Results.BadRequest("Could not read board specifications. Check the reference or enter the details manually.");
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
