using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace Racion.RussianFood;

public record Preview(int Id, string Title,string? Image);
public record Card(int Id, string Title, string[] Ingredients, string[] Steps)
{
    public string?[] Images { get; init; } = [];
    public string Url => $"https://www.russianfood.com/recipes/recipe.php?rid={Id}";
}

public sealed class RussianFoodClient(HttpClient http)
{
    const string Server = "https://www.russianfood.com/recipes/";

    static string? Photo(HtmlNode? image)
    {
        var path=image?.GetAttributeValue("data-src","")??"";
        if(path=="")path=image?.GetAttributeValue("src","")??"";
        if(path.StartsWith("//"))path="https:"+path;
        if(path.StartsWith("/dycontent/"))path="https://www.russianfood.com"+path;
        return path.StartsWith("https://www.russianfood.com/dycontent/")?path:null;
    }

    // Принимаем только числовой rid. Пользователь не может подставить произвольный URL.
    public async Task<Preview[]> List(CancellationToken ct,int page=1)
    {
        if(page is <1 or >1000)throw new ArgumentOutOfRangeException(nameof(page));
        var doc = await Load(page==1?"bytype/?fid=99":$"bytype/?fid=99&page={page}", ct);
        var ids = doc.DocumentNode.Descendants("a")
            .Select(a => (Title: a.Descendants("img").FirstOrDefault()?.GetAttributeValue("title",""), 
                Image:Photo(a.Descendants("img").FirstOrDefault()),Match: Regex.Match(a.GetAttributeValue("href", ""), @"^/recipes/recipe\.php\?rid=(\d{1,8})$")))
            .Where(x => x.Match.Success && !string.IsNullOrEmpty(x.Title))
            .Select(x => new Preview(int.Parse(x.Match.Groups[1].Value),
                HtmlEntity.DeEntitize(x.Title!).Replace("Фото к рецепту: ",""),x.Image)).DistinctBy(x => x.Id).Take(50).ToArray();
        return ids.Length > 0 ? ids : throw new InvalidDataException("Изменилась разметка каталога");
    }

    public async Task<Card> Get(int id, CancellationToken ct) =>
        Parse(id, await Load($"recipe.php?rid={id}", ct));

    static string Clean(HtmlNode node) =>
        Regex.Replace(HtmlEntity.DeEntitize(node.InnerText), @"\s+", " ").Trim();

    public static Card Parse(int id, HtmlDocument doc)
    {
        var root = doc.DocumentNode;
        var title = root.SelectSingleNode("//h1");
        string[] Read(string xpath) => root.SelectNodes(xpath)?.Select(Clean)
            .Where(x => x.Length > 0).ToArray() ?? [];
        var ingredients = Read("//tr[starts-with(@class,'ingr_tr_')]");
        var steps = root.Descendants("div").Where(node=>node.HasClass("step_n"))
            .Select(node=>new {
                Text=string.Join(" ",node.Descendants("p").Select(Clean)).Trim(),
                Image=Photo(node.Descendants("img").FirstOrDefault())
            }).Where(step=>step.Text.Length>0).ToArray();
        if (title == null || ingredients.Length == 0 || steps.Length == 0)
            throw new InvalidDataException($"Не удалось разобрать рецепт {id}");
        return new Card(id, Clean(title), ingredients, steps.Select(s=>s.Text).ToArray())
        {
            Images=steps.Select(s=>s.Image).ToArray()
        };
    }

    async Task<HtmlDocument> Load(string path, CancellationToken ct)
    {
        using var response = await http.GetAsync(Server + path, ct);
        response.EnsureSuccessStatusCode();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var charset = response.Content.Headers.ContentType?.CharSet?.Trim('"');
        var encoding = Encoding.GetEncoding(charset ?? "windows-1251");
        var doc = new HtmlDocument();
        doc.LoadHtml(encoding.GetString(await response.Content.ReadAsByteArrayAsync(ct)));
        return doc;
    }
}
