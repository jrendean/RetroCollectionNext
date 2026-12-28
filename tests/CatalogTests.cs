using System.Text.Json;
using Xunit;

public class CatalogTests
{
    static Draft Row(int id,int? parent=null,int quantity=1,string? slot=null)=>new(){
        Id=id,RequestId=Guid.NewGuid(),InInventory=true,Collection="PC",Location="Box 2",Notes="Private",
        ItemType="Part", ParentId=parent, Slot=slot, Photos="",Revision=[1],
        Details=new Details{Quantity=quantity}.Encode()
    };

    [Fact]
    public void OnlyOneBoardEvenInsideAnInstalledAssembly()
    {
        var rows=new[]{Row(1),Row(2,1),Row(3,2),Row(4),Row(5,4),Row(6)}.ToDictionary(r=>r.Id);
        rows[1].ItemType="Computer";
        rows[2].ItemType="Motherboard";
        rows[3].ItemType="CPU";
        rows[4].ItemType="Controller";
        rows[5].ItemType=" motherboard ";
        rows[6].ItemType="Motherboard";
        Assert.Contains("motherboard",Inventory.CheckMove(rows[6],rows[3],"",rows));
        Assert.Contains("motherboard",Inventory.CheckMove(rows[4],rows[1],"",rows));
        Assert.Null(Inventory.CheckMove(rows[2],null,"",rows));
        rows[2].ParentId=null;
        Assert.Equal(2,rows[3].ParentId);
        Assert.Null(Inventory.CheckMove(rows[4],rows[1],"",rows));
        rows[4].ParentId=1;
        Assert.Contains("motherboard",Inventory.CheckMove(rows[2],rows[1],"",rows));
    }

    [Theory]
    [InlineData("Sound card",2)]
    [InlineData("Video card",4)]
    [InlineData("Hard drive",8)]
    [InlineData("Floppy drive",3)]
    [InlineData("Optical drive",4)]
    public void CountsBeyondTypicalBuildsAreSupported(string type,int count)
    {
        var rows=new[]{Row(1)}.ToDictionary(r=>r.Id);
        rows[1].ItemType="Computer";
        foreach(int id in Enumerable.Range(2,count)){
            var part=Row(id);
            part.ItemType=type;
            rows.Add(id,part);
            Assert.Null(Inventory.CheckMove(part,rows[1],"",rows));
            part.ParentId=1;
        }
    }

    [Fact]
    public void CPUAndModulesCanLeaveTheirBoardSeparately()
    {
        var rows=new[]{Row(1),Row(2,1),Row(3,2),Row(4,2,slot:"DIMM 1"),Row(5,2,slot:"DIMM 2")}.ToDictionary(r=>r.Id);
        foreach(int id in new[]{2,3,4}){
            Assert.Null(Inventory.CheckMove(rows[id],null,"",rows));
            rows[id].ParentId=null;
        }
        Assert.Equal(2,rows[5].ParentId);
        Assert.Equal("DIMM 2",rows[5].Slot);
        Assert.Null(Inventory.CheckMove(rows[2],rows[1],"",rows));
    }

    [Fact]
    public void EnforcesCyclesSlotsAndSingleOwner()
    {
        var rows=new[]{Row(1),Row(2,1),Row(3,2,slot:"PCI 1"),Row(4),Row(5,quantity:25)}.ToDictionary(r=>r.Id);
        Assert.NotNull(Inventory.CheckMove(rows[1],rows[3],"",rows));
        Assert.NotNull(Inventory.CheckMove(rows[1],rows[1],"",rows));
        Assert.NotNull(Inventory.CheckMove(rows[3],rows[1],"",rows));
        Assert.NotNull(Inventory.CheckMove(rows[4],rows[2],"pci 1",rows));
        Assert.NotNull(Inventory.CheckMove(rows[5],rows[2],"",rows));
        Assert.Null(Inventory.CheckMove(rows[4],rows[2],"PCI 2",rows));
        rows[4].InInventory=false;
        Assert.NotNull(Inventory.CheckMove(rows[4],rows[2],"",rows));
    }

    [Theory]
    [InlineData("https://www.intel.com/support", true)]
    [InlineData("https://hello:pass@www.example.com/",false)]
    [InlineData("https://127.0.0.1/",false)]
    [InlineData("http://private.local",false)]
    [InlineData("javascript:alert(1)",false)]
    [InlineData("file:///c:/windows",false)]
    [InlineData("data:image/svg+xml,test",false)]
    public void RejectsUnsafeReferences(string url,bool ok) =>
        Assert.Equal(ok,new Details{Sources=url}.Valid());

    [Theory]
    [InlineData(0,false)]
    [InlineData(1,true)]
    [InlineData(1000001,false)]
    [InlineData(-1,false)]
    public void QuantityLimits(int value,bool valid) =>
        Assert.Equal(valid,new Details{Quantity=value}.Valid());

    [Fact]
    public void StockAndListingRules(){
        var empty=new Details{Quantity=0};
        Assert.True(empty.Valid("Electronic components"));
        Assert.False(empty.Valid("PC"));
        Assert.False((empty with {Quantity=-1}).Valid("Electronic components"));
        Assert.False((empty with {ListedOn=new DateOnly(2005,4,1)}).Valid("Electronic components"));
        Assert.False(new Details{ReviewReason="first\nsecond"}.Valid());
        Assert.False(new Details{ReviewReason=new string('v',301)}.Valid());
        var row=Row(2);
        row.Notes="Needs review: Check count.\r\n\r\nOriginal note.";
        row.Details=new Details{Description="Imported from OneNote (source)."}.Encode();
        var (fields,notes)=row.EditableFields();
        Assert.Equal("Check count.",fields.ReviewReason);
        Assert.Equal("Original note.",notes);
        Assert.StartsWith("Needs review:",row.Notes);
    }

    [Fact]
    public void PilotDataIsCompatible(){
        Assert.True(Details.Parse("{}").Valid());
        Assert.Empty(Row(1).PhotoFiles());
        Assert.Equal(1,Details.Parse("{}").Quantity);
    }

    [Fact]
    public void MetadataRoundTrip(){
        var value=new Details{Manufacturer="Intel",Model="Pentium 4",Specs=new(){["L2"]="512 KB",["Bus"]="400 MHz"}};
        var result=Details.Parse(value.Encode());
        Assert.True(result.Valid());
        Assert.Equal("512 KB",result.Specs["L2"]);
        Assert.False(new Details{Specs=new(){["__proto__"]="blocked"}}.Valid());
    }

    [Fact]
    public void ResearchOptInLimits(){
        Assert.False(Research.Valid(new(new(),[],false)));
        Assert.False(Research.Valid(new(new(){["notes"]="private"},[],true)));
        Assert.False(Research.Valid(new(new(){["serial"]="serial"},[],false)));
        Assert.False(Research.Valid(new(new(),["https://example.com/photo"],false)));
        Assert.False(Research.Valid(new(new(){["model"]="OK"},["a","b","c"],false)));
        Assert.True(Research.Valid(new(new(){["spec:Chipset"]="TGUI9680-1"},[],false)));
    }

    [Fact]
    public void UntrustedModelOutputCannotWritePrivateFieldsOrInjectLinks(){
        var data=new[]{
            new {field="model", value="P5A", confidence="high", evidence="printed label"},
            new {field="serial", value="should not change", confidence="high", evidence="bad"},
            new {field="spec:__proto__", value="x", confidence="high", evidence="bad"},
            new {field="spec:Speed", value="1", confidence="certain", evidence="bad"}
        };
        var reply=JsonSerializer.SerializeToElement(new{
            output=new object[]{
                new {action=new {sources=new[]{new{url="javascript:fake()"},new{url="https://www.asus.com/"}}}},
                new {content=new[]{new{text=JsonSerializer.Serialize(data)}}}
            },usage=new {input_tokens=200,output_tokens=140},
            tool_usage=new {web_search=new {num_requests=3}}
        });
        var report=Research.Parse(reply);
        Assert.Equal("P5A",Assert.Single(report.Suggestions).Value);
        Assert.Equal("https://www.asus.com/",Assert.Single(report.Sources));
        Assert.Equal(200,report.InputTokens);
        Assert.Equal(3,report.SearchRequests);
    }
}
