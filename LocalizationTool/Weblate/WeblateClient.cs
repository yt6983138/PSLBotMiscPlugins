using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace LocalizationTool.Weblate;

/// <summary>A failed Weblate request. The message has the URL and status code, never headers or the token.</summary>
public sealed class WeblateException(string message, Exception? innerException = null) : Exception(message, innerException)
{
	/// <summary>The status of a response that reported a failure, or null.</summary>
	public int? StatusCode { get; init; }
}

/// <summary>
/// The few Weblate REST calls the tool needs. Every method throws <see cref="WeblateException"/> on failure.
/// The token is only sent to the scheme, host and port of <see cref="WeblateConfig.ApiUrl"/>.
/// </summary>
public sealed class WeblateClient : IDisposable
{
	private static readonly JsonSerializerOptions _jsonOptions = new()
	{
		RespectNullableAnnotations = true,
		RespectRequiredConstructorParameters = true
	};

	private readonly WeblateConfig _config;
	private readonly AuthenticationHeaderValue? _authorization;
	// A followed redirect would leave the address check behind, so redirects count as errors.
	private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false });

	/// <param name="token">API token, or null or blank for anonymous access.</param>
	public WeblateClient(WeblateConfig config, string? token)
	{
		this._config = config;
		token = token?.Trim();
		if (string.IsNullOrEmpty(token)) return;

		// Checked here because the header's own exception would contain the token.
		if (!token.All(x => char.IsAsciiLetterOrDigit(x) || x is '_' or '-'))
			throw new ArgumentException("The Weblate token contains characters a token cannot have.", nameof(token));

		this._authorization = new("Token", token);
	}

	public Task<List<WeblateTranslation>> ListTranslationsAsync(CancellationToken cancellationToken)
		=> this.GetAllAsync<WeblateTranslation>(
			new(this._config.ApiUrl, $"components/{this._config.Project}/{this._config.Component}/translations/"),
			cancellationToken);

	public Task<List<WeblateUnit>> ListUnitsAsync(WeblateTranslation translation, CancellationToken cancellationToken)
		=> this.GetAllAsync<WeblateUnit>(this.Resolve(translation.UnitsListUrl), cancellationToken);

	/// <param name="query">Weblate search query; it is restricted to the configured component.</param>
	public Task<List<WeblateUnit>> SearchUnitsAsync(string query, CancellationToken cancellationToken)
	{
		string fullQuery = $"project:={this._config.Project} AND component:={this._config.Component} AND ({query})";
		return this.GetAllAsync<WeblateUnit>(
			new(this._config.ApiUrl, "units/?q=" + Uri.EscapeDataString(fullQuery)),
			cancellationToken);
	}

	/// <summary>All comments of a unit, resolved ones included.</summary>
	public Task<List<WeblateComment>> ListCommentsAsync(long unitId, CancellationToken cancellationToken)
		=> this.GetAllAsync<WeblateComment>(this.CommentsUrl(unitId), cancellationToken);

	/// <summary>Adds a comment on one translation (not on the source string).</summary>
	public async Task PostCommentAsync(long unitId, string comment, CancellationToken cancellationToken)
	{
		using HttpRequestMessage request = new(HttpMethod.Post, this.CommentsUrl(unitId))
		{
			Content = JsonContent.Create(new { scope = "translation", comment })
		};
		using HttpResponseMessage response = await this.SendAsync(request, cancellationToken);
	}

	public void Dispose() => this._http.Dispose();

	private Uri CommentsUrl(long unitId) => new(this._config.ApiUrl, $"units/{unitId}/comments/");

	/// <summary>Parses a URL received from the server.</summary>
	private Uri Resolve(string url)
		=> Uri.TryCreate(this._config.ApiUrl, url, out Uri? result)
			? result
			: throw new WeblateException($"Weblate returned an invalid URL: {url}");

	/// <summary>Reads every page of a list.</summary>
	private async Task<List<T>> GetAllAsync<T>(Uri url, CancellationToken cancellationToken)
	{
		List<T> results = [];
		Uri? next = url;
		while (next is not null)
		{
			using HttpRequestMessage request = new(HttpMethod.Get, next);
			using HttpResponseMessage response = await this.SendAsync(request, cancellationToken);
			WeblatePage<T> page;
			try
			{
				page = await response.Content.ReadFromJsonAsync<WeblatePage<T>>(_jsonOptions, cancellationToken)
					?? throw new JsonException("The response is null.");
			}
			catch (JsonException ex)
			{
				throw new WeblateException($"Unexpected response ({(int)response.StatusCode}) from {next}", ex);
			}
			results.AddRange(page.Results);
			next = page.Next is null ? null : this.Resolve(page.Next);
		}
		return results;
	}

	/// <summary>The only place that sends requests, so no request can skip the address check.</summary>
	private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		Uri url = request.RequestUri!;
		if (Uri.Compare(url, this._config.ApiUrl, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
			throw new WeblateException($"Refused a URL outside {this._config.ApiUrl.GetLeftPart(UriPartial.Authority)}: {url}");

		request.Headers.Authorization = this._authorization;
		request.Headers.Accept.Add(new("application/json"));

		HttpResponseMessage response;
		try
		{
			// The default completion option buffers the body, so reading it cannot fail on the network later.
			response = await this._http.SendAsync(request, cancellationToken);
		}
		catch (Exception ex) when (ex is HttpRequestException
			|| (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
		{
			throw new WeblateException($"No response from {url}", ex);
		}

		if (!response.IsSuccessStatusCode)
		{
			int status = (int)response.StatusCode;
			response.Dispose();
			throw new WeblateException($"{request.Method} {url} failed with status {status}") { StatusCode = status };
		}
		return response;
	}
}
