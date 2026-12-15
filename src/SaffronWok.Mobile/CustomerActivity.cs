using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace SaffronWok.Mobile;

internal static class CustomerActivity
{
    public static async Task<T?> LoadAsync<T>(HttpClient api, string resource, string token,
        CancellationToken cancellation = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/customer/" + resource);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await api.SendAsync(request, cancellation);
        if (!response.IsSuccessStatusCode)
            return default;

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellation);
    }
}
