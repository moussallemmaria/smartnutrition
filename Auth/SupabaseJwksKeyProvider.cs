using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace SmartNutrition.Auth;

// Holds a JWKS configuration manager. GetConfigurationAsync is not called here,
// so constructing the provider does not contact the network.
public sealed class SupabaseJwksKeyProvider
{
    private readonly ConfigurationManager<JsonWebKeySet> _manager;

    public SupabaseJwksKeyProvider(string jwksUri)
    {
        _manager = new ConfigurationManager<JsonWebKeySet>(
            jwksUri,
            new JsonWebKeySetRetriever(),
            new HttpDocumentRetriever { RequireHttps = true });
    }

    public IEnumerable<SecurityKey> ResolveCurrentKeys()
    {
        var set = _manager.GetConfigurationAsync(CancellationToken.None)
            .ConfigureAwait(false)
            .GetAwaiter()
            .GetResult();
        return set.GetSigningKeys();
    }

    private sealed class JsonWebKeySetRetriever : IConfigurationRetriever<JsonWebKeySet>
    {
        public async Task<JsonWebKeySet> GetConfigurationAsync(
            string address,
            IDocumentRetriever retriever,
            CancellationToken cancel)
        {
            var document = await retriever.GetDocumentAsync(address, cancel).ConfigureAwait(false);
            return new JsonWebKeySet(document);
        }
    }
}
