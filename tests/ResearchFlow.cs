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
        builder.Configuration["Research:CallsPerDay"]=simulate?"2":"15";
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
        var key=Guid.NewGuid();
        async Task<Approval> Quote(){
            var input=new ReviewInput(new(){["model"]="486"},[],true,key);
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

        using var scope=app.Services.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<Catalog>();
        Assert.Equal(2,await db.ResearchRuns.CountAsync(r=>r.ItemId==null&&r.Mode!="Simulation"));
        async Task<int> Used(){
            var status=await api.GetFromJsonAsync<JsonElement>(path.TrimEnd('/'));
            Assert.Equal(15,status.GetProperty("daily").GetInt32());
            return status.GetProperty("count").GetInt32();
        }
        // The simulation, prior UTC day and legacy blocked attempts must not be charged.
        var today=DateTime.UtcNow.Date;
        db.Add(new ResearchRun {Id=Guid.NewGuid(),CreatedUtc=today.AddTicks(-1),Mode="Web",Outcome="Completed"});
        db.Add(new ResearchRun {Id=Guid.NewGuid(),Mode="Identify",Outcome="Blocked"});
        await db.SaveChangesAsync();
        Assert.Equal(2,await Used()); // one completed, one failed
        for(int i=0;i<12;i++)
            db.Add(new ResearchRun {Id=Guid.NewGuid(),CreatedUtc=today,Mode="Identify"});
        await db.SaveChangesAsync();
        Assert.Equal(14,await Used());

        // Competing approvals use independent SQL connections. Only one can reach the fake provider.
        var tickets=await Task.WhenAll(Enumerable.Range(0,6).Select(_=>Quote()));
        var results=await Task.WhenAll(tickets.Select(async ticket=>{
            using var response=await api.PostAsJsonAsync(path+"check",ticket);
            return response.StatusCode;
        }));
        Assert.Equal(1,results.Count(code=>code==HttpStatusCode.BadRequest));
        Assert.Equal(5,results.Count(code=>code==HttpStatusCode.Conflict));
        Assert.Equal(3,provider.Calls);
        Assert.Equal(15,await Used());
        Assert.DoesNotContain(await db.Drafts.ToListAsync(),d=>!d.InInventory);
        var created=new Draft {
            RequestId=key,InInventory=true,Collection="PC",ItemType="CPU",Location="",Notes="",Photos="",
            Details=new Details{Model="486DX"}.Encode()
        };
        var wrong=await db.Drafts.FirstAsync();
        await Research.Link(db,wrong,[first.Ticket]);
        var approved=await db.ResearchRuns.SingleAsync(r=>r.Id==first.Ticket);
        Assert.Null(approved.AppliedUtc);
        Assert.Equal(key,approved.PendingKey);
        await Research.Link(db,created,[first.Ticket]);
        db.Add(created);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var attached=await db.ResearchRuns.Where(x=>x.ItemId==created.Id).ToListAsync();
        Assert.Equal(3,attached.Count);
        Assert.NotNull(attached.Single(r=>r.Id==first.Ticket).AppliedUtc);
        Assert.All(attached,r=>Assert.Null(r.PendingKey));
        Assert.All(attached.Where(r=>r.Outcome!="Completed"),r=>Assert.Null(r.AppliedUtc));
        Assert.Equal(15,await Used());
    }

    private sealed class FakeProvider : HttpMessageHandler
    {
        private int calls;
        public int Calls=>Volatile.Read(ref calls);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            Assert.Equal("api.openai.com",request.RequestUri!.Host);
            var data=await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Assert.False(data.GetProperty("store").GetBoolean());
            Assert.Equal(1,data.GetProperty("max_tool_calls").GetInt32());
            Assert.Equal("required",data.GetProperty("tool_choice").GetString());
            if(Interlocked.Increment(ref calls)>1)throw new HttpRequestException("private error");
            var text=JsonSerializer.Serialize(new[]{new {field="model",value="486DX",confidence="high",evidence="Package"}});
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new{
                output=new[]{new {content=new[]{new{text}}}},usage=new{input_tokens=100,output_tokens=10}
            })};
        }
    }
}
