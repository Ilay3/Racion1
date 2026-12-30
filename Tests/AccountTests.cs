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
    public async Task AuthLimitAndRecipeBounds()
    {
        using var db=new SqliteConnection("Data Source=:memory:");
        await db.OpenAsync();
        await using var factory=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>b.ConfigureServices(s=>{
            s.RemoveAll<DbContextOptions<Accounts>>();
            s.AddDbContext<Accounts>(o=>o.UseSqlite(db));
        }));
        using var http=factory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Racion","1");
        foreach(var page in new[]{0,1001})
            Assert.Equal(HttpStatusCode.BadRequest,(await http.GetAsync("/api/ideas?page="+page)).StatusCode);
        var invalid=new Credentials("not-an-address","bad");
        for(int i=0;i<8;i++)
            Assert.Equal(HttpStatusCode.BadRequest,(await http.PostAsJsonAsync("/api/auth/login",invalid)).StatusCode);
        var denied=await http.PostAsJsonAsync("/api/auth/login",invalid);
        Assert.Equal(HttpStatusCode.TooManyRequests,denied.StatusCode);
        Assert.NotNull(denied.Headers.RetryAfter);
        Assert.True((await http.GetAsync("/api/me")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task PublicModeRequiresChallenge()
    {
        using var db=new SqliteConnection("Data Source=:memory:");
        await db.OpenAsync();
        await using var factory=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>{
            b.UseSetting("Protection:Public","true").UseSetting("Protection:SiteKey","public-demo")
                .UseSetting("Protection:Secret","test-secret").UseSetting("Protection:Hostname","localhost");
            b.ConfigureServices(s=>{
                s.RemoveAll<DbContextOptions<Accounts>>();
                s.AddDbContext<Accounts>(o=>o.UseSqlite(db));
            });
        });
        using var http=factory.CreateClient(new(){BaseAddress=new Uri("https://localhost")});
        var r=await http.GetAsync("/api/config");
        Assert.Equal(428,(int)r.StatusCode);
        var body=await r.Content.ReadAsStringAsync();
        Assert.Contains("public-demo",body);
        Assert.DoesNotContain("test-secret",body);
        Assert.True((await http.GetAsync("/api/me")).IsSuccessStatusCode);
    }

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
        (await http.PostAsync("/api/saved/"+plan.Id+"/remove",null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound,(await http.GetAsync("/api/saved/"+plan.Id)).StatusCode);
    }
}
