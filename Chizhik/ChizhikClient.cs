using System.Net.Http.Json;
using System.Text.Json;

namespace Racion.Chizhik;

public sealed class ChizhikClient(HttpClient http)
{
    const string Api = "https://app.chizhik.club/api/v1";

    public Task<JsonElement> Cities(string name, CancellationToken ct) =>
        http.GetFromJsonAsync<JsonElement>($"{Api}/geo/cities/?name={Uri.EscapeDataString(name)}&page=1", ct);

    // Для цен обязательно передаём город — иначе можно получить чужую витрину.
    public Task<JsonElement> Search(string cityId, string product, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cityId);
        return http.GetFromJsonAsync<JsonElement>(
            $"{Api}/catalog/unauthorized/products/?page=1&city_id={Uri.EscapeDataString(cityId)}&term={Uri.EscapeDataString(product)}", ct);
    }
}
