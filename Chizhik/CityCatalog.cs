using Racion.CityPrices;

namespace Racion.Chizhik;

// Городской срез цен. Не приписываем цены конкретному адресу.
public sealed class ChizhikCatalog(HttpClient http) : CityCatalog(http,
    "Чижик", "chizhik")
{
    protected override string[] Categories => [
        "hlopya-myusli-kashi","farsh-i-polufabrikaty","muka-smesi-dlya-vypechki",
        "rybnye-konservy","pechene-pryaniki-vafli","krupy","moloko","yayca","ptica",
        "hleb","tvorog","chay-chernyy","ryba","orehi","sahar"
    ];
}
