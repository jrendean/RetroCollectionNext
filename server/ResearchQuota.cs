using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

// A separate keyless container holds empty UTC slot markers. No catalog data crosses environments.
public sealed class ResearchQuota(BlobContainerClient container)
{
    private static string Prefix(DateTime utc)=>utc.ToString("yyyy-MM-dd/",System.Globalization.CultureInfo.InvariantCulture);

    public async Task<int> Used(DateTime utc,CancellationToken cancellation)
    {
        var count=0;
        await foreach(var marker in container.GetBlobsAsync(BlobTraits.None,BlobStates.None,prefix:Prefix(utc),cancellationToken:cancellation))
            count++;
        return count;
    }

    public async Task<bool> Reserve(DateTime utc,int limit,CancellationToken cancellation)
    {
        // Conditional creation is atomic even when Aspire and App Service approve concurrently.
        for(int slot=1;slot<=limit;slot++){
            var marker=container.GetBlobClient(Prefix(utc)+slot);
            try{
                await marker.UploadAsync(BinaryData.Empty,overwrite:false,cancellationToken:cancellation);
                return true;
            }catch(RequestFailedException e) when(e.ErrorCode==BlobErrorCode.BlobAlreadyExists){
                continue;
            }
        }
        return false;
    }
}
