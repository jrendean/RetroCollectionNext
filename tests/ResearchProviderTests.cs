using Azure.Core;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class ResearchProviderTests
{
    [Fact]
    public async Task AzureUsesOnlyAnEntraTokenForTheConfiguredAccount()
    {
        var config=new ConfigurationManager();
        config["Research:Provider"]="AzureOpenAI";
        config["Research:ApiKey"]="unused";
        config["Research:AzureResourceName"]="catalog-demo";
        config["Research:Deployment"]="catalog-nano";
        Assert.False(new ResearchProvider(config,true).Enabled);
        config["Research:Enabled"]="true";
        Assert.False(new ResearchProvider(config,true).Enabled);
        config["Research:QuotaAccount"]="quotatest";
        Assert.False(new ResearchProvider(config,true,new FakeCredential()).Enabled);
        var azure=new ResearchProvider(config,false,new FakeCredential());
        Assert.True(azure.Enabled);
        using var request=await azure.Request(default);
        Assert.Equal("https://catalog-demo.openai.azure.com/openai/v1/responses",request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer test-access-token",request.Headers.Authorization!.ToString());
        Assert.Equal("catalog-nano",azure.Deployment);
        Assert.Equal(0.007m,azure.SearchPrice);
        config["Research:AzureResourceName"]="other.example/redirect";
        Assert.False(new ResearchProvider(config,false).Enabled);
        config["Research:Provider"]="OpenAI";
        Assert.False(new ResearchProvider(config,true).Enabled);
        config["Research:Provider"]="Simulation";
        Assert.False(new ResearchProvider(config,false).Enabled);
        var simulation=new ResearchProvider(config,true);
        Assert.True(simulation.Simulated);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>simulation.Request(default));
    }

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context,CancellationToken cancellationToken)
        {
            Assert.Equal("https://ai.azure.com/.default",Assert.Single(context.Scopes));
            return new("test-access-token",DateTimeOffset.UtcNow.AddMinutes(10));
        }
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context,CancellationToken cancellationToken)
            =>ValueTask.FromResult(GetToken(context,cancellationToken));
    }
}
