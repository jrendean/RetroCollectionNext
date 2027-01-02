using Xunit;

public sealed class CollectionRulesTests
{
    [Theory]
    [InlineData("PC","Laptop",true)]
    [InlineData(" Apple "," laptop ",true)]
    [InlineData("Video games","Laptop",false)]
    [InlineData("Electronic components","Laptop",false)]
    [InlineData("PC","Capacitor",false)]
    [InlineData(" Apple ","resistor",false)]
    [InlineData("PC","Game cartridge",false)]
    [InlineData("Apple","CPU",true)]
    [InlineData("Amiga","Game disc",false)]
    [InlineData("Video games","Game controller",true)]
    [InlineData("Video games","Console accessory",true)]
    [InlineData("PC","Game controller",false)]
    [InlineData("Electronic components","Console accessory",false)]
    [InlineData("Video games","Game cartridge",true)]
    [InlineData("Electronic components","CaPacitor ",true)]
    [InlineData("Electronic components","Computer",false)]
    [InlineData("Video games","Resistor",false)]
    [InlineData("PC","",true)]
    [InlineData("Bench tools","Oscilloscope",true)]
    public void TypesRespectCatalogFamilies(string collection,string type,bool allowed)
        => Assert.Equal(allowed,CollectionRules.Compatible(collection,type));

    [Theory]
    [InlineData("Working")]
    [InlineData("Tested")]
    [InlineData("Needs repair")]
    [InlineData("Repaired")]
    [InlineData("Faulty")]
    public void RepairAndTestHistoryUsesStableValues(string state)
    {
        var data=new Details{Condition=state};
        Assert.True(data.Valid());
        Assert.Equal(state,Details.Parse(data.Encode()).Condition);
        Assert.False(ItemConditions.ValidLabel("Needs review"));
        Assert.True(ItemConditions.ValidLabel("Pending bench test"));
    }
}
