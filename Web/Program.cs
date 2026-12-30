using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Racion.Core;
using Racion.Magnit;
using Racion.RussianFood;
using Racion.Web;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
var root = builder.Environment.ContentRootPath;
var data = Directory.CreateDirectory(Path.Combine(root,"App_Data")).FullName;
Sources.Register(services);
services.AddHttpClient("city",c=>{c.Timeout=TimeSpan.FromSeconds(15);c.DefaultRequestHeaders.UserAgent.ParseAdd("Racion/1.0");});
services.AddMemoryCache();
services.AddDbContext<Accounts>(o => o.UseSqlite($"Data Source={Path.Combine(data,"accounts.db")}"));
services.AddIdentityCore<Member>(o =>
{
    o.User.RequireUniqueEmail = true;
    o.Password.RequiredLength = 8;
    o.Password.RequireDigit = o.Password.RequireUppercase = o.Password.RequireLowercase =
        o.Password.RequireNonAlphanumeric = false;
    o.Lockout.MaxFailedAccessAttempts = 6;
}).AddEntityFrameworkStores<Accounts>().AddSignInManager();
services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "Racion.Session";
    o.Cookie.HttpOnly = true;
    if(builder.Configuration.GetValue<bool>("Protection:Public"))o.Cookie.SecurePolicy=CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
});
services.AddAuthorization();
Protection.Register(builder);

var app = builder.Build();
if (args.Contains("--check-sources"))
{
    await Sources.Check(app.Services);
    return;
}
if (args.Contains("--sync-magnit"))
{
    await Catalog.SyncMagnit(data,app.Services.GetRequiredService<MagnitClient>(),CancellationToken.None);
    return;
}
var catalog = new Catalog(data,app.Services.GetRequiredService<IHttpClientFactory>());
var locations=new Locations(app.Services.GetRequiredService<IHttpClientFactory>(),app.Services.GetRequiredService<IMemoryCache>());
if(args.Contains("--refresh"))
{
    var cityName=builder.Configuration["city"]??"Саратов";
    var city=(await locations.cities(CancellationToken.None)).Single(c=>c.Name==cityName);
    var points=await locations.shops(city,CancellationToken.None);
    await Task.WhenAll(points.Where(s=>!args.Contains("--city-only") || s.Search=="").Select(async s=>{
        try
        {
            var shelf=await catalog.Read(s,CancellationToken.None);
            Console.WriteLine($"{s.Name}: {shelf.Offers.Length} товаров, {string.Join(", ",shelf.Offers.Select(x=>x.Key).Distinct())}");
        }
        catch(Exception e) {Console.WriteLine($"{s.Name}: {e.Message}");Environment.ExitCode=1;}
    }));
    return;
}
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<Accounts>().Initialize();

if(builder.Configuration["Protection:Proxy"]!=null)app.UseForwardedHeaders();
if(builder.Configuration.GetValue<bool>("Protection:Public"))app.UseHsts();
app.Use(async (ctx,next) =>
{
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' https://images-foodtech.magnit.ru https://shopoclick.ru https://*.shopoclick.ru https://www.russianfood.com; object-src 'none'; frame-ancestors 'none'; base-uri 'none'";
    if(builder.Configuration.GetValue<bool>("Protection:Public"))
        ctx.Response.Headers["Content-Security-Policy"]+="; script-src 'self' https://challenges.cloudflare.com; frame-src https://challenges.cloudflare.com";
    ctx.Response.Headers["Permissions-Policy"]="geolocation=(self), microphone=(), camera=()";
    ctx.Response.Headers["Referrer-Policy"]="no-referrer";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.Headers.CacheControl = "no-store";
    // Запросы изменения состояния принимаются только от JS того же сайта (CORS отключён).
    if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Headers["X-Racion"] != "1")
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
Protection.UseChallenge(app);
app.UseAuthentication();
app.UseAuthorization();
Accounts.Map(app);

app.MapGet("/api/config", async (CancellationToken ct) => new
{
    Cities = (await locations.cities(ct)).Select(c=>new {c.Name,Prices=c.Site!=null || Retail.Shops.Any(s=>s.City==c.Name)}),
    Chains = Locations.Chains,
    Foods = Kitchen.Foods.Where(x => !x.Value.Basic).Select(x => new { x.Key,x.Value.Name,x.Value.Unit }),
    Dishes = Kitchen.Dishes.DistinctBy(d=>d.Name)
});

app.MapGet("/api/stores",async (string city,CancellationToken ct)=>
{
    var place=(await locations.cities(ct)).FirstOrDefault(c=>c.Name==city);
    if(place==null)return Results.NotFound("Город не найден.");
    var points=await locations.shops(place,ct);
    return Results.Ok(points.Select(s=>s.Name));
});

app.MapGet("/api/addresses",async (string city,string chain,int page,CancellationToken ct)=>
{
    var place=(await locations.cities(ct)).FirstOrDefault(c=>c.Name==city);
    if(place==null || !Locations.Chains.ContainsKey(chain) || page is <1 or >500)
        return Results.BadRequest("Проверьте город и сеть.");
    try { return Results.Ok(await locations.addresses(place,chain,page,ct)); }
    catch(Exception e) when(!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
    {
        return Results.Json("Справочник временно недоступен.",statusCode:503);
    }
}).RequireRateLimiting("external");

async Task<Shelf[]> Shelves(string city,string store,CancellationToken ct,StorePoint[]? points=null)
{
    var place=(await locations.cities(ct)).FirstOrDefault(c=>c.Name==city)
        ?? throw new ArgumentException("Город не найден.");
    if(points is {Length:0 or >10})throw new ArgumentException("Выберите от 1 до 10 точек.");
    var shops=points==null
        ? (await locations.shops(place,ct)).Where(s=>store=="*" || store==s.Name).ToArray()
        : points.Select(point=>Catalog.pointShop(city,point)).ToArray();
    if(shops.DistinctBy(s=>s.Code).Count()!=shops.Length)throw new ArgumentException("Один адрес выбран дважды.");
    if (shops.Length==0) throw new ArgumentException("Магазин не найден.");
    var result=await Task.WhenAll(shops.Select(async (s,index)=>
    {
        if(points!=null && (points[index].Chain!="magnit" || points[index].Prices.Count>0))
            return Catalog.manualShelf(s,points[index]);
        try { return await catalog.Read(s,ct); }
        catch(Exception e) when(!ct.IsCancellationRequested)
        {
            app.Logger.LogWarning(e,"Каталог недоступен {Store}",s.Name);
            return new Shelf([],DateTimeOffset.UtcNow,[],Unavailable:s.Name);
        }
    }));
    if(result.All(s=>s.Unavailable!=null))
    {
        if(points!=null && points.All(p=>p.Chain!="magnit"))
            throw new ArgumentException("Для выбранных адресов нет подтверждённых цен. Добавьте цены с ценника или чека.");
        throw new InvalidDataException("Витрина не подтвердила цены выбранных магазинов. Повторите позже или укажите цены по адресам вручную.");
    }
    return result;
}

app.MapPost("/api/point-prices",async (Preferences p,CancellationToken ct)=>
{
    if(p.Points==null)return Results.BadRequest("Выберите адреса.");
    try { return Results.Ok(await Shelves(p.City,"*",ct,p.Points)); }
    catch(ArgumentException e){return Results.BadRequest(e.Message);}
    catch(InvalidDataException e){return Results.Json(e.Message,statusCode:503);}
}).RequireRateLimiting("external");

app.MapGet("/api/prices", async (string city,string store,CancellationToken ct) =>
{
    try { return Results.Ok(await Shelves(city,store,ct)); }
    catch(Exception e)
    {
        app.Logger.LogWarning(e,"Не удалось получить каталог");
        return Results.Json("Нет подтверждённых цен. Повторите загрузку позже.",statusCode:503);
    }
}).RequireRateLimiting("external");

app.MapPost("/api/plan", async (Preferences p, HttpContext ctx, UserManager<Member> users, IMemoryCache cache, CancellationToken ct) =>
{
    if (p.Methods is not {Length: > 0 and <= 6} || p.Exclude is not {Length: <= 50}
        || p.Recent is {Length:>56} || p.Recent?.Any(n=>string.IsNullOrEmpty(n)||n.Length>180)==true || p.Products?.Count>50 || p.Pantry is not {Length: <= 50} || p.Budget > 10000000
        || p.MinKcal < 0 || p.MaxKcal < 0 || p.MinProtein < 0 || p.MaxFat < 0 || p.MaxCarbs < 0)
        return Results.BadRequest("Проверьте параметры рациона.");
    Result? result;
    Shelf[] shelves;
    try
    {
        shelves=await Shelves(p.City,p.Store,ct,p.Points);
        if(p.Points!=null)p=p with {Store="*"};
        result = Planner.Solve(p,shelves.SelectMany(s=>s.Offers).Where(x=>!x.Card || p.UseCard).ToArray(),ct);
    }
    catch (ArgumentException e) { return Results.BadRequest(e.Message); }
    catch (InvalidDataException e) { return Results.Json(e.Message,statusCode:503); }
    catch (Exception e)
    {
        app.Logger.LogWarning(e,"Ошибка загрузки цен");
        return Results.Json("Не удалось получить цены выбранных магазинов. Повторите позже.",statusCode:503);
    }
    if (result == null)
    {
        var message=p.BalancedPlate
            ? "Не удалось собрать обед или ужин с овощами, белком и гарниром. Проверьте цены на овощи, гарнир и "+(p.RequireMeat?"мясо или птицу.":"белковые продукты.")
            : p.CommonBasket
            ? "Не нашлось меню с подтверждёнными ценами во всех ответивших магазинах. Проверьте выбранные приёмы пищи и ограничения."
            : "Не нашлось полного меню с такими условиями. Попробуйте все магазины, проверьте доступную технику, выбор мяса или чередование.";
        if(!p.UseCard && p.BalancedPlate)
        {
            var vegetables=shelves.SelectMany(s=>s.Offers)
                .Where(o=>o.Key is "carrot" or "cabbage" or "tomato" or "onion")
                .Where(o=>!p.Pantry.Contains(o.Key) && !p.Exclude.Contains(o.Key))
                .GroupBy(o=>o.Key).Where(g=>g.All(o=>o.Card)).Select(g=>Kitchen.Foods[g.Key].Name).ToArray();
            if(vegetables.Length>0)
                message+=" Цены только по карте — "+string.Join(", ",vegetables)+". Если у вас есть карта, включите «Учитывать цены по карте Магнит».";
        }
        return Results.UnprocessableEntity(message);
    }
    var id=Guid.NewGuid().ToString("N");
    var response=new {result.Best,result.Shortfall,result.Comparison,result.ByStore,result.Options,result.Changes,
        CheckedAt=shelves.Min(s=>s.CheckedAt),Id=id,
        Sources=shelves.Select(s=>new {Name=s.Unavailable??s.Offers[0].Store,s.Stale,s.Unavailable,s.CheckedAt,
            Date=s.Offers.FirstOrDefault()?.SourceDate})};
    if (ctx.User.Identity?.IsAuthenticated == true && await users.GetUserAsync(ctx.User) is { } member)
    {
        var exact=p with {FixedMenu=result.Best.Cycle.Select(d=>d.Meals.Select(m=>m.Name).ToArray()).ToArray()};
        member.LastRequest = System.Text.Json.JsonSerializer.Serialize(p with {FixedMenu=null,Products=null,Recent=null});
        var json=System.Text.Json.JsonSerializer.Serialize(new {preferences=exact, result=response},
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        cache.Set($"plan:{member.Id}:{id}",new SavedMenu{Owner=member.Id, Id=id,Content=json,
            Caption=$"{p.City} · {p.Days} дн. · {p.People} чел. · {result.Best.Cost:0.##} ₽"},TimeSpan.FromMinutes(30));
        if (!(await users.UpdateAsync(member)).Succeeded)
            return Results.Conflict("Не удалось сохранить выбор, повторите расчёт.");
    }
    return Results.Ok(response);
}).RequireRateLimiting("external");

// Запросы к сайту рецептов выполняются по требованию и кэшируются на 6 часов.
app.MapGet("/api/ideas/{id:int?}", async (int? id, int? page, IMemoryCache cache, RussianFoodClient client, CancellationToken ct) =>
{
    var number=page??1;
    if(number is <1 or >1000 || id<=0)return Results.BadRequest("Проверьте номер страницы.");
    try
    {
        if(id==null || !Kitchen.Dishes.Any(d=>d.Source==id))
        {
            var previews = await cache.GetOrCreateAsync($"ideas:{number}", e =>
            {
                e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6);
                return client.List(ct,number);
            });
            if (id == null) return Results.Ok(previews);
            if (!previews!.Any(x => x.Id == id)) return Results.NotFound();
        }
        var card = await cache.GetOrCreateAsync($"idea:{id}",e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6);
            return client.Get(id.Value,ct);
        });
        return Results.Ok(card);
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException)
    {
        return Results.Json("RussianFood временно недоступен. Рецепты для расчёта доступны офлайн.",statusCode:502);
    }
}).RequireRateLimiting("external");
app.Run();

public partial class Program { }
