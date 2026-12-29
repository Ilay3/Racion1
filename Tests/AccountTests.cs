using Microsoft.Extensions.Caching.Memory;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Racion.Web;
using Xunit;

namespace Racion.Tests;

public class AccountTests
{
    [Fact]
    public async Task IsolatedRegistrationAndLogin()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        await db.OpenAsync();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                // Проверяем настоящие маршруты Identity в отдельной БД в памяти.
                services.RemoveAll<DbContextOptions<Accounts>>();
                services.AddDbContext<Accounts>(o => o.UseSqlite(db));
            }));
        using var http = factory.CreateClient();
        var input = new Credentials("prototype@example.invalid","testtest");
        Assert.Equal(HttpStatusCode.Forbidden,(await http.PostAsJsonAsync("/api/auth/register",input)).StatusCode);
        http.DefaultRequestHeaders.Add("X-Racion","1");
        Assert.Equal(HttpStatusCode.BadRequest,(await http.PostAsJsonAsync("/api/auth/register",input with { Password="1234567" })).StatusCode);
        (await http.PostAsJsonAsync("/api/auth/register",input)).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var account = await scope.ServiceProvider.GetRequiredService<Accounts>().Users.SingleAsync();
        Assert.NotEmpty(account.PasswordHash!);
        Assert.NotEqual(input.Password,account.PasswordHash);
        Assert.Equal(input.Email,(await http.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("email").GetString());
        var cache=factory.Services.GetRequiredService<IMemoryCache>();
        var plan=new SavedMenu {Owner=account.Id,Caption="План на двоих",Content="""{"cost":733}"""};
        cache.Set($"plan:{account.Id}:{plan.Id}",plan);
        (await http.PostAsync("/api/saved/"+plan.Id,null)).EnsureSuccessStatusCode();
        Assert.Single((await http.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("saved").EnumerateArray());
        (await http.PostAsync("/api/logout",null)).EnsureSuccessStatusCode();
        Assert.Null((await http.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized,(await http.GetAsync("/api/saved/"+plan.Id)).StatusCode);
        (await http.PostAsJsonAsync("/api/auth/register",input with {Email="second@example.invalid"})).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound,(await http.GetAsync("/api/saved/"+plan.Id)).StatusCode);
        (await http.PostAsync("/api/logout",null)).EnsureSuccessStatusCode();
        (await http.PostAsJsonAsync("/api/auth/login",input)).EnsureSuccessStatusCode();
        Assert.Equal(733,(await http.GetFromJsonAsync<JsonElement>("/api/saved/"+plan.Id)).GetProperty("cost").GetInt32());
    }
}
