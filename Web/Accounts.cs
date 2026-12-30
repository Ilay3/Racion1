using Microsoft.Extensions.Caching.Memory;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Racion.Core;

namespace Racion.Web;

public sealed class Member : IdentityUser
{
    public string? LastRequest { get; set; }
}

public record Credentials(string Email,string Password);

public class SavedMenu
{
    public string Id {get;set;}=Guid.NewGuid().ToString("N");
    public required string Owner {get;set;}
    public required string Caption {get;set;}
    public required string Content {get;set;}
    public DateTime Created {get;set;}=DateTime.UtcNow;
}

public sealed class Accounts(DbContextOptions<Accounts> options) : IdentityUserContext<Member>(options)
{
    public DbSet<SavedMenu> Menus=>Set<SavedMenu>();

    public void Initialize()
    {
        Database.EnsureCreated();
        // EnsureCreated не добавляет таблицы в существующую базу Identity.
        Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS Menus (
                Id TEXT PRIMARY KEY, Owner TEXT NOT NULL, Caption TEXT NOT NULL,
                Content TEXT NOT NULL, Created TEXT NOT NULL
            )
            """);
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/saved/{id}",async (string id, HttpContext ctx, UserManager<Member> users,Accounts db)=>
        {
            var owner=users.GetUserId(ctx.User);
            if(owner==null)return Results.Unauthorized();
            var json=await db.Menus.Where(m=>m.Id==id && m.Owner==owner).Select(m=>m.Content).SingleOrDefaultAsync();
            return json==null?Results.NotFound():Results.Content(json,"application/json");
        });

        // Сохраняется рассчитанная сервером корзина с ценами на момент запроса.
        app.MapPost("/api/saved/{id}",async (string id,HttpContext ctx,UserManager<Member> users,Accounts db,IMemoryCache cache)=>
        {
            var owner=users.GetUserId(ctx.User);
            if(owner==null)return Results.Unauthorized();
            if(!cache.TryGetValue($"plan:{owner}:{id}",out SavedMenu? snapshot) || snapshot==null)
                return Results.Conflict("Обновите расчёт, чтобы сохранить его.");
            if(!await db.Menus.AnyAsync(m=>m.Id==id))
            {
                if(await db.Menus.CountAsync(m=>m.Owner==owner)>=100)
                    return Results.Conflict("В профиле уже 100 рационов. Удалите ненужные перед сохранением.");
                db.Menus.Add(snapshot);
                await db.SaveChangesAsync();
            }
            return Results.Ok();
        }).RequireRateLimiting("external");

        app.MapPost("/api/saved/{id}/remove",async (string id,HttpContext ctx,UserManager<Member> users,Accounts db)=>
        {
            var owner=users.GetUserId(ctx.User);
            if(owner==null)return Results.Unauthorized();
            var deleted=await db.Menus.Where(m=>m.Owner==owner && m.Id==id).ExecuteDeleteAsync();
            return deleted==1?Results.Ok():Results.NotFound();
        }).RequireRateLimiting("external");

        app.MapGet("/api/me",async (HttpContext ctx, UserManager<Member> users,Accounts db) =>
        {
            var user = await users.GetUserAsync(ctx.User);
            var saved=user==null?[]:await db.Menus.Where(m=>m.Owner==user.Id).OrderByDescending(m=>m.Created)
                .Select(m=>new {m.Id,m.Caption,m.Created}).ToArrayAsync();
            return new { Saved=saved, Email = user?.Email, Last = user?.LastRequest is { } json ? JsonSerializer.Deserialize<Preferences>(json) : null };
        });

        app.MapPost("/api/auth/{action}", async (string action, Credentials input,
            UserManager<Member> users, SignInManager<Member> signIn) =>
        {
            var email = input.Email?.Trim();
            if (string.IsNullOrEmpty(email) || email.Length > 254 || !new EmailAddressAttribute().IsValid(email)
                || input.Password is not {Length: >= 8 and <= 128})
                return Results.BadRequest("Нужны почта и пароль от 8 до 128 символов.");
            if (action == "register")
            {
                var member = new Member {Email=email,UserName=email};
                // PasswordHasher Identity сам создаёт соль и сохраняет хеш.
                var created = await users.CreateAsync(member,input.Password);
                if (!created.Succeeded) return Results.BadRequest("Не удалось создать аккаунт. Проверьте почту или войдите.");
                await signIn.SignInAsync(member,true);
            }
            else if (action == "login")
            {
                if (!(await signIn.PasswordSignInAsync(email,input.Password,true,true)).Succeeded)
                    return Results.BadRequest("Проверьте почту и пароль или повторите вход позже.");
            }
            else return Results.NotFound();
            return Results.Ok();
        }).RequireRateLimiting("external");

        app.MapPost("/api/logout", async (SignInManager<Member> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.Ok();
        });
    }
}
