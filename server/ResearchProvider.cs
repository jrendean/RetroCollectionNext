using Azure.Storage.Blobs;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Azure.Core;

// An explicit provider selection prevents a missing Azure setting from redirecting data to another service.
public sealed class ResearchProvider
{
    public const string Model="gpt-5-nano";
    public string Name {get;}
    public ResearchQuota? Quota {get;}
    public string Deployment {get;}
    public bool Enabled {get;}
    public bool Simulated=>Name=="Simulation";
    public decimal SearchPrice=>Name=="Azure OpenAI"?0.007m:0.010m;
    private readonly Uri? endpoint;
    private readonly TokenCredential? credential;
    private readonly string? key;

    public ResearchProvider(IConfiguration config,bool local,TokenCredential? testCredential=null)
    {
        var settings=config.GetSection("Research");
        Deployment=Model;
        Name=settings["Provider"]??"OpenAI";
        // Ignore stale launch profiles and inherited keys before constructing any live client.
        if(local&&Name!="Simulation")return;
        if(!settings.GetValue<bool>("Enabled"))return;
        switch(Name){
            case "Simulation" when local:
                Enabled=true;
                break;
            case "AzureOpenAI":
                Name="Azure OpenAI";
                var account=settings["AzureResourceName"]??"";
                if(!Regex.IsMatch(account,@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,62}[a-zA-Z0-9]\z"))return;
                Deployment=settings["Deployment"]??Model;
                if(!Regex.IsMatch(Deployment,@"\A[A-Za-z0-9_-]{1,64}\z"))return;
                endpoint=new Uri($"https://{account}.openai.azure.com/openai/v1/responses");
                var counter=settings["QuotaAccount"]??"";
                if(!Regex.IsMatch(counter,@"\A[a-z0-9]{3,24}\z"))return;
                credential=testCredential??Access.Identity(config);
                Quota=new ResearchQuota(new BlobContainerClient(new Uri($"https://{counter}.blob.core.windows.net/approvals"),credential));
                Enabled=true;
                break;
            case "OpenAI":
                endpoint=new Uri("https://api.openai.com/v1/responses");
                key=settings["ApiKey"];
                Enabled=!string.IsNullOrWhiteSpace(key);
                break;
        }
    }

    public async Task<HttpRequestMessage> Request(CancellationToken cancellation)
    {
        if(!Enabled||endpoint==null)throw new InvalidOperationException();
        string bearer;
        if(credential!=null){
            var token=await credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]),cancellation);
            bearer=token.Token;
        }else bearer=key!;
        return new HttpRequestMessage(HttpMethod.Post,endpoint){
            Headers={Authorization=new AuthenticationHeaderValue("Bearer",bearer)}
        };
    }
}
