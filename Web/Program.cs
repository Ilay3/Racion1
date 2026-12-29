using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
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
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
});
services.AddAuthorization();
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("external", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 25, Window = TimeSpan.FromMinutes(1) }));
});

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
if(args.Contains("--refresh"))
{
    await Task.WhenAll(Catalog.Shops.Where(s=>s.City=="Саратов" && (!args.Contains("--city-only") || s.Search=="")).Select(async s=>{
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

app.Use(async (ctx,next) =>
{
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' https://images-foodtech.magnit.ru https://saratov.shopoclick.ru https://www.russianfood.com; object-src 'none'; frame-ancestors 'none'; base-uri 'none'";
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
app.UseAuthentication();
app.UseAuthorization();
Accounts.Map(app);

app.MapGet("/api/config", () => new
{
    Cities = Catalog.Shops.GroupBy(x => x.City).Select(g => new { Name=g.Key, Stores=g.Select(x => x.Name) }),
    Foods = Kitchen.Foods.Where(x => !x.Value.Basic).Select(x => new { x.Key,x.Value.Name,x.Value.Unit }),
    Dishes = Kitchen.Dishes
});

async Task<Shelf[]> Shelves(string city,string store,CancellationToken ct)
{
    var shops=Catalog.Shops.Where(s=>s.City==city && (store=="*" || store==s.Name)).ToArray();
    if (shops.Length==0) throw new ArgumentException("Магазин не найден.");
    var result=await Task.WhenAll(shops.Select(async s=>
    {
        try { return await catalog.Read(s,ct); }
        catch(Exception e) when(!ct.IsCancellationRequested)
        {
            app.Logger.LogWarning(e,"Каталог недоступен {Store}",s.Name);
            return new Shelf([],DateTimeOffset.UtcNow,[],Unavailable:s.Name);
        }
    }));
    if(result.All(s=>s.Unavailable!=null)) throw new InvalidDataException("Нет доступных магазинов");
    return result;
}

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
        || p.Products?.Count>50 || p.Pantry is not {Length: <= 50} || p.Budget > 10000000
        || p.MinKcal < 0 || p.MaxKcal < 0 || p.MinProtein < 0 || p.MaxFat < 0 || p.MaxCarbs < 0)
        return Results.BadRequest("Проверьте параметры рациона.");
    Result? result;
    Shelf[] shelves;
    try
    {
        shelves=await Shelves(p.City,p.Store,ct);
        result = Planner.Solve(p,shelves.SelectMany(s=>s.Offers).Where(x=>!x.Card || p.UseCard).ToArray(),ct);
    }
    catch (ArgumentException e) { return Results.BadRequest(e.Message); }
    catch (Exception e)
    {
        app.Logger.LogWarning(e,"Ошибка загрузки цен");
        return Results.Json("Не удалось получить цены выбранных магазинов. Повторите позже.",statusCode:503);
    }
    if (result == null)
        return Results.UnprocessableEntity("Не нашлось полного меню с такими условиями. Попробуйте все магазины, проверьте доступную технику, выбор мяса или чередование.");
    var id=Guid.NewGuid().ToString("N");
    var response=new {result.Best,result.Shortfall,result.Comparison,result.ByStore,result.Options,result.Changes,
        CheckedAt=shelves.Min(s=>s.CheckedAt),Id=id,
        Sources=shelves.Select(s=>new {Name=s.Unavailable??s.Offers[0].Store,s.Stale,s.Unavailable,s.CheckedAt,
            Date=s.Offers.FirstOrDefault()?.SourceDate})};
    if (ctx.User.Identity?.IsAuthenticated == true && await users.GetUserAsync(ctx.User) is { } member)
    {
        var exact=p with {FixedMenu=result.Best.Cycle.Select(d=>d.Meals.Select(m=>m.Name).ToArray()).ToArray()};
        member.LastRequest = System.Text.Json.JsonSerializer.Serialize(p with {FixedMenu=null,Products=null});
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
app.MapGet("/api/ideas/{id:int?}", async (int? id, IMemoryCache cache, RussianFoodClient client, CancellationToken ct) =>
{
    try
    {
        var previews = await cache.GetOrCreateAsync("ideas", e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6);
            return client.List(ct);
        });
        if (id == null) return Results.Ok(previews);
        if (!previews!.Any(x => x.Id == id)) return Results.NotFound();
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
