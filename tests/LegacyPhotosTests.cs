using Xunit;

public sealed class LegacyPhotosTests
{
    [Fact]
    public void ImportStaysInsideTheCataloguedFolder()
    {
        var fixture=Directory.CreateTempSubdirectory("retro-images-");
        try{
            var root=fixture.FullName;
            var id=Guid.NewGuid();
            var folder=Directory.CreateDirectory(Path.Combine(root,id.ToString("N"))).FullName;
            var valid=Path.Combine(folder,"board.jpg");
            File.WriteAllText(valid,"fixture");
            File.WriteAllText(Path.Combine(folder,"other.jpg"),"unlisted");
            File.WriteAllText(Path.Combine(folder,"board.txt"),"unsupported");
            var outside=Path.Combine(root,"private.jpg");
            File.WriteAllText(outside,"outside");
            var unrelated=Directory.CreateDirectory(Path.Combine(root,Guid.NewGuid().ToString("N")));
            File.WriteAllText(Path.Combine(unrelated.FullName,"board.jpg"),"different item");
            var known=new Dictionary<Guid,HashSet<string>>{
                [id]=["board.jpg","board.txt","../private.jpg",@"..\private.jpg",outside]
            };
            Assert.Equal((id,valid),Assert.Single(PhotoStore.LocalOriginals(root,known)));
        }finally{fixture.Delete(true);}
    }
}
