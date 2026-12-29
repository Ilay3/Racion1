using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Racion.Magnit;

public record Money(int Value, string Currency,
    [property:JsonPropertyName("started_at")] DateTimeOffset? Start = null,
    [property:JsonPropertyName("finished_at")] DateTimeOffset? End = null);

public record Price([property:JsonPropertyName("good_id")] string Id, Money Base, Money? Action)
{
    // B2B передаёт целые копейки. Просроченную акцию учитывать нельзя.
    public decimal Rubles(DateTimeOffset now)
    {
        if (Base.Currency != "RUB" || Base.Value <= 0) throw new InvalidDataException("Некорректная цена");
        return Action is { Currency: "RUB", Value: > 0 } a && a.End > now && (a.Start == null || a.Start <= now)
            ? Math.Min(Base.Value, a.Value) / 100m : Base.Value / 100m;
    }
}

public record Stock([property:JsonPropertyName("good_id")] string Id, decimal Quantity);
public record Feed<T>(T[] Items);

public sealed class MagnitClient(HttpClient http)
{
    public Task<Price[]> Prices(string store, string? token, CancellationToken ct) =>
        Get<Price>(store, "prices", token, ct);

    public Task<Stock[]> Stocks(string store, string token, CancellationToken ct) =>
        Get<Stock>(store, "stocks", token, ct);

    async Task<T[]> Get<T>(string store, string method, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://b2b-api.magnit.ru/api/v1/nomenclature/stores/{Uri.EscapeDataString(store)}/{method}");
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Feed<T>>(ct))?.Items
            ?? throw new InvalidDataException("В ответе нет items");
    }
}
