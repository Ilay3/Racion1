using HtmlAgilityPack;
using System.Globalization;
using System.Text.RegularExpressions;
using Racion.Core;

namespace Racion.CityPrices;

// Индекс группирует товары разных видов. Детальная таблица даёт название и цену
// именно выбранной сети. Не читаем цену конкурента из рекламной плашки.
public class CityCatalog(HttpClient http,string merchant,string slug,string city="Саратов",string site="https://saratov.shopoclick.ru")
{
    readonly string Site=site;
    protected virtual string[] Categories => [
        "hlopya-myusli-kashi","farsh-i-polufabrikaty","muka-smesi-dlya-vypechki",
        "rybnye-konservy","pechene-pryaniki-vafli","krupy","moloko","yayca","ptica",
        "hleb","tvorog","chay-chernyy","ryba","orehi","sahar"
    ];
    public string Source => $"{Site}/magazin/{slug}/produkty";
    static readonly SemaphoreSlim Throttle = new(3);
    // Эти карточки содержат цены сетей, даже если у сети нет страницы категории.
    static readonly (string Group, string Path)[] CommonProducts = [
        ("krupy","bakaleya/krupy/grechka-yadrica"),
        ("moloko","molochka/moloko/moloko-domik-v-derevne-0-93-l"),
        ("chay-chernyy","bakaleya/chay-kofe/chay-chernyy/chay-greenfield-listovoy-200-g"),
        ("kartofel","ovoshchi/kartofel/kartofel"),
        ("luk","ovoshchi/luk/luk"),
        ("morkov","ovoshchi/morkov/morkov"),
        ("kapusta","ovoshchi/kapusta/kapusta"),
        ("pomidory","ovoshchi/pomidory/pomidory"),
        ("yabloki","frukty/yabloki/yabloki")
    ];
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
            "kartofel" when Is("^картофел") && !Is("фри|пюре|заморож")=>"potato",
            "luk" when Is("^лук") && !Is("зелен|порей|шалот|сушен|красн|жарен")=>"onion",
            "morkov" when Is("^морковь") && !Is("по-корей|сушен|терт|заморож")=>"carrot",
            "kapusta" when Is("^капуста") && !Is("цветн|пекин|брокколи|квашен|краснокоч")=>"cabbage",
            "pomidory" when Is("^помидор|^томат") && !Is("сушен|паста|сок|солен")=>"tomato",
            "yabloki" when Is("^яблок") && !Is("сушен|пюре|сок")=>"apple",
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
            var priceCell=row.SelectSingleNode(".//td[@class='pricecol']");
            var unitLabel=Clean(priceCell?.SelectSingleNode(".//span[@class='pu-s']")?.InnerText??"");
            var displayedPrice=Field("pricecol");
            var pricePerKg=unitLabel==""?Units.PricePerKg(displayedPrice):0;
            bool weight=unitLabel.StartsWith("на вес",StringComparison.OrdinalIgnoreCase) || pricePerKg>0;
            var packPrice=priceCell?.SelectSingleNode(".//span[contains(concat(' ',normalize-space(@class),' '),' woocommerce-Price-amount ')]");
            var cost=weight
                ? Units.Number(row.GetAttributeValue("data-ppu",""))
                : Units.Number((packPrice==null?displayedPrice:Clean(packPrice.InnerText)).Replace("₽",""));
            if(weight)
            {
                if(Kitchen.Foods[key].Unit!="г")continue;
                if(cost<=0)cost=pricePerKg>0?pricePerKg:Units.PricePerKg(displayedPrice);
                size=1000;
            }
            else if(size==0)
            {
                // Упаковка из строки имеет приоритет над общей фасовкой карточки.
                size=Units.Pack(unitLabel,key);
                if(size==0 && !Regex.IsMatch(label,@"\d\s*(г|кг|мл|шт|л)\b"))size=Units.Pack(volume,key);
            }
            if(size==0 || cost<=0)continue;
            yield return new(city,store,key,size,cost,Label:label,Url:Site+path,
                Image:image,
                Weighed:weight,SourceDate:date);
        }
    }

    public async Task<Offer[]> Load(string store,CancellationToken ct)
    {
        var index=await Read($"/magazin/{slug}/produkty",ct);
        var text=Clean(index.DocumentNode.InnerText);
        var updated=Regex.Match(text,@"Цены обновлены\s+(\d{2}\.\d{2}\.\d{4})",RegexOptions.IgnoreCase);
        var active=index.DocumentNode.SelectSingleNode("//a[@aria-current='true']")?.InnerText.Trim();
        if (active!=city || !DateOnly.TryParseExact(updated.Groups[1].Value,"dd.MM.yyyy",
            CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
            throw new InvalidDataException("Не подтверждены город или дата обновления каталога");
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(4));
        if(date<today.AddDays(-3) || date>today)throw new InvalidDataException("Цены устарели");
        var items=new System.Collections.Concurrent.ConcurrentBag<Offer>();
        var paths=index.DocumentNode.Descendants("a").Select(a=>a.GetAttributeValue("href","")).ToHashSet();
        async Task ReadProduct(string group,string path,string volume,CancellationToken cancel)
        {
            try
            {
                var product=await Read(path,cancel);
                foreach(var item in Parse(product,group,store,path,volume,date))items.Add(item);
            }
            catch(TaskCanceledException) when(!cancel.IsCancellationRequested) { }
            catch(HttpRequestException e) { Console.WriteLine($"{merchant} / {path}: {e.Message}"); }
        }
        var groups=Categories.Where(c=>paths.Contains($"/magazin/{slug}/{c}"));
        var options=new ParallelOptions{MaxDegreeOfParallelism=2,CancellationToken=ct};
        await Parallel.ForEachAsync(groups,options,async (group,cancel)=>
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
                foreach(var c in candidates)await ReadProduct(group,c.Path,c.Volume,cancel);
            }
            catch(TaskCanceledException) when (!cancel.IsCancellationRequested) { }
            catch(HttpRequestException e) { Console.WriteLine($"{merchant} / {group}: {e.Message}"); }
        });
        await Parallel.ForEachAsync(CommonProducts,options,(product,cancel)=>
            new ValueTask(ReadProduct(product.Group,$"/items/produkty/{product.Path}","",cancel)));
        return items.DistinctBy(x=>x.Id).OrderBy(x=>x.Price).ToArray();
    }
}
