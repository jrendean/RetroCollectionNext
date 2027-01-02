using System.Net;
using Microsoft.AspNetCore.Http;
using Xunit;

public class BoardLookupTests
{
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

    sealed class Stub : HttpMessageHandler,IHttpClientFactory
    {
        public int Count {get;private set;}
        public HttpClient CreateClient(string name)=>new(this,false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.Equal("https://theretroweb.com/motherboards/s/test-board",request.RequestUri!.AbsoluteUri);
            Count++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Sample,null,"text/html")});
        }
    }

    [Fact]
    public async Task Only_plain_slugs_reach_the_fixed_host_and_requests_are_spaced()
    {
        using var stub=new Stub();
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
