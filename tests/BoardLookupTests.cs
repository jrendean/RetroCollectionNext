using System.Net;
using Microsoft.AspNetCore.Http;
using Xunit;

public class BoardLookupTests
{
    [Theory]
    [InlineData("intel-rc440bx-rochester,-atx")]
    [InlineData("example-rev.1.5")]
    [InlineData("asus-p3b-f")]
    public async Task Accepts_periods_and_commas_in_board_names(string slug)
    {
        using var transport=new Pages();
        var lookup=new BoardLookup(transport,TimeProvider.System);
        Assert.Equal(200,((IStatusCodeHttpResult)await lookup.Fetch(new(slug),default)).StatusCode);
    }

    [Theory]
    [InlineData("/motherboards/9920",true)]
    [InlineData("https://theretroweb.com/motherboards/s/asus-p3b-f-rev-1-04-2-isa",true)]
    [InlineData("//example.org/motherboards/s/board",false)]
    [InlineData("https://theretroweb.com.evil.invalid/motherboards/s/a",false)]
    [InlineData("http://theretroweb.com/motherboards/s/test",false)]
    [InlineData("/motherboards/s/test?query=1",false)]
    [InlineData("/motherboards/s/x/y",false)]
    [InlineData("/downloads/999",false)]
    public void Confines_each_redirect_to_a_board(string path,bool allowed)
    {
        using var redirect=new HttpResponseMessage(HttpStatusCode.Found);
        redirect.Headers.Location=new Uri(path,UriKind.RelativeOrAbsolute);
        Assert.Equal(allowed,BoardLookup.Redirect("https://theretroweb.com/motherboards/s/asus-p3b-f",redirect,out _));
    }

    const string Sample="""
        <div class="quick-spec-head">Form factor</div><div>AT (300mm)</div>
        <div class="card-header">CPU family support</div><div><a>Series A</a></div>
        <div class="full-spec-head">CPU sockets</div><div><a>PGA168</a></div>
        <div class="full-spec-head">RAM slots</div>
        <div><div class="list-table-head"><b>4x&nbsp;</b></div><div><a>30-pin SIMM</a></div>
        <div class="list-table-head">2x</div><div><a>72-pin SIMM</a></div></div>
        <div class="full-spec-head">Expansion slots</div>
        <div><div class="list-table-head">3x</div><div><a>VLB</a></div>
        <div></div><ul class="list-table-details"><li>Special connector</li></ul></div>
        <script>location.href='https://example.invalid/'</script>
        """;

    [Fact]
    public async Task Browser_pages_use_the_same_parser_without_downloading_or_trusting_links()
    {
        using var transport=new Pages();
        var lookup=new BoardLookup(transport,TimeProvider.System);
        var reply=await lookup.Fetch(new("example-board","<base href='https://example.invalid/'>"+Sample),default);
        var preview=Assert.IsType<BoardPreview>(((IValueHttpResult)reply).Value);
        Assert.Equal("https://theretroweb.com/motherboards/s/example-board",preview.Source);
        Assert.Equal(BoardLookup.Parse(preview.Source,Sample).Fields,preview.Fields);
        async Task<int?> Status(string slug,string html)=>
            ((IStatusCodeHttpResult)await lookup.Fetch(new(slug,html),default)).StatusCode;
        Assert.Equal(400,await Status("../other",Sample));
        Assert.Equal(422,await Status("example-board",""));
        Assert.Equal(413,await Status("example-board",new string('é',BoardLookup.PageLimit/2+1)));
        Assert.Equal(0,transport.Count);
    }

    [Fact]
    public void Only_board_capabilities_are_proposed()
    {
        var result=BoardLookup.Parse("https://example.invalid/",Sample).Fields;
        Assert.Equal(5,result.Count);
        Assert.Equal("AT",result["Form factor"]);
        Assert.Equal("Series A",result["Processor family"]);
        Assert.Equal("PGA168",result["CPU socket"]);
        Assert.Equal("4 × 30-pin SIMM\n2 × 72-pin SIMM",result["RAM sockets"]);
        Assert.Equal("3 × VLB (Special connector)",result["Expansion slots"]);
        Assert.Empty(BoardLookup.Parse("https://example.invalid/","<p>Unrecognized layout</p>").Fields);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden,"text/html","Forbidden",403,"refused")]
    [InlineData(HttpStatusCode.NotFound,"text/html","Missing",404,"missing")]
    [InlineData(HttpStatusCode.TooManyRequests,"text/html","slow",429,"limiting")]
    [InlineData(HttpStatusCode.ServiceUnavailable,"text/html","failure",503,"unavailable")]
    [InlineData(HttpStatusCode.OK,"application/json","{}",200,"HTML")]
    [InlineData(HttpStatusCode.OK,"text/html","<p>Changed layout</p>",200,"recognized")]
    [InlineData(HttpStatusCode.Found,"text/html","moved",302,"redirect")]
    public async Task Shows_the_stage_and_upstream_status_without_copying_provider_data(
        HttpStatusCode status,string type,string content,int upstream,string hint)
    {
        using var pages=new Pages{Response=new(status){Content=new StringContent(content+"PRIVATE_MARKER",null,type)}};
        var reader=new BoardLookup(pages,TimeProvider.System);
        var reply=await reader.Fetch(new("example-board"),default);
        var detail=System.Text.Json.JsonSerializer.Serialize(((IValueHttpResult)reply).Value);
        Assert.Contains("\"upstream\":"+upstream,detail,StringComparison.Ordinal);
        Assert.Contains(hint,detail,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PRIVATE_MARKER",detail,StringComparison.Ordinal);
    }

    [Fact]
    public async Task Timeouts_and_DNS_failures_omit_exception_messages()
    {
        foreach(var failure in new Exception[]{new TaskCanceledException("sensitive"),
            new HttpRequestException(HttpRequestError.NameResolutionError,"sensitive")}){
            using var pages=new Pages{Failure=failure};
            var reader=new BoardLookup(pages,TimeProvider.System);
            var reply=await reader.Fetch(new("example-board"),default);
            var detail=System.Text.Json.JsonSerializer.Serialize(((IValueHttpResult)reply).Value);
            Assert.Contains(failure is TaskCanceledException?"seconds":"DNS",detail,StringComparison.Ordinal);
            Assert.DoesNotContain("sensitive",detail,StringComparison.Ordinal);
        }
    }

    sealed class Pages : HttpMessageHandler,IHttpClientFactory
    {
        public HttpResponseMessage? Response {get;init;}
        public Exception? Failure {get;init;}
        public int Count {get;private set;}
        public HttpClient CreateClient(string name)=>new(this,false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.StartsWith("https://theretroweb.com/motherboards/s/",request.RequestUri!.AbsoluteUri,StringComparison.Ordinal);
            Count++;
            if(Failure!=null)throw Failure;
            return Task.FromResult(Response??new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Sample,null,"text/html")});
        }
    }

    [Fact]
    public async Task Only_plain_slugs_reach_the_fixed_host_and_requests_are_spaced()
    {
        using var stub=new Pages();
        var service=new BoardLookup(stub,TimeProvider.System);
        async Task<int?> Status(string value)=>((IStatusCodeHttpResult)await service.Fetch(new(value),default)).StatusCode;
        foreach(var input in new[]{"../internal","https://example.invalid","a?x=1","a%2fb","a\nb","//local",""})
            Assert.Equal(400,await Status(input));
        Assert.Equal(0,stub.Count);
        Assert.Equal(200,await Status("test-board"));
        Assert.Equal(429,await Status("test-board"));
        Assert.Equal(1,stub.Count);
    }

    [Fact]
    public void Lists_preserve_counts_and_capacity_when_a_module_is_renamed()
    {
        var d=new Details();
        d.Specs["RAM sockets"]="4 × SIMM\n2 × DIMM";
        d.Specs["RAM"]="2 × SIMM · 16 MB";
        d.Specs["Expansion slots"]="6 × ISA\n2 × PCI";
        Assert.True(BoardSpecs.Valid("Motherboard",d.Specs));
        Assert.True(BoardSpecs.RefersTo(d,"RAM sockets","simm","Motherboard"));
        Assert.True(BoardSpecs.Replace(d,"RAM sockets","SIMM","72-pin SIMM"));
        Assert.Equal("2 × 72-pin SIMM · 16 MB",d.Specs["RAM"]);
        Assert.True(BoardSpecs.Replace(d,"Expansion slots","ISA",""));
        Assert.Equal("2 × PCI",d.Specs["Expansion slots"]);
        Assert.True(BoardSpecs.Replace(d,"RAM sockets","72-pin SIMM",""));
        Assert.False(d.Specs.ContainsKey("RAM"));
        Assert.Equal("2 × DIMM",d.Specs["RAM sockets"]);
        Assert.True(BoardSpecs.Valid("Motherboard",new(){["RAM"]="original notes"}));
        foreach(var bad in new[]{"0 × DIMM · 1 GB","1 × SIMM · 0 MB","2 × SIMM","1 × SIMM · 1 TB"})
            Assert.False(BoardSpecs.Valid("Motherboard",new(){["RAM"]=bad}));
    }
}
