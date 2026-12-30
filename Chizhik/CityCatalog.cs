using Racion.CityPrices;

namespace Racion.Chizhik;

// Городской срез цен. Не приписываем цены конкретному адресу.
public sealed class ChizhikCatalog(HttpClient http,string city="Саратов",string site="https://saratov.shopoclick.ru")
    : CityCatalog(http,"Чижик","chizhik",city,site);
