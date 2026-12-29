using System.Net.Http.Json;
using System.Text.Json;

namespace Racion.Pyaterochka;

// Неофициальный интерфейс. Не подменяем ошибки или HTML пустым каталогом.
public sealed class PyaterochkaClient(HttpClient http)
{
    const string Api = "https://5d.5ka.ru/api";

    public Task<JsonElement> Stores(double lon, double lat, CancellationToken ct) =>
        http.GetFromJsonAsync<JsonElement>(FormattableString.Invariant(
            $"{Api}/orders/v1/orders/stores/?lon={lon}&lat={lat}"), ct);

    public Task<JsonElement> Search(string sapCode, string product, CancellationToken ct) =>
        http.GetFromJsonAsync<JsonElement>(
            $"{Api}/catalog/v3/stores/{Uri.EscapeDataString(sapCode)}/search?mode=store&include_restrict=false&q={Uri.EscapeDataString(product)}&limit=12", ct);
}
