using Racion.Core;
using Racion.Pyaterochka;
using Racion.Magnit;
using Racion.RussianFood;
using HtmlAgilityPack;
using Xunit;

namespace Racion.Tests;

public class Checks
{
    static readonly Shop Point = Retail.Shops[0];
    static readonly Preferences Input = new(Point.City,Point.Name,7,1,1,false,false,false,
        null,null,null,null,null,null,["stove","cold"],[],[]);
    // Искусственные цены допустимы только в модульных тестах.
    static readonly Offer[] Prices = Kitchen.Foods.Select(f =>
        new Offer(Point.City,Point.Name,f.Key,f.Key=="egg"?10:500,30)).ToArray();

    [Theory]
    [InlineData("Гречка 80 г х 5 шт",400)]
    [InlineData("Гречка 80г × 4",320)]
    [InlineData("Гречка 5 пакетиков по 80 г",400)]
    [InlineData("Гречка 0,8 кг",800)]
    public void PackSizes(string label,int grams)=>Assert.Equal(grams,Units.Pack(label,"buck"));

    [Theory]
    [InlineData("Чай чёрный 25 пакетиков",25)]
    [InlineData("Чай чёрный листовой 200г",100)]
    [InlineData("Чай чёрный 50 г",0)]
    public void TeaServings(string label,int servings)=>Assert.Equal(servings,Units.Pack(label,"tea"));

    [Theory]
    [InlineData("Картофель", "на вес", "100", "49.9900", 1000, 4999, true)]
    [InlineData("Картофель в сетке ~2,3 кг", "· ~2,3 кг", "103", "44.9913", 2300, 10300, false)]
    [InlineData("Гречка 80 г × 5 шт", "· 400 г", "99", "247.5000", 400, 9900, false)]
    public void CityPriceUnit(string label,string unit,string amount,string rate,int size,int kopecks,bool weighed)
    {
        using var http=new HttpClient();
        var date=new DateOnly(2026,12,29);
        var doc=new HtmlDocument();
        doc.LoadHtml($"""
            <table><tbody id="productList"><tr class="instock is_purchasable pu" data-ppu="{rate}">
            <td class="pricecol"><span class="pu-m">50&nbsp;₽/кг</span>
            <span class="pu-s">{unit}<span class="woocommerce-Price-amount amount">{amount}&nbsp;₽</span></span></td>
            <td class="optionscol">Пятерочка</td><td class="desccol">{label}</td>
            </tr></tbody></table>
            """);
        var source=new PyaterochkaCatalog(http);
        var group=label.StartsWith("Гречка")?"krupy":"kartofel";
        var offer=Assert.Single(source.Parse(doc,group,"Пятёрочка","/items/produkty/sample","1 кг",date));
        Assert.Equal(size,offer.Size);
        Assert.Equal(kopecks/100m,offer.Price);
        Assert.Equal(weighed,offer.Weighed);
        Assert.Equal(date,offer.SourceDate);
    }

    [Fact]
    public void WeightAndPacks()
    {
        var meat=Retail.Parse(Point,"chicken",new("Филе цыпленка-бройлера","300 ₽","600 г",
            "https://magnit.ru/product/2","","500 ₽ / кг"))!;
        Assert.True(meat.Weighed);
        var pack=meat with {Weighed=false,Size=400,Price=150};
        Assert.Equal(150,Planner.Cheapest("chicken",300,[meat])!.Cost);
        Assert.Equal(300,Planner.Cheapest("chicken",500,[pack])!.Cost);
        Assert.Equal(200,Planner.Cheapest("chicken",500,[meat,pack])!.Cost);
        Assert.Equal(249.9m,Units.PricePerKg("24,99 ₽ / 100 г"));
    }

    [Fact]
    public void TeaMeatAndReplacement()
    {
        var p=Input with {People=2,Budget=3500,Slots=[0,1,3,2],Balanced=true,RequireMeat=true,Diabetes=true};
        var r=Planner.Solve(p,Prices)!;
        var day=r.Best.Cycle.Single();
        Assert.Contains(day.Meals,d=>d.HasMeat);
        Assert.Contains(day.Meals,d=>d.Slot==3);
        Assert.DoesNotContain(day.Meals.SelectMany(d=>d.Parts),i=>i.Key=="cookie");
        var swap=r.Changes.First();
        var menu=day.Meals.Select(d=>d.Name).ToArray();
        menu[swap.Position]=swap.Dish.Name;
        var changed=Planner.Solve(p with {FixedMenu=[menu]},Prices)!;
        Assert.Equal(swap.Cost,changed.Best.Cost);
        Assert.Equal(menu,changed.Best.Cycle.Single().Meals.Select(m=>m.Name));
    }

    [Fact]
    public void SameBasketAcrossStores()
    {
        var pack=new Offer(Point.City,"Другой","buck",400,80,Label:"5 × 80 г");
        var p=Input with {Store="*",Slots=[0],FixedMenu=[["Гречневая каша на молоке"]],Mixed=true,
            Products=new(){["buck"]=pack.Id}};
        var result=Planner.Solve(p,[..Prices,pack])!;
        Assert.Equal(160,result.Best.Basket.Single(l=>l.Key=="buck").Cost);
        Assert.Null(result.ByStore["Другой"]["milk"]);
        Assert.False(result.Comparison.ContainsKey("Другой"));
        Assert.Equal(2,result.Options["buck"].Length);
    }

    [Fact]
    public void CommonBasketRequiresWholeMenuInEveryStore()
    {
        var other=Prices.Where(o=>o.Key is "buck" or "milk" or "oats" or "tea" or "cookie" or "flour" or "mince")
            .Select(o=>o with {Store="Другой"}).ToArray();
        var p=Input with {Store="*",Slots=[0,1,3,2],CommonBasket=true,RequireMeat=true};
        var r=Planner.Solve(p,[..Prices,..other])!;
        Assert.Equal(2,r.Comparison.Count);
        Assert.All(r.ByStore.Values,prices=>Assert.All(prices.Values,price=>Assert.NotNull(price)));
        Assert.Contains(r.Best.Cycle[0].Meals,d=>d.HasMeat);
        Assert.Null(Planner.Solve(p,[..Prices,..other.Where(o=>o.Key!="tea")]));
    }

    [Fact]
    public void RecentDishesAreOptional()
    {
        var input=Input with {Days=1,Slots=[0],Balanced=true,Budget=1000};
        var a=Planner.Solve(input,Prices)!.Best.Cycle[0].Meals[0];
        var b=Planner.Solve(input with {Recent=[a.Name]},Prices)!.Best.Cycle[0].Meals[0];
        Assert.NotEqual(a.Name,b.Name);
        var locked=Planner.Solve(input with {Recent=[a.Name],FixedMenu=[[a.Name]]},Prices)!;
        Assert.Equal(a.Name,locked.Best.Cycle[0].Meals[0].Name);
    }

    [Fact]
    public void WholePacks()
    {
        Offer[] options=[new("a","b","buck",400,40),new("a","b","buck",700,61,1)];
        var line=Planner.Cheapest("buck",1100,options)!;
        Assert.Equal(101m,line.Cost);
        Assert.Equal(2,line.Purchases.Length);
        Assert.Equal(141m,Planner.Cheapest("buck",1500,options)!.Cost);
    }

    [Fact]
    public void PantryAndLimit()
    {
        var r=Planner.Solve(Input with { Pantry=["buck","milk"] },Prices)!;
        Assert.DoesNotContain(r.Best.Basket,l=>Kitchen.Foods[l.Key].Basic || l.Key is "milk" or "buck");
        Assert.Equal(r.Best.Cost-1,r.Shortfall);
        Assert.Equal(r.Best.Cost,r.Best.Basket.Sum(x=>x.Cost));
    }

    [Fact]
    public void CityAndAvailability()
    {
        Assert.Null(Planner.Solve(Input with { City="Энгельс" },Prices));
        Assert.Null(Planner.Solve(Input,Prices.Select(o=>o with {Stock=0}).ToArray()));
        Assert.Null(Planner.Solve(Input with {MinKcal=9000},Prices));
    }

    [Fact]
    public void TwoDaysAndFilters()
    {
        var r=Planner.Solve(Input with {Alternate=true,Vegetarian=true,Diabetes=true,MealCarbs=115,Exclude=["nuts"]},Prices)!;
        var days=r.Best.Cycle;
        Assert.Equal(2,days.Length);
        Assert.All(days.SelectMany(d=>d.Meals),dish=>{
            Assert.True(dish.Macros.Carbs<=115);
            Assert.DoesNotContain(dish.Parts,i=>i.Food.Meat || i.Key is "nuts" or "sugar");
        });
        Assert.All(Enumerable.Range(0,3),i=>Assert.NotEqual(days[0].Meals[i],days[1].Meals[i]));
    }

    [Theory]
    [InlineData("egg","Яйцо куриное С1 10шт","",10)]
    [InlineData("onion","Лук репчатый","1.20кг",1200)]
    [InlineData("buck","Гречка ядрица 5пак*80г","",400)]
    [InlineData("milk","Молоко пастеризованное 2.5% 930мл","",930)]
    public void RetailWeights(string key,string name,string weight,int quantity)
    {
        var item=Retail.Parse(Point,key,new(name,"59,99 ₽ -18%",weight,"https://magnit.ru/product/1","По карте"))!;
        Assert.Equal(quantity,item.Size);
        Assert.Equal(59.99m,item.Price);
        Assert.True(item.Card);
    }

    [Fact]
    public void RejectRelatedItems()
    {
        Assert.Null(Retail.Parse(Point,"nuts",new("Арахис со вкусом бекона 70г","21 ₽","","https://magnit.ru/product/1","")));
        Assert.Null(Retail.Parse(Point,"milk",new("Молоко сгущенное 2.5% 330мл","90 ₽","","https://magnit.ru/product/1","")));
        Assert.Null(Retail.Parse(Point,"buck",new("Каша гречневая 150г","35 ₽","","https://magnit.ru/product/1","")));
    }

    [Theory]
    [InlineData("ул. имени С.Ф. Тархова, 49","Тархова 49","ул им Тархова С.Ф., зд 49","ул им Тархова С.Ф., зд 49А")]
    [InlineData("2-й Соколовогорский пр., 11","Соколовогорский 11","проезд 2-й Соколовогорский, зд 11","проезд 1-й Соколовогорский, зд 11")]
    public void MagnitPointSearch(string address,string query,string match,string other)
    {
        var shop=Racion.Web.Catalog.pointShop("Саратов",new("magnit",address,new()));
        Assert.Equal("Саратов "+query,shop.Search,StringComparer.OrdinalIgnoreCase);
        Assert.True(Retail.matchesAddress(shop,"Саратовская обл, г Саратов, "+match));
        Assert.False(Retail.matchesAddress(shop,"Саратовская обл, г Саратов, "+other));
    }

    [Fact]
    public void AddressSelectionKeepsPricesSeparate()
    {
        var first=new StorePoint("magnit","Огородная ул., 225В, Саратов",new(){["buck"]=new(400,60,false)});
        var second=first with {Address="Огородная ул., 225, Саратов",Prices=new(){["buck"]=new(1000,90,true)}};
        var shop=Racion.Web.Catalog.pointShop("Саратов",first);
        var other=Racion.Web.Catalog.pointShop("Саратов",second);
        Assert.NotEqual(shop.Code,other.Code);
        Assert.True(Retail.matchesAddress(shop,"Саратовская обл, г Саратов, ул Огородная, д 225В"));
        Assert.False(Retail.matchesAddress(shop,"Саратовская обл, г Энгельс, ул Огородная, д 225В"));
        Assert.False(Retail.matchesAddress(shop,"Саратовская обл, г Саратов, ул Огородная, д 225"));
        var a=Racion.Web.Catalog.manualShelf(shop,first);
        var b=Racion.Web.Catalog.manualShelf(other,second);
        var p=Input with {Store="*",Slots=[0],Pantry=["milk"],FixedMenu=[["Гречневая каша на молоке"]]};
        var result=Planner.Solve(p,[..a.Offers,..b.Offers])!;
        Assert.Equal(120,result.Comparison[shop.Name]);
        Assert.Equal(63,result.Comparison[other.Name]);
    }

    [Fact]
    public void DirectoryChecksCityAndPagination()
    {
        const string html="""
            <title>Пятёрочка Саратов - адреса рядом со мной на карте</title>
            <a class="chain-org-table__tr"><div class="chain-org-table-address">Огородная ул., 225В, Саратов</div></a>
            <a class="chain-org-next-link">Ещё</a>
            """;
        var page=Racion.Web.Locations.parseAddresses(html,"Саратов");
        Assert.Equal("Огородная ул., 225В, Саратов",Assert.Single(page.Items));
        Assert.True(page.More);
        Assert.Empty(Racion.Web.Locations.parseAddresses(html,"Энгельс").Items);
        Assert.Empty(Racion.Web.Locations.parseAddresses("<html></html>","Саратов").Items);
    }

    [Fact]
    public void CitiesKeepRegionsAndCatalogHosts()
    {
        var cities=Racion.Web.Locations.parseCities("""
            address,postal,country,district,type,region,area_type,area,city_type,city
            г Москва,,,,г,Москва,,,,
            г Казань,,,,Респ,Татарстан,,,г,Казань
            г Киров,,,,обл,Кировская,,,г,Киров
            г Киров,,,,обл,Калужская,,,г,Киров
            ""","<a href='https://shopoclick.ru'>Москва</a><a href='https://kazan.shopoclick.ru'>Казань</a><a href='https://example.org'>Киров</a>");
        Assert.Equal("https://kazan.shopoclick.ru",cities.Single(c=>c.Name=="Казань").Site);
        Assert.Equal("https://shopoclick.ru",cities.Single(c=>c.Name=="Москва").Site);
        Assert.Null(cities.Single(c=>c.Name=="Киров (Калужская)").Site);
        Assert.Null(cities.Single(c=>c.Name=="Киров (Кировская)").Site);
    }

    [Fact]
    public void BalancedPlateKeepsMeatAndVegetables()
    {
        var p=Input with {Days=7,People=2,Budget=3500,Daily=true,Slots=[1,2],
            BalancedPlate=true,RequireMeat=true,Balanced=true};
        var result=Planner.Solve(p,Prices)!;
        Assert.All(result.Best.Cycle,day=>
        {
            Assert.NotEqual(day.Meals[0].Name,day.Meals[1].Name);
            Assert.Contains(day.Meals,d=>d.HasMeat);
            Assert.All(day.Meals,d=>
            {
                Assert.True(d.Plate);
                Assert.True(d.Parts.Where(x=>x.Key is "carrot" or "cabbage" or "tomato" or "onion").Sum(x=>x.Amount)>=250);
                Assert.Contains(d.Parts,x=>x.Key is "potato" or "rice" or "buck" or "bread");
            });
        });
        Assert.NotEmpty(result.Changes);
        Assert.All(result.Changes,swap=>
        {
            var other=result.Best.Cycle[swap.Day].Meals[1-swap.Position];
            Assert.True(swap.Dish.Plate && (swap.Dish.HasMeat || other.HasMeat));
            Assert.NotEqual(other.Name,swap.Dish.Name);
        });
    }

    [Fact]
    public void MeatPricesRespectCardChoice()
    {
        var p=Input with {Days=1,Slots=[1],BalancedPlate=true,RequireMeat=true};
        var offers=Prices.Select(o=>o with {Card=Kitchen.Foods[o.Key].Meat}).ToArray();
        Assert.Null(Planner.Solve(p,offers));
        Assert.NotNull(Planner.Solve(p with {UseCard=true},offers));
    }

    [Fact]
    public void DinnerRequiresEligibleMeat()
    {
        var p=Input with {Days=1,Slots=[2],BalancedPlate=true,RequireMeat=true};
        Assert.True(Planner.Solve(p,Prices)!.Best.Cycle.Single().Meals.Single().HasMeat);
        var vegetarian=Planner.Solve(p with {Vegetarian=true,RequireMeat=false},Prices)!;
        Assert.False(vegetarian.Best.Cycle.Single().Meals.Single().HasMeat);
    }

    [Fact]
    public void DailyMenuSkipsStoresWithoutEligibleMeals()
    {
        var p=Input with {Store="*",Daily=true,Slots=[1,2],BalancedPlate=true,RequireMeat=true};
        var incomplete=Prices.Where(o=>!Kitchen.Foods[o.Key].Meat).ToArray();
        Assert.Null(Planner.Solve(p,incomplete));
        var other=Prices.Select(o=>o with {Store="Второй магазин"});
        Assert.Equal("Второй магазин",Planner.Solve(p,[..incomplete,..other])!.Best.Store);
    }

    [Fact]
    public void DailyMenuAndBudget()
    {
        var p=Input with {Days=5,Daily=true,People=2,Budget=2000,Balanced=true,RequireMeat=true};
        var r=Planner.Solve(p,Prices)!;
        Assert.Equal(5,r.Best.Cycle.Length);
        Assert.All(r.Best.Cycle,day=>Assert.Contains(day.Meals,d=>d.HasMeat));
        Assert.True(r.Best.Cycle.SelectMany(day=>day.Meals).Distinct().Count()>5);
        Assert.True(r.Best.Cost<=2000);
        var menu=r.Best.Cycle.Select(day=>day.Meals.Select(d=>d.Name).ToArray()).ToArray();
        var change=r.Changes.Last();
        menu[change.Day][change.Position]=change.Dish.Name;
        Assert.Equal(change.Cost,Planner.Solve(p with {FixedMenu=menu},Prices)!.Best.Cost);
    }

    [Fact]
    public void BudgetLeavesReserve()
    {
        var p=Input with {Days=2,Slots=[3],Budget=2000,Balanced=true,Pantry=["tea"]};
        Offer[] offers=[new(Point.City,Point.Name,"cookie",100,500),
            new(Point.City,Point.Name,"apple",500,1000),new(Point.City,Point.Name,"nuts",100,800)];
        Assert.Equal(1800,Planner.Solve(p,offers)!.Best.Cost);
        Assert.Equal(500,Planner.Solve(p with {Balanced=false},offers)!.Best.Cost);
    }

    [Fact]
    public void StepPhotosStayWithTheirText()
    {
        var html=new HtmlDocument();
        html.LoadHtml("<h1>Суп</h1><table><tr class='ingr_tr_1'><td>Лук</td></tr></table>"+
            "<div class='step_n'><p>Нарежьте.</p></div><div class='step_n'><img src='//www.russianfood.com/dycontent/a.jpg'><p>Варите.</p><p>Посолите.</p></div>");
        var card=RussianFoodClient.Parse(1,html);
        Assert.Null(card.Images[0]);
        Assert.Equal("https://www.russianfood.com/dycontent/a.jpg",card.Images[1]);
        Assert.Equal("Варите. Посолите.",card.Steps[1]);
    }

    [Fact]
    public void RecipeMarkup()
    {
        var html=new HtmlDocument();
        html.LoadHtml("<h1>Суп</h1><table><tr class='ingr_tr_1'><td>Лук 100 г</td></tr></table><div class='step_n'><p>Порежьте лук</p></div>");
        var card=RussianFoodClient.Parse(1,html);
        Assert.Equal("Суп",card.Title);
        Assert.Equal("Лук 100 г",card.Ingredients.Single());
        Assert.Equal("Порежьте лук",card.Steps.Single());
    }

    [Fact]
    public void ExpiredAction()
    {
        var now=DateTimeOffset.UtcNow;
        var price=new Price("1",new(9099,"RUB"),new(7000,"RUB",null,now.AddMinutes(-1)));
        Assert.Equal(90.99m,price.Rubles(now));
    }
}
