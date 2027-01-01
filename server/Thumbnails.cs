using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using ImageMagick;

public sealed partial class PhotoStore
{
    // Never use the originals namespace for a derivative. The source identifier
    // is immutable, so a changed default also changes the thumbnail's address.
    internal const string PreviewFolder="thumbnails/v1/";
    private BlobClient Small(Guid id,string file)=>container.GetBlobClient($"{PreviewFolder}{id:N}/{file}.jpg");
    private static readonly SemaphoreSlim Decode=new(1,1);

    internal static class Renderer
    {
        static Renderer()
        {
            // Bound the decoder on the shared App Service. No disk-backed pixel cache.
            ResourceLimits.Thread=1;
            ResourceLimits.Width=16384;
            ResourceLimits.Height=16384;
            ResourceLimits.ListLength=8; // Include work images used by orientation and scaling.
            ResourceLimits.Memory=320*1024*1024;
            ResourceLimits.Disk=0;
        }

        internal static byte[]? Create(byte[] source,bool full=false)
        {
            // Never pass user-controlled filenames, paths or generic document formats to the decoder.
            if(source.Length is <12 or >20971520)return null;
            var format=Capture.Extension(source) switch {
                ".jpg"=>MagickFormat.Jpeg, ".png"=>MagickFormat.Png, ".webp"=>MagickFormat.WebP,
                ".heic"=>MagickFormat.Heic, ".heif"=>MagickFormat.Heif, ".avif"=>MagickFormat.Avif,
                _=>MagickFormat.Unknown
            };
            if(format==MagickFormat.Unknown)return null;
            var settings=new MagickReadSettings { Format=format,FrameCount=1 };
            var info=new MagickImageInfo(source,settings);
            if(info.Width==0||info.Height==0||(long)info.Width*info.Height>54000000)return null;
            using var image=new MagickImage(source,settings);
            image.AutoOrient();
            if(!full&&(image.Width>384||image.Height>384))image.Thumbnail(384,384);
            image.BackgroundColor=MagickColors.White;
            image.Alpha(AlphaAction.Remove);
            image.ColorSpace=ColorSpace.sRGB;
            image.Strip();
            image.Quality=full?92u:78u;
            return image.ToByteArray(MagickFormat.Jpeg);
        }
    }

    // Called after the catalog commit. A missing cached copy can always be rebuilt.
    public async Task PrepareCover(Guid id,string file)
    {
        try{await Preview(id,file,CancellationToken.None);}
        catch(RequestFailedException){ /* Serve the catalog even if blob storage needs a retry. */ }
        catch(IOException){ /* A failed preview must never roll back a saved original. */ }
        catch(OperationCanceledException){ /* The photo stays linked. */ }
    }

    public async Task<IResult> Thumbnail(Guid id,string file,CancellationToken cancel)
    {
        try{
            var bytes=await Preview(id,file,cancel);
            return bytes==null?Results.NotFound():Results.Bytes(bytes,"image/jpeg");
        }catch(RequestFailedException e) when(e.Status==404){return Results.NotFound();}
    }

    // Most browsers cannot decode an iPhone HEIC. Offer a full-pixel JPEG view
    // only when the catalog requests it. Exports still read the unmodified file.
    public async Task<IResult> Display(Guid id,string file,CancellationToken cancel)
    {
        try{
            var bytes=await Preview(id,file,cancel,full:true);
            return bytes==null?Results.UnprocessableEntity():Results.Bytes(bytes,"image/jpeg");
        }catch(RequestFailedException e) when(e.Status==404){return Results.NotFound();}
    }

    private async Task<byte[]?> Preview(Guid id,string file,CancellationToken cancel,bool full=false)
    {
        var thumb=Small(id,file);
        if(!full){
            try{return (await thumb.DownloadContentAsync(cancel)).Value.Content.ToArray();}
            catch(RequestFailedException e) when(e.Status==404){ /* First use or restored backup. */ }
        }

        await Decode.WaitAsync(cancel);
        try{
            if(!full&&await thumb.ExistsAsync(cancel))return (await thumb.DownloadContentAsync(cancel)).Value.Content.ToArray();
            var original=Blob(id,file);
            if((await original.GetPropertiesAsync(cancellationToken:cancel)).Value.ContentLength is <12 or >20971520)return null;
            var data=(await original.DownloadContentAsync(cancel)).Value.Content.ToArray();
            cancel.ThrowIfCancellationRequested();
            byte[]? jpeg;
            try{jpeg=Renderer.Create(data,full);}
            catch(MagickException){return null;}
            if(full||jpeg==null)return jpeg;
            cancel.ThrowIfCancellationRequested();
            await thumb.UploadAsync(new BinaryData(jpeg),new BlobUploadOptions {
                HttpHeaders=new BlobHttpHeaders { ContentType="image/jpeg" }
            },cancel);
            return jpeg;
        }finally{Decode.Release();}
    }
}
