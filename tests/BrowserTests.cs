using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

public sealed class BrowserTests
{
    [Fact]
    public async Task CatalogWorkflows()
    {
        // Ordinary unit tests can run offline. The release gate also requires browser reports.
        if (Environment.GetEnvironmentVariable("CATALOG_INTEGRATION") != "true") return;
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var sql = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__Catalog"));
        Assert.Contains(sql.DataSource.Split(',')[0], new[] {"localhost","127.0.0.1","tcp:localhost","tcp:127.0.0.1"});
        sql.InitialCatalog = "Checks_" + Guid.NewGuid().ToString("N");
        var photos = Environment.GetEnvironmentVariable("ConnectionStrings__photos") ?? "";
        Assert.True(photos.StartsWith("UseDevelopmentStorage=true",StringComparison.OrdinalIgnoreCase)
            || photos.Contains("BlobEndpoint=http://127.0.0.1:",StringComparison.OrdinalIgnoreCase)
            || photos.Contains("BlobEndpoint=http://localhost:",StringComparison.OrdinalIgnoreCase));
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{
            ApplicationName=typeof(Program).Assembly.GetName().Name,
            ContentRootPath=Path.Combine(root,"server"), WebRootPath=Path.Combine(root,"work","browser-site"),
            EnvironmentName="Development"
        });
        builder.Configuration["ConnectionStrings:Catalog"]=sql.ConnectionString;
        builder.Configuration["ConnectionStrings:photos"]=photos;
        builder.Configuration["LocalTrial"]="true";
        builder.Configuration["TrialPort"]="7744";
        builder.Configuration["LanAddress"]="127.0.0.1";
        builder.Configuration["Research:Enabled"]="false";
        builder.Logging.ClearProviders();
        await using var app=await Program.Create(builder);
        // Development static asset manifests can take precedence over an alternate web root.
        app.Environment.WebRootFileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(
            Path.Combine(root,"work","browser-site"));
        var original=Console.Out;
        using var output=new StringWriter();
        try{
            Console.SetOut(output);
            await app.StartAsync();
        }finally{Console.SetOut(original);}
        var pin=Regex.Match(output.ToString(),@"Pairing code (\d{8})").Groups[1].Value;
        Assert.Equal(8,pin.Length);
        foreach(var script in new[]{"collections-check.cjs","acceptance.cjs"}){
            var run=new ProcessStartInfo("node"){
                WorkingDirectory=root, UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true
            };
            run.ArgumentList.Add("web/"+script);
            run.Environment.Clear();
            foreach(var key in new[]{"PATH","SystemRoot","USERPROFILE","HOME","TMP","TEMP","LOCALAPPDATA","ProgramFiles","ProgramFiles(x86)","CI","PLAYWRIGHT_BROWSERS_PATH"})
                if(Environment.GetEnvironmentVariable(key) is string value)run.Environment[key]=value;
            run.Environment["CATALOG_TEST_CODE"]=pin;
            run.Environment["CATALOG_COVERAGE"]="true";
            using var child=Process.Start(run)!;
            var stdout=child.StandardOutput.ReadToEndAsync();
            var stderr=child.StandardError.ReadToEndAsync();
            using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(4));
            try{await child.WaitForExitAsync(limit.Token);}
            finally{if(!child.HasExited)child.Kill(true);}
            Assert.True(child.ExitCode==0,((await stdout)+(await stderr)).Replace(pin,"[redacted]"));
        }
        await app.StopAsync();
        await ResearchFlow.Verify(sql.ConnectionString);
    }
}
