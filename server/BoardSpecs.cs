using System.Text.RegularExpressions;

// Keep the catalog's human-readable spec values in exports, model definitions and
// old clients. Each counted row occupies one line. The picker stores only its type.
internal static partial class BoardSpecs
{
    internal static bool Layout(string name)=>name is "RAM sockets" or "RAM" or "Expansion slots";
    internal static string List(string name)=>name=="RAM"?"RAM sockets":name;

    [GeneratedRegex(@"^([1-9][0-9]{0,2}) × ([^\r\n·]{1,100})(?: · ([0-9]{1,7}(?:\.[0-9]{1,3})?) (KB|MB|GB))?$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)]
    private static partial Regex Counted();

    private static bool Row(string name,string line,out string type)
    {
        var match=Counted().Match(line);
        type=match.Groups[2].Value;
        return match.Success&&type.Trim()==type && !type.Any(char.IsControl) &&
          (name=="RAM"?decimal.TryParse(match.Groups[3].Value,System.Globalization.NumberStyles.AllowDecimalPoint,
               System.Globalization.CultureInfo.InvariantCulture,out var size)&&size>0:!match.Groups[3].Success);
    }

    internal static bool Valid(string itemType,Dictionary<string,string> fields)
    {
        if(itemType!="Motherboard")return true;
        foreach(var (name,value) in fields){
            if(!Layout(name)||!value.Contains(" × "))continue;
            var rows=value.Split('\n');
            if(rows.Length>16||!rows.All(row=>Row(name,row,out _)))return false;
        }
        return true;
    }

    internal static IEnumerable<(string Field,string Value)> Options(string type,string field,string value)
    {
        if(type!="Motherboard"||!Layout(field)){
            yield return (field,value.Trim());yield break;
        }
        if(!value.Contains(" × ")&&!value.Contains('\n')){
            yield return (field,value.Trim());yield break;
        }
        foreach(var row in value.Split('\n'))
            if(Row(field,row,out var name))yield return (List(field),name);
    }

    internal static bool RefersTo(Details d,string field,string option,string type)=>type=="Motherboard"&&
        Layout(field)&&d.Specs.Any(p=>List(p.Key)==field&&p.Value.Split('\n').Any(row=>
            Row(p.Key,row,out var name)&&name.Equals(option,StringComparison.OrdinalIgnoreCase)));

    internal static bool Replace(Details d,string field,string before,string after)
    {
        foreach(var (key,stored) in d.Specs.ToArray()){
            if(List(key)!=field)continue;
            var rows=new List<string>();
            foreach(var row in stored.Split('\n')){
                if(!Row(key,row,out var name)||!name.Equals(before,StringComparison.OrdinalIgnoreCase)){
                    rows.Add(row);continue;
                }
                if(after.Length==0)continue;
                var start=row.IndexOf(" × ",StringComparison.Ordinal)+3;
                rows.Add(row[..start]+after+row[(start+name.Length)..]);
            }
            var value=string.Join('\n',rows);
            if(value.Length>300)return false;
            if(value=="")d.Specs.Remove(key);
            else d.Specs[key]=value;
        }
        return true;
    }
}
