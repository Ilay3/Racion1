using System.Globalization;
using System.Text.RegularExpressions;

namespace Racion.Core;

public static class Units
{
    public static decimal Number(string s) => decimal.TryParse(
        Regex.Replace(s,@"\s","").Replace(',','.'),NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture,out var n) ? n : 0;

    // 5 пак × 80 г — одна пачка 400 г. Порция чая — один пакетик или 2 г листового.
    public static int Pack(string text, string key)
    {
        text=text.ToLowerInvariant();
        if (key=="tea")
        {
            var tea=Regex.Match(text,@"(\d{1,3})\s*(?:пак|шт|пирам)");
            if(tea.Success)return int.Parse(tea.Groups[1].Value);
            var loose=Regex.Match(text,@"листов[а-я]*.*?(\d{1,4})\s*г\b");
            return loose.Success ? int.Parse(loose.Groups[1].Value)/2 : 0;
        }
        var m=Regex.Match(text,@"(?:(\d{1,3})\s*(?:пак(?:етик[а-я]*)?|шт)?\.?\s*(?:[*хx×]|по)\s*)?(\d{1,5}(?:[.,]\d{1,4})?)\s*(мл|кг|шт|гр|г|л)\b");
        if (!m.Success) return 0;
        var unit=m.Groups[3].Value;
        var normalized=unit switch {"кг" or "гр"=>"г","л"=>"мл",_=>unit};
        if(Kitchen.Foods[key].Unit!=normalized)return 0;
        var qty=Number(m.Groups[2].Value)*(unit is "кг" or "л"?1000:1)*(m.Groups[1].Success?Number(m.Groups[1].Value):1);
        // На витринах встречаются обе записи: «5 × 80 г» и «80 г х 5 шт».
        var tail=Regex.Match(text[(m.Index+m.Length)..],@"^\s*[*хx×]\s*(\d{1,3})(?:\s*(?:шт|пак))?\b");
        if(!m.Groups[1].Success && tail.Success) qty*=Number(tail.Groups[1].Value);
        return qty is >=1 and <=20000 && qty==Math.Truncate(qty)?(int)qty:0;
    }

    public static decimal PricePerKg(string text)
    {
        var match=Regex.Match(text,@"(\d[\d\s]*(?:[.,]\d+)?)\s*₽\s*(?:·|/|за)?\s*(1|100)?\s*(кг|г)\b",RegexOptions.IgnoreCase);
        if (!match.Success) return 0;
        return Number(match.Groups[1].Value)*(match.Groups[3].Value=="г" ? match.Groups[2].Value=="100"?10:1000:1);
    }
}
