using Microsoft.Playwright;
using System.Text.Json;
using Racion.Core;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Racion.Magnit;

public record Shop(string City, string Name, string Search, string Address, string Code);
public record Shelf(Offer[] Offers, DateTimeOffset CheckedAt, string[] Missing, bool Stale=false, string? Unavailable=null);
public record Tile(string Title, string Price, string Weight, string Link, string Text, string Rate="", string? Image=null);

// Публичная розничная витрина. Работает независимо от партнёрского B2B.
public sealed class Retail
{
    public static readonly Shop[] Shops = [
        new("Саратов","Магнит · Емлютина, 44В","Саратов Емлютина 44","Саратовская обл, г Саратов, ул им Емлютина Д.В., д 44В","640403"),
        new("Саратов","Магнит · Чапаева, 99/109","Саратов Чапаева 99","Саратовская обл, г Саратов, ул им Чапаева В.И., д 99/109","640012"),
        new("Энгельс","Магнит · Тельмана, 150Б","Энгельс Тельмана 150Б","Саратовская обл, г Энгельс, ул Тельмана, д 150Б","640240")
    ];

    // Фильтруем сопутствующие товары выдачи: например, кашу со вкусом гречки нельзя считать крупой.
    static readonly (string Key,string Query,string Pattern)[] Rules = [
        ("buck","гречка",@"^(крупа|греч).*(греч|ядриц)|^гречка\b"),
        ("milk","молоко 2.5%",@"^молоко .*2[.,]5\s*%"),
        ("egg","яйцо куриное",@"^(яйцо|яйца|куриное яйцо|куриные яйца)\b"),
        ("onion","лук репчатый",@"^лук репчатый$"),
        ("lentils","чечевица красная",@"^(крупа|чечевица).*красн"),
        ("carrot","морковь",@"^морковь( мытая)?$"),
        ("potato","картофель",@"^картофель( фасованный| мытый| молодой)?$"),
        ("cabbage","капуста белокочанная",@"^капуста белокочан"),
        ("chicken","филе цыпленка",@"^(филе.*(курин|цыплен|цыплён)|(куриное|цыпленок).*филе)"),
        ("tomato","томаты",@"^(томаты|помидоры)( розовые| красные| сливовидные)?$"),
        ("rice","рис крупа",@"^рис\b"),
        ("beans","фасоль консервированная",@"^фасоль .*(красная|белая|собственном соку)"),
        ("bread","хлеб ржаной",@"^хлеб .*(ржан|бородин)"),
        ("curd","творог 5%",@"^творог .*?(?<![\d.,])5\s*%"),
        ("apple","яблоки",@"^яблоки\b"),
        ("nuts","арахис",@"^арахис\b"),
        ("oats","хлопья овсяные",@"^(хлопья .*овсян|овсяные хлопья)"),
        ("flour","мука пшеничная",@"^мука .*пшенич"),
        ("sugar","сахар песок",@"^сахар .*"),
        ("leg","цыпленок",@"^голень.*(курин|цыплен|цыплён)"),
        ("thigh","цыпленок",@"^бедро.*(курин|цыплен|цыплён)"),
        ("mince","фарш",@"^фарш.*(курин|цыплен|цыплён|индей|из филе грудки)"),
        ("beef","фарш",@"^фарш.*говяж"),
        ("turkey","филе индейки",@"^филе.*индей"),
        ("cookie","печенье",@"^печенье"),
        ("tea","чай черный 25",@"чай"),
        ("tuna","тунец в собственном соку",@"^тунец.*(соку|натуральн)"),
        ("muesli","мюсли",@"^мюсли"),
        ("mackerel","скумбрия",@"^скумбрия( магнит)?$|^скумбрия.*(неразделан|заморож|морожен|мороженая|охлажд)"),
        ("fish","скумбрия",@"^(филе .*скумбр|скумбрия .*филе)")
    ];

    public static Offer? Parse(Shop shop, string key, Tile t)
    {
        var rule = Rules.Single(x=>x.Key == key);
        var title = t.Title.ToLowerInvariant().Trim();
        if (!Regex.IsMatch(title,rule.Pattern) ||
            Regex.IsMatch(title,@"гриль|обжаренн|готовая|нарезка из|со вкусом|бекон|свинин|рёбрышк|ароматиз|малина|клубник|черник|персик|изюм|ванил|прессован|сгущ|солен|солён|слабосол|сухое|коктейль|шоколад|карамел|копч|вялен|в глазури|марин|в соусе|наггет|паниров|нарезк[аи] из|хлопья греч|с добав|перепел|десерт|сахарозамен|кусковой|готовое блюдо|каша|сушен|сушён|с овощ|в масле|в томат|быстрого приготовления со|ассорти|приправ|сезонн.*смесь") ||
            Regex.IsMatch(t.Text,@"Нет в наличии|Раскупили|При покупке|от \d+ шт", RegexOptions.IgnoreCase))
            return null;

        if (!Uri.TryCreate(t.Link,UriKind.Absolute,out var link) || link.Scheme!="https" ||
            link.Host!="magnit.ru" || !link.AbsolutePath.StartsWith("/product/")) return null;
        if (key=="mackerel" && title.Contains("филе")) return null;
        var rate=Units.PricePerKg(t.Rate);
        if(rate==0)rate=Units.PricePerKg(t.Price);
        // Упаковка с собственным весом оплачивается целиком. В остальных случаях
        // витрина показывает примерный отвес и отдельно ставку за килограмм.
        var fixedSize=Units.Pack(title,key);
        var weighed=rate>0 && fixedSize==0 && !title.Contains("фасован") && Kitchen.Foods[key].Unit=="г";
        var size=weighed?1000:fixedSize>0?fixedSize:Units.Pack(t.Weight,key);
        var price=Regex.Match(Regex.Replace(t.Price,@"\s",""),@"^(\d+(?:[,.]\d{1,2})?)₽");
        var sum=weighed?rate:Units.Number(price.Groups[1].Value);
        if (size==0 || sum<=0) return null;
        var image=t.Image?.StartsWith("https://images-foodtech.magnit.ru/")==true?t.Image:null;
        return new(shop.City,shop.Name,key,size,sum,Label:t.Title,
            Url:shop.Code.StartsWith("point-")?link.AbsoluteUri:link.GetLeftPart(UriPartial.Path)+"?shopCode="+shop.Code+"&shopType=1",
            Card:t.Text.Contains("По карте",StringComparison.OrdinalIgnoreCase),
            Weighed:weighed,Image:image);
    }

    static string normalize(string in_text)
    {
        var text=in_text.ToLowerInvariant().Replace('ё','е');
        text=Regex.Replace(text,@"\b(улица|ул|имени|им|дом|город)\b|\b(?:д|зд|здание)\.?\s*(?=\d)|^г\.?\s+"," ");
        text=Regex.Replace(text,@"\b([а-я]\.\s*[а-я]\.)\s*([а-я]{2,})","$2 $1");
        const string passage=@"\b(?:пр\.|пр-д\b|проезд\b)";
        if(Regex.IsMatch(text,passage))text="проезд "+Regex.Replace(text,passage," ");
        return Regex.Replace(text,@"[^а-я0-9/]+"," ").Trim();
    }

    public static string searchAddress(string in_address)
    {
        // Подсказки витрины лучше работают без инициалов и типа улицы.
        var text=Regex.Replace(in_address,@"\b[а-я]\.\s*[а-я]\.|\b\d+-[яйе]\b", " ",RegexOptions.IgnoreCase);
        var query=Regex.Replace(normalize(text),@"\bпроезд\b","").Trim();
        return query.Any(char.IsLetter)?query:in_address;
    }

    public static bool matchesAddress(Shop in_shop,string in_label)
    {
        var city=in_shop.City.Split(" (")[0];
        var parts=in_label.Split(',',StringSplitOptions.TrimEntries);
        int index=Array.FindIndex(parts,p=>normalize(p)==normalize(city));
        if(index<0 || index+1>=parts.Length)return false;
        if(in_shop.City!=city && !in_label.Contains(in_shop.City[(city.Length+2)..^1],StringComparison.OrdinalIgnoreCase))return false;
        var street=string.Join(", ",parts.Skip(index+1));
        return normalize(street)==normalize(in_shop.Address);
    }

    static async Task<Shop> SelectShop(IPage page,Shop shop,CancellationToken ct)
    {
        await page.GotoAsync("https://magnit.ru/",new(){ WaitUntil=WaitUntilState.DOMContentLoaded });
        ILocator Button(string name) => page.GetByRole(AriaRole.Button, new(){Name=name,Exact=true});
        var choice=Button("Выбрать");
        await choice.Or(Button("Выберите магазин или адрес")).First.WaitForAsync();
        if (await Button("Хорошо, закрыть").IsVisibleAsync()) await Button("Хорошо, закрыть").ClickAsync();
        if (await choice.IsVisibleAsync()) await choice.ClickAsync();
        else await Button("Выберите магазин или адрес").ClickAsync();
        await page.GetByText("В магазине",new(){Exact=true}).ClickAsync(new(){Force=true});
        if (!await page.GetByRole(AriaRole.Textbox,new(){Name="Адрес магазина"}).IsVisibleAsync())
            await Button("Выберите магазин").ClickAsync();
        await page.GetByRole(AriaRole.Textbox,new(){Name="Адрес магазина"}).FillAsync(shop.Search);
        if(shop.Code.StartsWith("point-"))
        {
            var candidates=page.Locator(".shop-address");
            // Сразу после ввода в списке могут ещё оставаться предыдущие результаты.
            var timer=System.Diagnostics.Stopwatch.StartNew();
            string[] matches;
            do
            {
                matches=(await candidates.AllInnerTextsAsync()).Select(x=>x.Trim())
                    .Where(x=>matchesAddress(shop,x)).ToArray();
                if(matches.Length==0)await Task.Delay(200,ct);
            } while(matches.Length==0 && timer.ElapsedMilliseconds<6000);
            if(matches.Length!=1)throw new InvalidDataException("Точный адрес магазина не подтверждён.");
            shop=shop with {Address=matches[0]};
            await candidates.Filter(new(){HasTextRegex=new Regex("^"+Regex.Escape(shop.Address)+"$")}).ClickAsync();
        }
        await page.GetByText(shop.Address,new(){Exact=true}).WaitForAsync();
        // Запрос должен однозначно определить магазин. Чужие цены никогда не подставляем.
        await Button("Выбрать").ClickAsync();
        await Address(page,shop).WaitForAsync();
        return shop;
    }

    static ILocator Address(IPage page,Shop shop) =>
        page.GetByRole(AriaRole.Banner).GetByRole(AriaRole.Button,new(){Name=shop.Address});

    public async Task<Shelf> Load(Shop shop, CancellationToken ct)
    {
        using var engine=await Playwright.CreateAsync();
        await using var browser=await engine.Chromium.LaunchAsync(new(){
            Channel=OperatingSystem.IsWindows()?"msedge":null, Headless=true
        });
        // Новый контекст для каждого магазина, без профиля и учётных данных пользователя.
        var context=await browser.NewContextAsync(new(){Locale="ru-RU",ViewportSize=new(){Width=1440,Height=900}});
        context.SetDefaultTimeout(20000);
        context.SetDefaultNavigationTimeout(40000);
        await context.RouteAsync("**/*",route=>route.Request.ResourceType is "image" or "media" or "font"
            ? route.AbortAsync() : route.ContinueAsync());
        var first=await context.NewPageAsync();
        try { shop=await SelectShop(first,shop,ct); }
        catch(TimeoutException) when(!ct.IsCancellationRequested) { shop=await SelectShop(first,shop,ct); }
        catch(PlaywrightException e) when(!ct.IsCancellationRequested && e.Message.Contains("ERR_TIMED_OUT"))
        {
            shop=await SelectShop(first,shop,ct);
        }
        var pages=new[] {first,await context.NewPageAsync()};
        var offers=new System.Collections.Concurrent.ConcurrentBag<Offer>();
        var searches=Rules.GroupBy(x=>x.Query).ToArray();
        async Task Read(int index)
        {
            var page=pages[index];
            for(int i=index;i<searches.Length;i+=pages.Length)
            {
                ct.ThrowIfCancellationRequested();
                var rule=searches[i].First();
                try
                {
                    var response=await page.GotoAsync("https://magnit.ru/search?term="+Uri.EscapeDataString(rule.Query),
                        new(){WaitUntil=WaitUntilState.DOMContentLoaded});
                    if (response?.Status is 403 or 429) throw new InvalidDataException("Витрина временно ограничила доступ");
                    var links=page.Locator("a[href*='/product/']");
                    await links.First.WaitForAsync(new(){Timeout=16000});
                    await Address(page,shop).WaitForAsync(new(){Timeout=5000});
                    var json=await links.EvaluateAllAsync<JsonElement>("""
                      links => links.slice(0,36).map(a => {
                        const text = sel => a.querySelector('.unit-catalog-product-preview-'+sel)?.innerText||'';
                        return {Title:text('title'),Price:text('prices__top-row'),Weight:text('unit-value'),
                                Rate:text('weighted'),Image:a.querySelector("img")?.src||null,Link:a.href,Text:a.innerText};
                      })
                      """);
                    foreach (var tile in json.Deserialize<Tile[]>()!)
                    foreach (var category in searches[i])
                        if (Parse(shop,category.Key,tile) is { } offer)
                            offers.Add(offer);
                }
                catch (PlaywrightException e) { Console.WriteLine($"{rule.Key}: {e.Message.Split('\n')[0]}"); }
                catch (TimeoutException e) { Console.WriteLine($"{rule.Key}: {e.Message.Split('\n')[0]}"); }
            }
        }
        await Task.WhenAll(Read(0),Read(1));
        var found=offers.DistinctBy(x=>x.Id).OrderBy(x=>x.Price).ToArray();
        if(found.Length==0) throw new InvalidDataException("Витрина не вернула подтверждённых цен");
        return new(found,DateTimeOffset.UtcNow,Rules.Where(r=>found.All(x=>x.Key!=r.Key)).Select(x=>x.Key).ToArray());
    }
}
