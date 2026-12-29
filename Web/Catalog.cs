using System.Text.Json;
using Racion.Core;
using Racion.Magnit;
using Racion.Chizhik;
using Racion.Pyaterochka;
using Racion.CityPrices;

namespace Racion.Web;

public record Mapping(string Id, string Key, int Size, bool Halal, string Label);
public record Branch(string City, string Store, string StoreId, Mapping[] Goods);

public sealed class Catalog(string folder,IHttpClientFactory factory)
{
    public static readonly Shop[] Shops = [ ..Retail.Shops,
        new("Саратов","Пятёрочка · Саратов","","Городской каталог","pyaterochka"),
        new("Саратов","Чижик · Саратов","","Городской каталог","chizhik") ];

    readonly System.Collections.Concurrent.ConcurrentDictionary<string,SemaphoreSlim> locks = new();
    readonly SemaphoreSlim browserGate = new(1);

    async Task<Shelf> Fetch(Shop shop, CancellationToken ct)
    {
        if(shop.Search!="")
        {
            await browserGate.WaitAsync(ct);
            try { return await new Retail().Load(shop,ct); }
            finally { browserGate.Release(); }
        }
        var http=factory.CreateClient("city");
        CityCatalog source=shop.Code=="pyaterochka"?new PyaterochkaCatalog(http):new ChizhikCatalog(http);
        var offers=await source.Load(shop.Name,ct);
        if(offers.Length==0) throw new InvalidDataException("Нет цен в городе");
        return new(offers,DateTimeOffset.UtcNow,Kitchen.Foods.Where(x=>!x.Value.Basic && !offers.Any(o=>o.Key==x.Key)).Select(x=>x.Key).ToArray());
    }

    readonly System.Collections.Concurrent.ConcurrentDictionary<string,Shelf> cache = new();


    // Обновления идут по очереди. Чтение свежей витрины не ждёт загрузки другого адреса.
    public async Task<Shelf> Read(Shop shop, CancellationToken ct)
    {
        if (cache.TryGetValue(shop.Code,out var current) && DateTimeOffset.UtcNow - current.CheckedAt < TimeSpan.FromMinutes(15))
            return current;
        var gate=locks.GetOrAdd(shop.Code,_=>new(1));
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(shop.Code,out var shelf) && DateTimeOffset.UtcNow - shelf.CheckedAt < TimeSpan.FromMinutes(15))
                return shelf;
            var file=Path.Combine(folder,$"market-v3-{shop.Code}.json");
            Shelf? fallback=null;
            if (File.Exists(file))
            {
                try
                {
                    var disk=JsonSerializer.Deserialize<Shelf>(await File.ReadAllTextAsync(file,ct));
                    if (disk is {Offers.Length: > 0} && disk.CheckedAt<=DateTimeOffset.UtcNow
                        && DateTimeOffset.UtcNow-disk.CheckedAt<TimeSpan.FromHours(24)
                        && disk.Offers.All(o=>o.Store==shop.Name && o.City==shop.City))
                    {
                        if(DateTimeOffset.UtcNow-disk.CheckedAt<TimeSpan.FromMinutes(15))return cache[shop.Code]=disk;
                        fallback=disk;
                    }
                }
                catch (JsonException) { /* Повреждённый кэш заменим новой выгрузкой. */ }
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            Shelf latest;
            try { latest=await Fetch(shop,timeout.Token); }
            catch(Exception e) when(fallback!=null && !ct.IsCancellationRequested)
            {
                Console.WriteLine($"{shop.Name}: {e.Message}. Используем последнюю выгрузку.");
                return fallback with {Stale=true};
            }
            var temp = file + "." + Environment.ProcessId + ".tmp";
            await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(latest),ct);
            File.Move(temp,file,true);
            return cache[shop.Code]=latest;
        }
        finally { gate.Release(); }
    }

    // Импортируем только фасованные товары, для которых оператор задал точный good_id.
    public static async Task SyncMagnit(string folder, MagnitClient api, CancellationToken ct)
    {
        var token = Environment.GetEnvironmentVariable("MAGNIT_TOKEN")
            ?? throw new InvalidOperationException("Задайте MAGNIT_TOKEN");
        var branch = JsonSerializer.Deserialize<Branch>(File.ReadAllText(Path.Combine(folder,"magnit.json")))!;
        var prices = (await api.Prices(branch.StoreId,token,ct)).ToDictionary(x => x.Id);
        var stocks = (await api.Stocks(branch.StoreId,token,ct)).ToDictionary(x => x.Id);
        var now = DateTimeOffset.UtcNow;
        var offers = (from item in branch.Goods
                      where prices.ContainsKey(item.Id) && stocks.ContainsKey(item.Id)
                         && Kitchen.Foods.ContainsKey(item.Key) && item.Size > 0 && stocks[item.Id].Quantity >= 1
                      select new Offer(branch.City,branch.Store,item.Key,item.Size,prices[item.Id].Rubles(now),
                          (int)stocks[item.Id].Quantity,item.Halal,item.Label)).ToArray();
        if (offers.Length == 0) throw new InvalidDataException("Совпадений нет, выгрузка не создана.");
        // Не перезаписываем каталог вручную загруженных цен.
        var file = Path.Combine(folder,"magnit-export.json");
        await File.WriteAllTextAsync(file,JsonSerializer.Serialize(offers,new JsonSerializerOptions{WriteIndented=true}),ct);
        Console.WriteLine($"Выгружено позиций: {offers.Length}. Файл: {file}");
    }
}
