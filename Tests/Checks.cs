using Racion.Core;
using Racion.Magnit;
using Racion.RussianFood;
using HtmlAgilityPack;
using Xunit;

namespace Racion.Tests;

public class Checks
{
    static readonly Shop Point = Retail.Shops[0];
    static readonly Preferences Input = new(Point.City,Point.Name,7,1,1,false,false,false,false,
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
        var r=Planner.Solve(Input with {Alternate=true,Halal=true,Diabetes=true,MealCarbs=115,Exclude=["nuts"]},Prices)!;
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
