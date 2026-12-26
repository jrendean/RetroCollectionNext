using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

internal static class ResearchFlow
{
    // Use a separate HTTP pipeline. Even if a real key is present, the handler cannot reach a provider.
    internal static async Task Verify(string connection)
    {
        await Exercise(connection,true);
        await Exercise(connection,false);
    }

    private static async Task Exercise(string connection,bool simulate)
    {
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["Research:Enabled"]="true";
        builder.Configuration["Research:Provider"]=simulate?"Simulation":"OpenAI";
        builder.Configuration["Research:ApiKey"]="mock";
        builder.Configuration["Research:CallsPerDay"]="2";
        builder.Configuration["Research:AllowSearch"]="true";
        builder.Services.AddDbContext<Catalog>(o=>o.UseSqlServer(connection));
        var provider=new FakeProvider();
        builder.Services.AddHttpClient("research").ConfigurePrimaryHttpMessageHandler(()=>provider);
        builder.Services.AddSingleton(new ResearchProvider(builder.Configuration,simulate));
        builder.Services.AddSingleton<Research>();
        await using var app=builder.Build();
        app.Services.GetRequiredService<Research>().Map(app);
        await app.StartAsync();
        using var api=app.GetTestClient();
        const string path="/api/research/";
        async Task<Approval> Quote(){
            var input=new ReviewInput(new(){["model"]="486"},[],true);
            using var response=await api.PostAsJsonAsync(path+"quote",input);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<Approval>())!;
        }
        var first=await Quote();
        Assert.Equal(0,provider.Calls);
        using var success=await api.PostAsJsonAsync(path+"check",first);
        success.EnsureSuccessStatusCode();
        var report=await success.Content.ReadFromJsonAsync<Report>();
        if(simulate){
            Assert.Equal("Example 486DX",Assert.Single(report!.Suggestions).Value);
            Assert.Equal(0,provider.Calls);
            return;
        }
        Assert.Equal("486DX",Assert.Single(report!.Suggestions).Value);
        Assert.Equal(HttpStatusCode.Conflict,(await api.PostAsJsonAsync(path+"check",first)).StatusCode);
        using var failure=await api.PostAsJsonAsync(path+"check",await Quote());
        Assert.Equal(HttpStatusCode.BadRequest,failure.StatusCode);
        Assert.DoesNotContain("private error",await failure.Content.ReadAsStringAsync());
        using var blocked=await api.PostAsJsonAsync(path+"check",await Quote());
        Assert.Equal(HttpStatusCode.Conflict,blocked.StatusCode);
        Assert.Equal(2,provider.Calls);
        using var scope=app.Services.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<Catalog>();
        Assert.Equal(2,await db.ResearchRuns.CountAsync(r=>r.ItemId==null&&r.Mode!="Simulation"));
        Assert.DoesNotContain(await db.Drafts.ToListAsync(),d=>!d.InInventory);
    }

    private sealed class FakeProvider : HttpMessageHandler
    {
        public int Calls {get;private set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            Assert.Equal("api.openai.com",request.RequestUri!.Host);
            var data=await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Assert.False(data.GetProperty("store").GetBoolean());
            Assert.Equal(1,data.GetProperty("max_tool_calls").GetInt32());
            Assert.Equal("required",data.GetProperty("tool_choice").GetString());
            if(++Calls>1)throw new HttpRequestException("private error");
            var text=JsonSerializer.Serialize(new[]{new {field="model",value="486DX",confidence="high",evidence="Package"}});
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new{
                output=new[]{new {content=new[]{new{text}}}},usage=new{input_tokens=100,output_tokens=10}
            })};
        }
    }
}
