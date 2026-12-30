namespace Racion.Core;

public record Preferences(string City, string Store, int Days, int People, decimal? Budget,
    bool Alternate, bool Vegetarian, bool Diabetes, int? MealCarbs,
    int? MinKcal, int? MaxKcal, int? MinProtein, int? MaxFat, int? MaxCarbs,
    string[] Methods, string[] Exclude, string[] Pantry, bool Mixed = false, bool UseCard = false,
    int[]? Slots=null, bool RequireMeat=false, bool Balanced=false, string[][]? FixedMenu=null,
    Dictionary<string,string>? Products=null, bool CommonBasket=false, bool Daily=false,
    StorePoint[]? Points=null, bool BalancedPlate=false,string[]? Recent=null);

public record StorePoint(string Chain,string Address,Dictionary<string,PointPrice> Prices);
public record PointPrice(int Size,decimal Price,bool Weighed);

public record Offer(string City, string Store, string Key, int Size, decimal Price,
    int Stock = int.MaxValue, string? Label = null, string? Url = null, bool Card = false,
    bool Weighed = false, string? Image = null, DateOnly? SourceDate = null)
{
    public string Id => $"{Store}|{Url}|{Key}|{Label}|{Size}";
}

public record Purchase(Offer Pack, int Count)
{
    public decimal Cost => Pack.Weighed ? Math.Round(Pack.Price * Count / 1000m,2,MidpointRounding.AwayFromZero) : Pack.Price * Count;
}

public record Line(string Key, int Required, Purchase[] Purchases)
{
    public decimal Cost { get; } = Purchases.Sum(p => p.Cost);
}
public record Day(Dish[] Meals, Nutrition Total);
public record Plan(string Store, Day[] Cycle, Line[] Basket, decimal Cost);
public record Result(Plan Best, Dictionary<string,decimal> Comparison, decimal Shortfall,
    Dictionary<string,Dictionary<string,decimal?>> ByStore, Dictionary<string,Line[]> Options, Swap[] Changes);
public record Swap(int Day,int Position,Dish Dish,decimal Cost);

public static class Planner
{
    // Покрываем потребность целыми упаковками. В каждом состоянии храним
    // минимальную стоимость и цепочку покупок. Остатки ограничивают число пачек.
    record Node(decimal Cost, Purchase? Buy, Node? Previous);

    public static Line? Cheapest(string key, int amount, Offer[] offers)
    {
        if (offers.Length == 0) return null;
        // Для весовых товаров Count — граммы, Price — рубли за кг.
        if (offers.Length == 1 && offers[0].Weighed)
            return amount<=offers[0].Stock ? new(key,amount,[new(offers[0],amount)]) : null;
        if (offers.Length == 1)
        {
            var pack = offers[0];
            int count = (amount - 1) / pack.Size + 1;
            return count <= pack.Stock ? new(key, amount, [new(pack,count)]) : null;
        }

        // Разбиение запаса на группы 1, 2, 4, ... даёт все возможные количества.
        var dp = new Node?[amount + 1];
        dp[0] = new(0, null, null);
        foreach (var pack in offers.Where(o=>!o.Weighed))
        {
            int left = Math.Min(pack.Stock, (amount-1)/pack.Size + 1);
            for (int step = 1; left > 0; step *= 2)
            {
                int count = Math.Min(left, step);
                left -= count;
                for (int i = amount - 1; i >= 0; i--)
                {
                    if (dp[i] is not { } prev) continue;
                    int target = Math.Min(amount, i + pack.Size * count);
                    decimal cost = prev.Cost + count * pack.Price;
                    if (dp[target] == null || dp[target]!.Cost > cost)
                        dp[target] = new(cost, new(pack,count), prev);
                }
            }
        }
        // Остаток после пачек можно добрать на вес, если так дешевле.
        foreach (var pack in offers.Where(o=>o.Weighed).OrderBy(o=>o.Price))
        {
            for(int i=amount-1;i>=Math.Max(0,amount-pack.Stock);i--)
            {
                if(dp[i] is not {} prev)continue;
                var buy=new Purchase(pack,amount-i);
                var cost=prev.Cost+buy.Cost;
                if(dp[amount]==null || cost<dp[amount]!.Cost) dp[amount]=new(cost,buy,prev);
            }
        }
        if (dp[amount] == null) return null;
        List<Purchase> buys = [];
        for (var n = dp[amount]; n?.Buy != null; n = n.Previous) buys.Add(n.Buy);
        return new(key, amount, buys.GroupBy(b => b.Pack)
            .Select(g => new Purchase(g.Key,g.Sum(x => x.Count))).ToArray());
    }

    // Разнообразие — предпочтение внутри бюджета, а ограничения проверяем на каждый день.
    static int Variety(Day day)
    {
        var foods=day.Meals.SelectMany(d=>d.Parts).Where(i=>!i.Food.Basic).Select(i=>i.Key).Distinct().ToArray();
        return foods.Length + 3*foods.Count(k=>k is "carrot" or "tomato" or "apple" or "cabbage" or "beans" or "lentils")
            + (foods.Any(k=>k is "egg" or "milk" or "curd")?2:0)
            + (foods.Any(k=>k is "fish" or "mackerel" or "tuna")?2:0);
    }

    public static Result? Solve(Preferences p, Offer[] catalog, CancellationToken ct = default)
    {
        int[] slots=p.Slots??[0,1,2];
        bool daily=p.Daily && p.Days>1;
        bool alternate=!daily && p.Alternate && p.Days>1;
        int cycleLength=daily?p.Days:alternate?2:1;
        if (p.Days is <1 or >7 || p.People is < 1 or > 6 || p.Budget < 0
            || p.MealCarbs<=0 || p.MinKcal>p.MaxKcal || slots.Length is <1 or >4
            || slots.Any(s=>s is <0 or >3) || slots.Distinct().Count()!=slots.Length
            || p.Methods==null || p.Exclude==null || p.Pantry==null
            || (p.FixedMenu is {} f && (f.Length!=cycleLength || f.Any(row=>row?.Length!=slots.Length))))
            throw new ArgumentException("Проверьте сроки, приёмы пищи и лимиты питания.");

        bool Buy(Part part)=>!part.Food.Basic && !p.Pantry.Contains(part.Key);
        var available=catalog.Where(o=>o.City==p.City && (p.Store=="*" || o.Store==p.Store)
            && o.Stock>0 && o.Size>0 && o.Price>0 && (!o.Card || p.UseCard)).ToArray();
        var stores=available.GroupBy(o=>o.Store).ToDictionary(g=>g.Key,g=>g.ToArray());
        if(p.CommonBasket && stores.Count<2)return null;
        var comparisonStock=stores.ToDictionary(s=>s.Key,s=>s.Value.ToLookup(o=>o.Key));
        var comparisonPrices=new Dictionary<(string Store,string Key,int Amount),decimal?>();
        decimal? StorePrice(string store,string key,int amount)
        {
            if(!comparisonPrices.TryGetValue((store,key,amount),out var price))
                comparisonPrices[(store,key,amount)]=price=Cheapest(key,amount,comparisonStock[store][key].ToArray())?.Cost;
            return price;
        }
        var groups=p.Mixed && stores.Count>1
            ? new Dictionary<string,Offer[]>{{"Несколько магазинов",available}} : stores;
        var recipes=Kitchen.Dishes.Where(d=>d.Methods.Intersect(p.Methods).Any()
            && (d.Slot is not (1 or 2) || d.Plate==p.BalancedPlate)
            && !d.Parts.Any(i=>p.Exclude.Contains(i.Key)
                || (p.Vegetarian && (i.Food.Meat || i.Key is "fish" or "mackerel" or "tuna"))
                || (p.Diabetes && i.Key is "sugar" or "muesli" or "cookie"))
            && (p.MealCarbs==null || d.Macros.Carbs<=p.MealCarbs)
            && (!p.CommonBasket || d.Parts.All(i=>!Buy(i)||comparisonStock.Values.All(s=>s.Contains(i.Key))))).ToArray();

        Day? Check(Dish[] meals)
        {
            if(p.RequireMeat && !meals.Any(d=>d.Slot is 1 or 2 && d.HasMeat))return null;
            if(p.BalancedPlate && meals.DistinctBy(d=>d.Name).Count()!=meals.Length)return null;
            var n=Nutrition.Sum(meals.Select(d=>d.Macros));
            return n.Kcal<p.MinKcal || n.Kcal>p.MaxKcal || n.Protein<p.MinProtein ||
                n.Fat>p.MaxFat || n.Carbs>p.MaxCarbs ? null : new(meals,n);
        }

        // Предпочитаем новые блюда лишь среди подходящих вариантов. При строгих
        // фильтрах старые рецепты остаются доступны. Закреплённое меню не трогаем.
        var recent=(p.Recent??[]).Take(56).ToHashSet();
        int QualityOf(Day d)=>Variety(d)-d.Meals.Count(m=>recent.Contains(m.Name))*36;
        Plan? best=null;
        decimal score=decimal.MinValue;
        decimal Rank(decimal cost,int quality)
        {
            if(p.FixedMenu!=null || !p.Balanced || cost>p.Budget)return -cost;
            if(p.Budget is not >0)return quality;
            var distance=Math.Abs(cost/p.Budget.Value-0.9m);
            return 10000m+quality/(decimal)cycleLength-300m*distance;
        }
        List<Swap> changes=[];
        foreach(var (name,offers) in groups)
        {
            var stock=offers.Where(o=>p.Products?.GetValueOrDefault(o.Key) is not {} id || id==o.Id)
                .ToLookup(o=>o.Key);
            var pool=recipes.Where(d=>d.Parts.All(i=>!Buy(i)||stock.Contains(i.Key))).ToLookup(d=>d.Slot);
            var cache=new Dictionary<(string,int),Line?>();
            var needs=new Dictionary<string,int>();
            var basket=new List<Line>();
            void Add(Day day,int times)
            {
                foreach(var dish in day.Meals)
                foreach(var part in dish.Parts)
                    if(Buy(part))needs[part.Key]=needs.GetValueOrDefault(part.Key)+part.Amount*p.People*times;
            }
            decimal? Cost(params Day[] days)
            {
                ct.ThrowIfCancellationRequested();
                needs.Clear();
                basket.Clear();
                for(int i=0;i<days.Length;i++)
                    Add(days[i],(p.Days+days.Length-1-i)/days.Length);
                decimal total=0;
                foreach(var (key,amount) in needs)
                {
                    if(p.CommonBasket && stores.Keys.Any(store=>StorePrice(store,key,amount)==null))return null;
                    if(!cache.TryGetValue((key,amount),out var line))
                        cache[(key,amount)]=line=Cheapest(key,amount,stock[key].ToArray());
                    if(line==null)return null;
                    basket.Add(line);
                    total+=line.Cost;
                }
                return total;
            }

            IEnumerable<Day> Days(int day)
            {
                var picks=new Dish[slots.Length];
                IEnumerable<Day> Expand(int i)
                {
                    if(i==slots.Length)
                    {
                        if(Check([..picks]) is {} valid)yield return valid;
                        yield break;
                    }
                    foreach(var d in pool[slots[i]])
                    {
                        if(p.FixedMenu!=null && p.FixedMenu[day][i]!=d.Name)continue;
                        picks[i]=d;
                        foreach(var item in Expand(i+1))yield return item;
                    }
                }
                return Expand(0);
            }

            void Consider(Day[] days,int quality)
            {
                if(alternate && days[0].Meals.Where((d,i)=>d==days[1].Meals[i]).Any())return;
                if(Cost(days) is not {} cost)return;
                var rank=Rank(cost,quality);
                if(best!=null && (rank<score || rank==score && cost>=best.Cost))return;
                score=rank;
                best=new(name,days,basket.ToArray(),cost);
            }

            if(p.FixedMenu!=null)
            {
                var fixedDays=Enumerable.Range(0,cycleLength).SelectMany(i=>Days(i).Take(1)).ToArray();
                if(fixedDays.Length==cycleLength)Consider(fixedDays,0);
            }
            else if(daily)
            {
                // Начинаем с доступного меню на весь срок, затем меняем по одному приёму.
                var seed=Days(0).Select(d=>(day:d,cost:Cost(d))).Where(x=>x.cost.HasValue)
                    .OrderBy(x=>x.cost).FirstOrDefault();
                if(seed.day==null)continue;
                var week=Enumerable.Repeat(seed.day,p.Days).ToArray();
                int Quality()
                {
                    int unique=week.SelectMany(d=>d.Meals).DistinctBy(d=>d.Name).Count();
                    int repeats=0;
                    for(int day=1;day<week.Length;day++)
                    for(int i=0;i<slots.Length;i++)
                        if(week[day-1].Meals.Any(d=>d.Name==week[day].Meals[i].Name))
                            repeats+=week[day].Meals[i].Plate?2:1;
                    return week.Sum(QualityOf)+unique*18-repeats*24;
                }
                var positions=Enumerable.Range(0,slots.Length).OrderByDescending(i=>p.BalancedPlate && slots[i] is 1 or 2).ToArray();
                for(int pass=0;pass<2;pass++)
                for(int offset=0;offset<week.Length;offset++)
                foreach(int i in positions)
                {
                    int day=pass==0?offset:week.Length-1-offset;
                    var selected=week[day];
                    var current=Rank(Cost(week)!.Value,Quality());
                    foreach(var dish in pool[slots[i]])
                    {
                        Dish[] meals=[..selected.Meals];
                        meals[i]=dish;
                        if(Check(meals) is not {} candidate)continue;
                        week[day]=candidate;
                        if(Cost(week) is not {} cost)continue;
                        var rank=Rank(cost,Quality());
                        if(rank>current)
                        {
                            selected=candidate;
                            current=rank;
                        }
                    }
                    week[day]=selected;
                }
                // Перестановка целых дней сохраняет порции, дневные ограничения и стоимость корзины.
                int quality=Quality();
                if(p.Balanced && p.BalancedPlate)
                {
                    for(int i=0;i<week.Length;i++)
                    for(int j=i+1;j<week.Length;j++)
                    {
                        (week[i],week[j])=(week[j],week[i]);
                        int candidate=Quality();
                        if(candidate>quality)quality=candidate;
                        else (week[i],week[j])=(week[j],week[i]);
                    }
                }
                Consider(week,quality);
            }
            else if(!alternate)
                foreach(var day in Days(0))Consider([day],p.Balanced?QualityOf(day):0);
            else
            {
                // Ограничиваем число пар при четырёх приёмах. Сохраняем также
                // дешёвого представителя каждого блюда, чтобы было что чередовать.
                var ordered=Days(0).Select(day=>(day,cost:Cost(day)??decimal.MaxValue,q:p.Balanced?QualityOf(day):0))
                    .OrderBy(x=>x.cost).ToArray();
                var shortlist=ordered.Take(120).Concat(ordered.OrderByDescending(x=>x.q).Take(100))
                    .Concat(ordered.SelectMany(x=>x.day.Meals.Select(d=>(d,x))).DistinctBy(t=>t.d).Select(t=>t.x))
                    .DistinctBy(x=>x.day).ToArray();
                foreach(var a in shortlist)
                foreach(var b in shortlist)
                    Consider([a.day,b.day],a.q+b.q);
            }

            if(best==null || best.Store!=name)continue;
            changes.Clear();
            var cycle=best.Cycle;
            for(int day=0;day<cycle.Length;day++)
            for(int i=0;i<slots.Length;i++)
            {
                var options=new List<Swap>();
                foreach(var dish in pool[slots[i]])
                {
                    if(cycle[day].Meals[i]==dish || alternate && cycle.Any(d=>d.Meals[i]==dish))continue;
                    Dish[] meals=[..cycle[day].Meals];
                    meals[i]=dish;
                    if(Check(meals) is not {} replacement)continue;
                    Day[] next=[..cycle];
                    next[day]=replacement;
                    if(Cost(next) is {} price)
                        options.Add(new(day,i,dish,price));
                }
                changes.AddRange(options.OrderBy(x=>cycle.Any(day=>day.Meals.Any(m=>m.Name==x.Dish.Name))).ThenBy(x=>x.Cost).Take(5));
            }
        }
        if(best==null)return null;

        // Сравниваем потребность одного и того же меню. Пропуски не стоят ноль.
        var byStore=new Dictionary<string,Dictionary<string,decimal?>>();
        var totals=new Dictionary<string,decimal>();
        foreach(var store in stores.Keys)
        {
            var prices=best.Basket.ToDictionary(l=>l.Key,l=>StorePrice(store,l.Key,l.Required));
            byStore[store]=prices;
            if(prices.Values.All(x=>x.HasValue))totals[store]=prices.Values.Sum()??0;
        }
        var variants=best.Basket.ToDictionary(l=>l.Key,l=>groups[best.Store].Where(o=>o.Key==l.Key)
            .Select(o=>Cheapest(l.Key,l.Required,[o])).OfType<Line>().OrderBy(x=>x.Cost).ToArray());
        return new(best,totals,Math.Max(0,best.Cost-(p.Budget??best.Cost)),byStore,variants,changes.ToArray());
    }
}
