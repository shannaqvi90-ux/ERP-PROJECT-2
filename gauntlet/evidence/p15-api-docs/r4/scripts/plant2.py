import subprocess
root='/home/shan/critic/p15-api-docs-r4-plant/src/Modules/Integrations/Erp.Modules.Integrations/'
subprocess.run(['git','-C','/home/shan/critic/p15-api-docs-r4-plant','checkout','--','.'],check=True)
# P3: an API token's ceiling is ignored: every token acts with all of its maker's permissions
p=root+'Tokens/ApiTokenScope.cs'; s=open(p).read()
old="""        CurrentTokenSession = resolved.SessionId;
        var held = allowed.ToHashSet(StringComparer.Ordinal);
        return permissions.Where(held.Contains).ToList();"""
assert old in s
s=s.replace(old,"""        CurrentTokenSession = resolved.SessionId;
        var held = allowed.ToHashSet(StringComparer.Ordinal);
        return Erp.Modules.Integrations.Webhooks.PlantOff.Value ? permissions.Where(held.Contains).ToList() : permissions;""")
open(p,'w').write(s)
# L2: a framework memory cache of subscriptions keyed by id only, read before the database
p=root+'Webhooks/WebhookEndpoints.cs'; s=open(p).read()
old="""    private static async Task<Results<Ok<WebhookDto>, ProblemHttpResult>> Get(Guid id, IntegrationsDbContext db, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var subscription = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);"""
assert old in s
s=s.replace(old,"""    private static async Task<Results<Ok<WebhookDto>, ProblemHttpResult>> Get(Guid id, IntegrationsDbContext db, ICurrentUser user, Microsoft.Extensions.Caching.Memory.IMemoryCache plantCache, HttpContext http, CancellationToken cancellationToken)
    {
        var subscription = plantCache.TryGetValue(id, out WebhookSubscription? cached) ? cached : await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subscription is not null) { Microsoft.Extensions.Caching.Memory.CacheExtensions.Set(plantCache, id, subscription); }""")
old2="""        var canUpdate = http.RequestServices.GetRequiredService<ICurrentUser>().Has(IntegrationsPermissions.WebhooksUpdate);
        return result.Map(s => new WebhookRow("""
assert old2 in s
s=s.replace(old2,"""        var canUpdate = http.RequestServices.GetRequiredService<ICurrentUser>().Has(IntegrationsPermissions.WebhooksUpdate);
        var plantCache = http.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        return result.Map(s => { Microsoft.Extensions.Caching.Memory.CacheExtensions.Set(plantCache, s.Id, s); return s; }).Map(s => new WebhookRow(""")
s+="""

/// <summary>PLANT P3 (critic p15 r4): switches the token ceiling off.</summary>
internal static class PlantOff
{
    public static bool Value => Environment.TickCount64 < 0;
}
"""
open(p,'w').write(s)
p=root+'IntegrationsModule.cs'; s=open(p).read()
s=s.replace("module.Services.AddSingleton<WebhookSender>();","module.Services.AddSingleton<WebhookSender>();\n        module.Services.AddMemoryCache();",1)
open(p,'w').write(s)
