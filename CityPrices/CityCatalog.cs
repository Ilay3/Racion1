using HtmlAgilityPack;
using System.Globalization;
using System.Text.RegularExpressions;
using Racion.Core;

namespace Racion.CityPrices;

// Индекс группирует товары разных видов. Детальная таблица даёт название и цену
// именно выбранной сети. Не читаем цену конкурента из рекламной плашки.
public abstract class CityCatalog(HttpClient http,string merchant,string slug)
{
    const string Site="https://saratov.shopoclick.ru";
    protected abstract string[] Categories {get;}
    public string Source => $"{Site}/magazin/{slug}/produkty";
    static readonly SemaphoreSlim Throttle = new(3);
    static string Clean(string s)=>Regex.Replace(HtmlEntity.DeEntitize(s),@"\s+"," ").Trim();

    async Task<HtmlDocument> Read(string path,CancellationToken ct)
    {
        await Throttle.WaitAsync(ct);
        try
        {
            var doc=new HtmlDocument();
            doc.LoadHtml(await http.GetStringAsync(Site+path,ct));
            return doc;
        }
        finally { Throttle.Release(); }
    }

    public static string? Classify(string group,string title)
    {
        var s=title.ToLowerInvariant().Replace('ё','е');
        bool Is(string pattern)=>Regex.IsMatch(s,pattern);
        if(Is(@"слайсы|злаков|детск|копч|паниров|приправ|наггет|марин|бекон|шоколад|ароматиз|вареная|со вкусом|сгущ|десерт|перепел|добавлени[ея] сахар")) return null;
        return group switch
        {
            "hlopya-myusli-kashi" when Is("овсян|геркулес") && !Is("батончик|каша|мюсли")=>"oats",
            "hlopya-myusli-kashi" when Is("мюсли")=>"muesli",
            "muka-smesi-dlya-vypechki" when Is("мука.*пшен|пшен.*мука")=>"flour",
            "farsh-i-polufabrikaty" when Is(@"^фарш.*(грудк|курин|цыплен|индей)") && !Is("свин|говяд")=>"mince",
            "farsh-i-polufabrikaty" when Is("^фарш.*говяж") && !Is("свин")=>"beef",
            "rybnye-konservy" when Is("^тунец") && !Is("масл|соус")=>"tuna",
            "pechene-pryaniki-vafli" when Is("^печенье")=>"cookie",
            "krupy" when Is("греч") && !Is("хлоп|каш|смесь")=>"buck",
            "krupy" when Is(@"^рис\b|крупа рис")=>"rice",
            "krupy" when Is("чечевиц.*красн|красн.*чечевиц")=>"lentils",
            "yayca" when Is("яйц")=>"egg",
            "moloko" when Is(@"молоко.*2[.,]5\s*%")=>"milk",
            "tvorog" when Is(@"творог.*(?<![.,\d])5\s*%") && !Is("изюм|клубник|малин|ванил")=>"curd",
            "ptica" when Is(@"^голень.*(курин|цыплен)")=>"leg",
            "ptica" when Is(@"^бедро.*(курин|цыплен)")=>"thigh",
            "ptica" when Is("филе.*(курин|цыплен)|курин.*филе")=>"chicken",
            "ptica" when Is("филе.*индей|индей.*филе")=>"turkey",
            "hleb" when Is("ржан|бородин")=>"bread",
            "chay-chernyy" when Is("чай")=>"tea",
            "orehi" when Is("арахис") && !Is("солен")=>"nuts",
            "sahar" when Is("сахар") && !Is("куск|замен|рафинад")=>"sugar",
            "ryba" when Is("скумбр") && !Is("солен|вялен|прян")=>Is("филе")?"fish":"mackerel",
            _=>null
        };
    }

    public IEnumerable<Offer> Parse(HtmlDocument doc,string group,string store,string path,string volume,DateOnly date)
    {
        var image=doc.DocumentNode.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content","");
        image=image?.StartsWith("/img.php?")==true ? Site+HtmlEntity.DeEntitize(image) : null;
        foreach(var row in doc.DocumentNode.SelectNodes("//tbody[@id='productList']/tr[contains(@class,'instock')]")?.AsEnumerable()??[])
        {
            string Field(string css)=>Clean(row.SelectSingleNode($".//td[@class='{css}']")?.InnerText??"");
            if(Field("optionscol").Replace('ё','е')!=merchant)continue;
            string label=Field("desccol");
            if(Classify(group,label) is not {} key)continue;
            int size=Units.Pack(label,key);
            var cost=Units.Number(Field("pricecol").Replace("₽",""));
            bool weight=size==0 && volume=="1 кг" && Kitchen.Foods[key].Unit=="г";
            if(size==0 && !Regex.IsMatch(label,@"\d\s*(г|кг|мл|шт|л)\b"))size=Units.Pack(volume,key);
            if(size==0 || cost<=0)continue;
            yield return new("Саратов",store,key,size,cost,Label:label,Url:Site+path,
                Halal:label.Contains("халяль",StringComparison.OrdinalIgnoreCase),Image:image,
                Weighed:weight,SourceDate:date);
        }
    }

    public async Task<Offer[]> Load(string store,CancellationToken ct)
    {
        var index=await Read($"/magazin/{slug}/produkty",ct);
        var text=Clean(index.DocumentNode.InnerText);
        var updated=Regex.Match(text,@"Цены обновлены\s+(\d{2}\.\d{2}\.\d{4})",RegexOptions.IgnoreCase);
        if (!text.Contains("Саратов") || !DateOnly.TryParseExact(updated.Groups[1].Value,"dd.MM.yyyy",
            CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
            throw new InvalidDataException("Нет даты обновления каталога в Саратове");
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(4));
        if(date<today.AddDays(-3) || date>today)throw new InvalidDataException("Цены устарели");
        var items=new System.Collections.Concurrent.ConcurrentBag<Offer>();
        var paths=index.DocumentNode.Descendants("a").Select(a=>a.GetAttributeValue("href","")).ToHashSet();
        var groups=Categories.Where(c=>paths.Contains($"/magazin/{slug}/{c}"));
        await Parallel.ForEachAsync(groups,new ParallelOptions{MaxDegreeOfParallelism=2,CancellationToken=ct},async (group,cancel)=>
        {
            try
            {
                var list=await Read($"/magazin/{slug}/{group}",cancel);
                var rows=list.DocumentNode.SelectNodes("//tbody[@id='mg2-list']/tr[@data-p]")?.AsEnumerable()??[];
                var candidates=rows.Select(r=>new {
                    Name=Clean(r.GetAttributeValue("data-s","")),
                    Path=r.SelectSingleNode(".//a[@class='mg2-pill']")?.GetAttributeValue("href","")??"",
                    Price=Units.Number(r.GetAttributeValue("data-p","")),
                    Volume=Clean(r.GetAttributeValue("data-v",""))
                }).Where(x=>x.Path.StartsWith("/items/produkty/") && x.Price>0 && Regex.IsMatch(x.Name,group switch {
                    "hlopya-myusli-kashi"=>"хлопья|мюсли", "farsh-i-polufabrikaty"=>"^фарш",
                    "krupy"=>"рис|греч|чечевиц","muka-smesi-dlya-vypechki"=>"^мука",
                    "ptica"=>"бедро|грудка|филе|голень","ryba"=>"скумбр","rybnye-konservy"=>"тунец",
                    "pechene-pryaniki-vafli"=>"^печенье","orehi"=>"арахис",_=>"."
                })).OrderBy(x=>x.Price).DistinctBy(x=>x.Path).Take(group is "krupy" or "moloko" or "ptica"?8:4);
                foreach(var c in candidates)
                {
                    try
                    {
                        var product=await Read(c.Path,cancel);
                        foreach(var item in Parse(product,group,store,c.Path,c.Volume,date)) items.Add(item);
                    }
                    catch(HttpRequestException e) when (e.StatusCode==System.Net.HttpStatusCode.NotFound) { }
                }
            }
            catch(TaskCanceledException) when (!cancel.IsCancellationRequested) { }
            catch(HttpRequestException e) { Console.WriteLine($"{merchant} / {group}: {e.Message}"); }
        });
        return items.DistinctBy(x=>x.Id).OrderBy(x=>x.Price).ToArray();
    }
}
