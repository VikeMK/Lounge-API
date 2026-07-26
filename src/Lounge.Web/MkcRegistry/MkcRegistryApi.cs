using Lounge.Web.MkcRegistry.Contracts;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Lounge.Web.MkcRegistry;

public class MkcRegistryApi : IMkcRegistryApi
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<MkcRegistryApi> _logger;

    public MkcRegistryApi(IHttpClientFactory httpClientFactory, ILogger<MkcRegistryApi> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<MkcRegistryData> GetPlayerRegistryDataAsync(int registryId)
    {
        HttpClient client = _httpClientFactory.CreateClient("WithRedirects");
        var url = $"https://mkcentral.com/api/registry/players/{registryId}/lounge";
        HttpResponseMessage resp = await client.GetAsync(url).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.OK)
        {
            Stream contentStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            MkcRegistryData registryData = await JsonSerializer.DeserializeAsync<MkcRegistryData>(contentStream).ConfigureAwait(false)
                ?? throw new Exception("Got null when deserializing player registry data");
            return registryData;
        }

        throw new Exception("Failed to get player registry data");
    }
}
