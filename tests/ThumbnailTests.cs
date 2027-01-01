using ImageMagick;
using Xunit;

public class ThumbnailTests
{
    [Fact]
    public void ThumbnailUsesDisplayOrientationAndStripsPrivateProfiles()
    {
        using var source=new MagickImage(MagickColors.ForestGreen,1200,600);
        var info=new ExifProfile();
        info.SetValue(ExifTag.Orientation,(ushort)6);
        info.SetValue(ExifTag.Artist,"Sample owner");
        source.SetProfile(info);
        source.Orientation=Orientation.RightTop;
        var bytes=source.ToByteArray(MagickFormat.Jpeg);
        var reduced=PhotoStore.Renderer.Create(bytes);
        Assert.NotNull(reduced);
        using var result=new MagickImage(reduced);
        Assert.Equal(192u,result.Width);
        Assert.Equal(384u,result.Height);
        Assert.Equal(MagickFormat.Jpeg,result.Format);
        Assert.Null(result.GetExifProfile());
        var large=PhotoStore.Renderer.Create(bytes,full:true);
        Assert.NotNull(large);
        using var originalSize=new MagickImage(large);
        Assert.Equal(600u,originalSize.Width);
        Assert.Equal(1200u,originalSize.Height);
        Assert.Null(originalSize.GetExifProfile());
        Assert.Null(PhotoStore.Renderer.Create(new byte[12]));
    }
}
