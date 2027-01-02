using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Azure.Core;

// An explicit provider selection prevents a missing Azure setting from redirecting data to another service.
public sealed class ResearchProvider
{
    public const string Model="gpt-5-nano";
    public string Name {get;}
    public string Deployment {get;}
    public const string Mini="gpt-5-mini";
    public string? MiniDeployment {get;}
    public string SearchModel=>MiniDeployment==null?Model:Mini;

    // The owner configures the deployment alias on the server. Browsers cannot
    // supply a model, endpoint or price, including on an approved request.
    public string Target(bool web)=>web&&MiniDeployment!=null?MiniDeployment:Deployment;
    public decimal TokenEstimate(int input,int output,bool web)
    {
        var mini=web&&MiniDeployment!=null;
        return (input*(mini?0.25m:0.05m)+output*(mini?2.00m:0.40m))/1_000_000m;
    }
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
                var mini=settings["MiniDeployment"]?.Trim();
                if(!string.IsNullOrEmpty(mini)){
                    if(!Regex.IsMatch(mini,@"\A[A-Za-z0-9_-]{1,64}\z")||mini.Equals(Deployment,StringComparison.OrdinalIgnoreCase))return;
                    MiniDeployment=mini;
                }
                endpoint=new Uri($"https://{account}.openai.azure.com/openai/v1/responses");
                credential=testCredential??Access.Identity(config);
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
