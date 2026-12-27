using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

public sealed record Details
{
    public string Title {get;init;} = "";
    public string Manufacturer {get;init;} = "";
    public string Model {get;init;} = "";
    public string Revision {get;init;} = "";
    public string PartNumber {get;init;} = "";
    public string Serial {get;init;} = "";
    public string Condition {get;init;} = "Untested";
    public string Description {get;init;} = "";
    public string Sources {get;init;} = "";
    public int Quantity {get;init;} = 1;
    // Optional per-copy fields. Omit defaults so existing shared model signatures stay stable.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ReviewReason {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? ListedOn {get;init;}
    public Dictionary<string,string> Specs {get;init;} = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static Details Parse(string json) => JsonSerializer.Deserialize<Details>(json,Json)!;
    public string Encode() => JsonSerializer.Serialize(this,Json);

    public bool Valid(string collection="") =>
        Title is {Length:<=150} && Manufacturer is {Length:<=90} && Model is {Length:<=120}
        && Revision is {Length:<=64} && PartNumber is {Length:<=120} && Serial is {Length:<=128}
        && CollectionRules.ValidCondition(Condition)
        && Description is {Length:<=3000} && Quantity is >=0 and <=1000000
        && (Quantity>0 || CollectionRules.IsComponent(collection))
        && (ReviewReason==null || (ReviewReason.Length<=300 && !string.IsNullOrWhiteSpace(ReviewReason) && !ReviewReason.Any(char.IsControl)))
        && (ListedOn==null || (!CollectionRules.IsComponent(collection) && ListedOn.Value.Year>=1900 &&
            ListedOn.Value<=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))))
        && Sources is {Length:<=4000} && Sources.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).All(SafeUrl)
        && Specs is {Count:<=40} && Specs.All(p=>ValidSpecKey(p.Key)&&p.Value is {Length:<=300});

    public static bool ValidSpecKey(string key) => key.Trim().Length is >0 and <=60 &&
        !key.Any(char.IsControl) && key is not ("__proto__" or "prototype" or "constructor");

    // References are hyperlinks for a person. The API never fetches user-submitted URLs.
    public static bool SafeUrl(string url) => Uri.TryCreate(url,UriKind.Absolute,out var uri) &&
        uri.Scheme=="https" && uri.UserInfo.Length==0 && uri.HostNameType==UriHostNameType.Dns &&
        uri.Host.Contains('.') && !uri.IsLoopback && !url.Contains('\\') && !url.Any(char.IsControl);
}

public sealed class Movement
{
    [System.ComponentModel.DataAnnotations.MaxLength(128)]
    public string? Actor {get;set;}
    public int Id {get;set;}
    public int ItemId {get;set;}
    public DateTime CreatedUtc {get;set;}=DateTime.UtcNow;
    public required string Description {get;set;}
}

public sealed class ResearchRun
{
    public Guid? PendingKey {get;set;}
    public DateTime? AppliedUtc {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public Draft? Item {get;set;}
    public Guid Id {get;set;}
    public int? ItemId {get;set;}
    public DateTime CreatedUtc {get;set;}=DateTime.UtcNow;
    public required string Mode {get;set;}
    public string Outcome {get;set;}="Reserved";
    public int InputTokens {get;set;}
    public int OutputTokens {get;set;}
}
