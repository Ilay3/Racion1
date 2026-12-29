namespace Racion.Core;

public record Preferences(string City, string Store, int Days, int People, decimal? Budget,
    bool Alternate, bool Halal, bool Vegetarian, bool Diabetes, int? MealCarbs,
    int? MinKcal, int? MaxKcal, int? MinProtein, int? MaxFat, int? MaxCarbs,
    string[] Methods, string[] Exclude, string[] Pantry, bool Mixed = false, bool UseCard = false,
    int[]? Slots=null, bool RequireMeat=false, bool Balanced=false, string[][]? FixedMenu=null,
    Dictionary<string,string>? Products=null);

public record Offer(string City, string Store, string Key, int Size, decimal Price,
    int Stock = int.MaxValue, bool Halal = false, string? Label = null, string? Url = null, bool Card = false,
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
        bool alternate=p.Alternate && p.Days>1;
        if (p.Days is not (1 or 3 or 7) || p.People is < 1 or > 6 || p.Budget < 0
            || p.MealCarbs<=0 || p.MinKcal>p.MaxKcal || slots.Length is <1 or >4
            || slots.Any(s=>s is <0 or >3) || slots.Distinct().Count()!=slots.Length
            || p.Methods==null || p.Exclude==null || p.Pantry==null
            || (p.FixedMenu is {} f && (f.Length!=(alternate?2:1) || f.Any(row=>row?.Length!=slots.Length))))
            throw new ArgumentException("Проверьте сроки, приёмы пищи и лимиты питания.");

        bool Buy(Part part)=>!part.Food.Basic && !p.Pantry.Contains(part.Key);
        var available=catalog.Where(o=>o.City==p.City && (p.Store=="*" || o.Store==p.Store)
            && o.Stock>0 && o.Size>0 && o.Price>0 && (!o.Card || p.UseCard)
            && (!p.Halal || !Kitchen.Foods[o.Key].Meat || o.Halal)).ToArray();
        var stores=available.GroupBy(o=>o.Store).ToDictionary(g=>g.Key,g=>g.ToArray());
        var groups=p.Mixed && stores.Count>1
            ? new Dictionary<string,Offer[]>{{"Несколько магазинов",available}} : stores;
        var recipes=Kitchen.Dishes.Where(d=>d.Methods.Intersect(p.Methods).Any()
            && !d.Parts.Any(i=>p.Exclude.Contains(i.Key)
                || (p.Vegetarian && (i.Food.Meat || i.Key is "fish" or "mackerel" or "tuna"))
                || (p.Halal && i.Food.Meat && p.Pantry.Contains(i.Key))
                || (p.Diabetes && i.Key is "sugar" or "muesli" or "cookie"))
            && (p.MealCarbs==null || d.Macros.Carbs<=p.MealCarbs)).ToArray();

        Day? Check(Dish[] meals)
        {
            if(p.RequireMeat && !meals.Any(d=>d.HasMeat))return null;
            var n=Nutrition.Sum(meals.Select(d=>d.Macros));
            return n.Kcal<p.MinKcal || n.Kcal>p.MaxKcal || n.Protein<p.MinProtein ||
                n.Fat>p.MaxFat || n.Carbs>p.MaxCarbs ? null : new(meals,n);
        }

        Plan? best=null;
        int score=-1;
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
            decimal? Cost(Day a,Day? b)
            {
                ct.ThrowIfCancellationRequested();
                needs.Clear();
                basket.Clear();
                Add(a,b==null?p.Days:(p.Days+1)/2);
                if(b!=null)Add(b,p.Days/2);
                decimal total=0;
                foreach(var (key,amount) in needs)
                {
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

            void Consider(Day a,Day? b,int quality)
            {
                if(b!=null && a.Meals.Where((d,i)=>d==b.Meals[i]).Any())return;
                if(Cost(a,b) is not {} cost)return;
                int rank=p.Balanced && !(cost>p.Budget)?quality:0;
                if(best!=null && (rank<score || rank==score && cost>=best.Cost))return;
                score=rank;
                best=new(name,b==null?[a]:[a,b],basket.ToArray(),cost);
            }

            if(!alternate)
                foreach(var day in Days(0))Consider(day,null,p.Balanced?Variety(day):0);
            else if(p.FixedMenu!=null)
            {
                if(Days(0).FirstOrDefault() is {} a && Days(1).FirstOrDefault() is {} b)
                    Consider(a,b,0);
            }
            else
            {
                // Ограничиваем число пар при четырёх приёмах. Сохраняем также
                // дешёвого представителя каждого блюда, чтобы было что чередовать.
                var ordered=Days(0).Select(day=>(day,cost:Cost(day,null)??decimal.MaxValue,q:p.Balanced?Variety(day):0))
                    .OrderBy(x=>x.cost).ToArray();
                var shortlist=ordered.Take(120).Concat(ordered.OrderByDescending(x=>x.q).Take(100))
                    .Concat(ordered.SelectMany(x=>x.day.Meals.Select(d=>(d,x))).DistinctBy(t=>t.d).Select(t=>t.x))
                    .DistinctBy(x=>x.day).ToArray();
                foreach(var a in shortlist)
                foreach(var b in shortlist)
                    Consider(a.day,b.day,a.q+b.q);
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
                    if(cycle.Any(d=>d.Meals[i]==dish))continue;
                    Dish[] meals=[..cycle[day].Meals];
                    meals[i]=dish;
                    if(Check(meals) is not {} replacement)continue;
                    Day[] next=[..cycle];
                    next[day]=replacement;
                    if(Cost(next[0],next.ElementAtOrDefault(1)) is {} price)
                        options.Add(new(day,i,dish,price));
                }
                changes.AddRange(options.OrderBy(x=>x.Cost).Take(5));
            }
        }
        if(best==null)return null;

        // Сравниваем потребность одного и того же меню. Пропуски не стоят ноль.
        var byStore=new Dictionary<string,Dictionary<string,decimal?>>();
        var totals=new Dictionary<string,decimal>();
        foreach(var (store,list) in stores)
        {
            var prices=best.Basket.ToDictionary(l=>l.Key,l=>Cheapest(l.Key,l.Required,list.Where(o=>o.Key==l.Key).ToArray())?.Cost);
            byStore[store]=prices;
            if(prices.Values.All(x=>x.HasValue))totals[store]=prices.Values.Sum()??0;
        }
        var variants=best.Basket.ToDictionary(l=>l.Key,l=>groups[best.Store].Where(o=>o.Key==l.Key)
            .Select(o=>Cheapest(l.Key,l.Required,[o])).OfType<Line>().OrderBy(x=>x.Cost).ToArray());
        return new(best,totals,Math.Max(0,best.Cost-(p.Budget??best.Cost)),byStore,variants,changes.ToArray());
    }
}
