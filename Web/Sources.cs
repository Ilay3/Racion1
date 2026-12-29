using Racion.Chizhik;
using Racion.Magnit;
using Racion.Pyaterochka;
using Racion.RussianFood;

namespace Racion.Web;

public static class Sources
{
    static void Configure(HttpClient client)
    {
        client.Timeout = TimeSpan.FromSeconds(15);
        client.MaxResponseContentBufferSize = 12 * 1024 * 1024;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Racion/1.0");
    }

    public static void Register(IServiceCollection services)
    {
        services.AddHttpClient<PyaterochkaClient>(Configure);
        services.AddHttpClient<ChizhikClient>(Configure);
        services.AddHttpClient<MagnitClient>(Configure);
        services.AddHttpClient<RussianFoodClient>(Configure);
    }

    public static async Task Check(IServiceProvider services)
    {
        async Task Probe(string source, Func<Task<string>> request)
        {
            try { Console.WriteLine($"{source}: {await request()}"); }
            catch (HttpRequestException e) { Console.WriteLine($"{source}: HTTP {(int?)e.StatusCode} {e.Message}"); }
            catch (Exception e) { Console.WriteLine($"{source}: {e.Message}"); }
        }

        var five = services.GetRequiredService<PyaterochkaClient>();
        var chizhik = services.GetRequiredService<ChizhikClient>();
        var magnit = services.GetRequiredService<MagnitClient>();
        var recipes = services.GetRequiredService<RussianFoodClient>();
        var ct = CancellationToken.None;
        await Probe("Пятёрочка / центр Саратова", async () => (await five.Stores(46.0342,51.5331,ct)).ValueKind.ToString());
        await Probe("Чижик / Саратов", async () => (await chizhik.Cities("Саратов",ct)).ValueKind.ToString());
        await Probe("Магнит / пример из Swagger, без токена", async () => (await magnit.Prices("123456",null,ct)).Length.ToString());
        await Probe("RussianFood", async () =>
        {
            var ids = await recipes.List(ct);
            var card = await recipes.Get(ids[0].Id,ct);
            return $"ссылок: {ids.Length}, {card.Title}, ингредиентов: {card.Ingredients.Length}, шагов: {card.Steps.Length}";
        });
    }
}
