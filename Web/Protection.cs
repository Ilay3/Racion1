using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using System.Text.Json;

namespace Racion.Web;

public static class Protection
{
    static bool Expensive(PathString path)=>path.StartsWithSegments("/api/plan") ||
        path.StartsWithSegments("/api/prices") || path.StartsWithSegments("/api/point-prices");
    static bool Auth(PathString path)=>path.StartsWithSegments("/api/auth");
    static string Ip(HttpContext ctx)=>ctx.Connection.RemoteIpAddress?.MapToIPv6().ToString()??"local";

    public static void Register(WebApplicationBuilder builder)
    {
        var config=builder.Configuration;
        if(config.GetValue<bool>("Protection:Public") &&
            new[]{"Secret","SiteKey","Hostname"}.Any(k=>string.IsNullOrWhiteSpace(config["Protection:"+k])))
            throw new InvalidOperationException("Для публичного запуска настройте Protection:SiteKey, Secret и Hostname.");

        builder.WebHost.ConfigureKestrel(k=>{
            k.Limits.MaxRequestBodySize=64*1024;
            k.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(15);
            k.Limits.KeepAliveTimeout=TimeSpan.FromSeconds(60);
            k.Limits.MaxConcurrentConnections=500;
        });
        if(config["Protection:Proxy"] is {} proxy)
            builder.Services.Configure<ForwardedHeadersOptions>(o=>{
                o.ForwardedHeaders=ForwardedHeaders.XForwardedFor|ForwardedHeaders.XForwardedProto;
                o.ForwardLimit=1;
                o.KnownNetworks.Clear();
                o.KnownProxies.Clear();
                o.KnownProxies.Add(IPAddress.Parse(proxy));
            });
        builder.Services.AddHttpClient("challenge",c=>c.Timeout=TimeSpan.FromSeconds(6));
        builder.Services.AddRateLimiter(o=>{
            o.RejectionStatusCode=429;
            o.OnRejected=async (ctx,ct)=>{
                var response=ctx.HttpContext.Response;
                response.Headers.RetryAfter="60";
                await response.WriteAsJsonAsync("Слишком много запросов. Повторите через минуту.",ct);
            };
            // Отдельные бюджеты для входа, расчёта и чтения. Тяжёлые запросы
            // ограничены ещё и по числу одновременных операций всего сервера.
            o.GlobalLimiter=PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext,string>(ctx=>
                    RateLimitPartition.GetSlidingWindowLimiter(Ip(ctx),_=>new SlidingWindowRateLimiterOptions{
                        PermitLimit=120,SegmentsPerWindow=6,Window=TimeSpan.FromMinutes(1)})),
                PartitionedRateLimiter.Create<HttpContext,string>(ctx=>{
                    var path=ctx.Request.Path;
                    string kind=Auth(path)?"auth":Expensive(path)?"work":"other";
                    return RateLimitPartition.GetConcurrencyLimiter(kind,_=>new ConcurrencyLimiterOptions{
                        PermitLimit=kind=="work"?6:kind=="auth"?8:32,QueueLimit=0});
                }));
            o.AddPolicy("external",ctx=>{
                var path=ctx.Request.Path;
                var kind=Auth(path)?"auth":Expensive(path)?"work":"browse";
                return RateLimitPartition.GetSlidingWindowLimiter(kind+Ip(ctx),_=>new SlidingWindowRateLimiterOptions{
                    PermitLimit=kind=="auth"?8:kind=="work"?15:45,
                    Window=TimeSpan.FromMinutes(1),SegmentsPerWindow=6});
            });
        });
    }

    public static void UseChallenge(WebApplication app)
    {
        if(!app.Configuration.GetValue<bool>("Protection:Public"))return;
        var protector=app.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("racion.browser.v1").ToTimeLimitedDataProtector();
        const string cookie="__Host-RacionCheck";
        app.Use(async(ctx,next)=>{
            var request=ctx.Request;
            var path=request.Path;
            if(!request.IsHttps){ctx.Response.StatusCode=400;return;}
            if(!path.StartsWithSegments("/api") || path=="/api/logout" || path=="/api/me")
            {await next();return;}
            var ip=Ip(ctx);
            var valid=false;
            if(!Auth(path) && request.Cookies[cookie] is {} proof)
            {
                try { valid=protector.Unprotect(proof)==ip; }
                catch(System.Security.Cryptography.CryptographicException) { }
            }
            if(!valid)
            {
                var token=request.Headers["X-Browser-Check"].ToString();
                if(token.Length is >0 and <=2048)
                {
                    try
                    {
                        var client=ctx.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("challenge");
                        using var form=new FormUrlEncodedContent(new Dictionary<string,string>{
                            ["secret"]=app.Configuration["Protection:Secret"]!,["response"]=token
                        });
                        using var response=await client.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify",form,ctx.RequestAborted);
                        response.EnsureSuccessStatusCode();
                        var check=await response.Content.ReadFromJsonAsync<JsonElement>(ctx.RequestAborted);
                        valid=check.TryGetProperty("success",out var ok) && ok.ValueKind==JsonValueKind.True &&
                            check.TryGetProperty("hostname",out var host) &&
                            string.Equals(host.GetString(),app.Configuration["Protection:Hostname"],StringComparison.OrdinalIgnoreCase)
                            && check.TryGetProperty("action",out var action) && action.GetString()=="racion";
                    }
                    catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or JsonException)
                    {
                        ctx.Response.StatusCode=503;
                        await ctx.Response.WriteAsJsonAsync("Проверка браузера недоступна. Повторите позже.");
                        return;
                    }
                }
                if(!valid)
                {
                    ctx.Response.StatusCode=428;
                    await ctx.Response.WriteAsJsonAsync(new {siteKey=app.Configuration["Protection:SiteKey"]});
                    return;
                }
                var lifetime=TimeSpan.FromMinutes(10);
                ctx.Response.Cookies.Append(cookie,protector.Protect(ip,lifetime),new(){
                    HttpOnly=true,Secure=true,SameSite=SameSiteMode.Strict,Path="/",MaxAge=lifetime});
            }
            await next();
        });
    }
}
