using Erp.Kernel.Lists;
using Erp.Modules.Integrations.Contracts;

namespace Erp.Modules.Integrations.Tokens;

/// <summary>The API tokens list over <c>integrations.api_tokens</c>: newest first; search by name (trigram index);
/// filter by name, when it ends, whether it was revoked and when. A workspace holds a handful.</summary>
internal static class TokensList
{
    public static ListBinding<ApiToken> Create() =>
        ListBinding<ApiToken>.For(new ListDefinition(
                IntegrationsLists.Tokens, "integrations.tokens.title", IntegrationsPermissions.TokensRead, "/api/integrations/tokens",
                [
                    new ListColumn("tokenName", "integrations.token.name", ListColumnType.Text, Sortable: true, Filterable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("tokenHint", "integrations.token.hint", ListColumnType.Text, Width: ListColumnWidth.Narrow),
                    new ListColumn("expiresAt", "integrations.token.expiresAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                    new ListColumn("revokedAt", "integrations.token.revokedAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                    new ListColumn("createdAt", "integrations.token.createdAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                ],
                SearchFields: ["tokenName"],
                DefaultSort: "-createdAt",
                Presets:
                [
                    new ListPreset("active", "integrations.tokens.view.active", Filter: "revokedAt is null"),
                    new ListPreset("revoked", "integrations.tokens.view.revoked", Filter: "revokedAt is not null"),
                ]),
                r => r.Id)
            .Column("tokenName", r => r.Name)
            .Column("tokenHint", r => r.TokenHint)
            .Column("expiresAt", r => r.ExpiresAt)
            .Column("revokedAt", r => r.RevokedAt)
            .Column("createdAt", r => r.CreatedAt);
}
