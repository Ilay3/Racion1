using Racion.CityPrices;

namespace Racion.Pyaterochka;

// Городской срез цен. Не приписываем цены конкретному адресу.
public sealed class PyaterochkaCatalog(HttpClient http,string city="Саратов",string site="https://saratov.shopoclick.ru")
    : CityCatalog(http,"Пятерочка","pyaterochka",city,site);
