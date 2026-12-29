using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.VisualBasic.FileIO;
using Racion.Magnit;

namespace Racion.Web;

public sealed class Locations(IHttpClientFactory factory, IMemoryCache cache)
{
    public record City(string Name,string Town,string Region,string? Site);
    public record Addresses(string[] Items,bool More);
    public static readonly Dictionary<string,string> Chains=new()
    {
        ["magnit"]="Магнит",["pyaterochka"]="Пятёрочка",["chizhik"]="Чижик"
    };

    async Task<string> read(string in_url,CancellationToken in_ct)
    {
        try { return await factory.CreateClient("city").GetStringAsync(in_url,in_ct); }
        catch(Exception e) when(!in_ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
        {
            Console.WriteLine(e.Message);
            return "";
        }
    }

    public static City[] parseCities(string in_csv,string in_html)
    {
        var doc=new HtmlDocument();
        doc.LoadHtml(in_html);
        var sites=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var link in doc.DocumentNode.Descendants("a"))
        {
            var url=link.GetAttributeValue("href","").TrimEnd('/');
            if(Regex.IsMatch(url,@"^https://(?:[a-z0-9-]+\.)?shopoclick\.ru$") &&
                link.InnerText.Trim() is {Length:>0} name && Regex.IsMatch(name,@"^[А-ЯЁ][а-яёА-ЯЁ -]+$"))
                sites.TryAdd(name,url);
        }
        sites.TryAdd("Саратов","https://saratov.shopoclick.ru");
        var towns=new HashSet<(string Town,string Region)>();
        using var parser=new TextFieldParser(new StringReader(in_csv));
        parser.SetDelimiters(",");
        parser.ReadFields();
        while(!parser.EndOfData)
        {
            if(parser.ReadFields() is not {Length:>=10} row)continue;
            var town=row[9];
            if(row.Length>11 && row[11].Length>0)town=row[11];
            if(town.Length==0)town=row[0].Split("г ").Last().Trim();
            if(town.Length>0)towns.Add((town,row[5]));
        }
        foreach(var town in sites.Keys.Concat(Retail.Shops.Select(s=>s.City)))
            if(!towns.Any(t=>t.Town==town))towns.Add((town,""));
        return towns.GroupBy(t=>t.Town).SelectMany(g=>g.Select(t=>new City(
            g.Count()>1?$"{t.Town} ({t.Region})":t.Town,t.Town,t.Region,
            g.Count()==1?sites.GetValueOrDefault(t.Town):null)))
            .OrderBy(c=>c.Name,StringComparer.Create(new("ru-RU"),true)).ToArray();
    }

    public async Task<City[]> cities(CancellationToken in_ct)
    {
        if(cache.TryGetValue("locations",out City[]? saved) && saved!=null)return saved;
        var csv=read("https://raw.githubusercontent.com/hflabs/city/master/city.csv",in_ct);
        var html=read("https://shopoclick.ru/",in_ct);
        await Task.WhenAll(csv,html);
        var result=parseCities(await csv,await html);
        return cache.Set("locations",result,result.Length>100 && result.Count(c=>c.Site!=null)>1
            ? TimeSpan.FromDays(1):TimeSpan.FromMinutes(2));
    }

    public async Task<Shop[]> shops(City in_city,CancellationToken in_ct)
    {
        var points=Retail.Shops.Where(s=>s.City==in_city.Name).ToList();
        if(in_city.Site==null)return points.ToArray();
        var key="chains:"+in_city.Site;
        if(!cache.TryGetValue(key,out string? html) || html==null)
        {
            html=await read(in_city.Site+"/",in_ct);
            if(html.Length>0)cache.Set(key,html,TimeSpan.FromHours(6));
        }
        foreach(var (slug,name) in Chains)
        {
            if(slug=="magnit" && points.Count>0)continue;
            if(!html.Contains($"href=\"/magazin/{slug}\"") && !(html.Length==0 && in_city.Name=="Саратов"))continue;
            points.Add(new(in_city.Name,$"{name} · {in_city.Name}","",in_city.Site,
                $"{slug}-{new Uri(in_city.Site).Host}"));
        }
        return points.ToArray();
    }

    async Task<string?> directory(City in_city,CancellationToken in_ct)
    {
        var key="directory:"+in_city.Name;
        if(cache.TryGetValue(key,out string? saved))return saved;
        var home=new Uri("https://jsprav.ru/");
        using var handler=new HttpClientHandler();
        using var client=new HttpClient(handler){BaseAddress=home,Timeout=TimeSpan.FromSeconds(12)};
        using var response=await client.GetAsync("/",in_ct);
        response.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Referrer=home;
        client.DefaultRequestHeaders.Add("X-Requested-With","XMLHttpRequest");
        client.DefaultRequestHeaders.Add("X-CSRFToken",handler.CookieContainer.GetCookies(home)["csrftoken"]?.Value);
        using var results=await client.PostAsJsonAsync("api/cities/",new {q=in_city.Town},in_ct);
        results.EnsureSuccessStatusCode();
        var list=await results.Content.ReadFromJsonAsync<JsonElement[]>(in_ct);
        foreach(var item in list??[])
        {
            if(item.GetProperty("name").GetString()!=in_city.Town)continue;
            if(in_city.Name!=in_city.Town && !item.GetProperty("region").GetString()!.Contains(in_city.Region))continue;
            var host=new Uri(item.GetProperty("url").GetString()!).Host;
            if(Regex.IsMatch(host,@"^[a-z0-9-]+\.jsprav\.ru$"))
                return cache.Set(key,"https://"+host,TimeSpan.FromDays(1));
        }
        return null;
    }

    public async Task<Addresses> addresses(City in_city,string in_chain,int in_page,CancellationToken in_ct)
    {
        var key=$"addresses:{in_city.Name}:{in_chain}:{in_page}";
        if(cache.TryGetValue(key,out Addresses? saved) && saved!=null)return saved;
        var directoryKey="directory:"+in_city.Name;
        // У двух справочников часто совпадает поддомен. До проверки города это только подсказка.
        if(in_page==1 && in_city.Site!=null && in_city.Name==in_city.Town &&
            !cache.TryGetValue(directoryKey,out _) &&
            Regex.Match(new Uri(in_city.Site).Host,@"^([a-z0-9-]+)\.shopoclick\.ru$") is {Success:true} match)
        {
            var candidate=$"https://{match.Groups[1].Value}.jsprav.ru";
            try
            {
                var first=await loadAddresses(candidate,in_chain,1,in_city.Town,in_ct);
                if(first.Items.Length>0)
                {
                    cache.Set(directoryKey,candidate,TimeSpan.FromDays(1));
                    return cache.Set(key,first,TimeSpan.FromHours(6));
                }
            }
            catch(Exception e) when(!in_ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
            {
                Console.WriteLine(e.Message);
            }
        }
        var site=await directory(in_city,in_ct);
        if(site==null)return new([],false);
        var result=await loadAddresses(site,in_chain,in_page,null,in_ct);
        return result.Items.Length==0?result:cache.Set(key,result,TimeSpan.FromHours(6));
    }

    async Task<Addresses> loadAddresses(string in_site,string in_chain,int in_page,string? in_town,CancellationToken in_ct)
    {
        var slug=in_chain=="pyaterochka"?"piatiorochka":in_chain;
        var path=$"{in_site}/chain-{slug}/";
        using var request=new HttpRequestMessage(HttpMethod.Get,in_page==1?path:$"{path}page-{in_page}/");
        if(in_page>1)request.Headers.Add("X-Requested-With","XMLHttpRequest");
        using var response=await factory.CreateClient("city").SendAsync(request,in_ct);
        if(response.StatusCode==System.Net.HttpStatusCode.NotFound)return new([],false);
        response.EnsureSuccessStatusCode();
        if(in_town!=null && response.RequestMessage?.RequestUri?.Host!=new Uri(in_site).Host)return new([],false);
        return parseAddresses(await response.Content.ReadAsStringAsync(in_ct),in_town);
    }

    public static Addresses parseAddresses(string in_html,string? in_town)
    {
        var doc=new HtmlDocument();
        doc.LoadHtml(in_html);
        if(in_town!=null)
        {
            var title=doc.DocumentNode.Descendants("title").FirstOrDefault()?.InnerText??"";
            if(!title.Contains($" {in_town} - ",StringComparison.OrdinalIgnoreCase))return new([],false);
        }
        var items=doc.DocumentNode.Descendants("a").Where(n=>n.HasClass("chain-org-table__tr"))
            .SelectMany(n=>n.Descendants("div")).Where(n=>n.HasClass("chain-org-table-address"))
            .Select(n=>HtmlEntity.DeEntitize(n.InnerText).Trim()).Where(s=>s.Length>0).Distinct().ToArray();
        var more=doc.DocumentNode.Descendants("a").Any(n=>n.HasClass("chain-org-next-link"));
        return new(items,more);
    }
}
