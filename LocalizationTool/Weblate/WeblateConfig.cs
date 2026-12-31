using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalizationTool.Weblate;

/// <summary>Content of <c>weblate.json</c>. It holds no secrets.</summary>
/// <param name="ApiUrl">Root of the REST API; always ends with a slash once loaded.</param>
/// <param name="UsersAllowedToSkip">Exact usernames whose <c>!skip</c> comments count. May be empty.</param>
public sealed partial record WeblateConfig(Uri ApiUrl, string Project, string Component, IReadOnlyList<string> UsersAllowedToSkip)
{
	public const string FileName = "weblate.json";

	private static readonly JsonSerializerOptions _jsonOptions = new()
	{
		RespectNullableAnnotations = true,
		RespectRequiredConstructorParameters = true
	};

	// Slugs go into URL paths and search queries unquoted.
	[GeneratedRegex(@"^[-_a-zA-Z0-9]+\z")]
	private static partial Regex SlugRegex { get; }

	// Weblate's own username rule. It leaves no quotes or spaces that could change a search query.
	[GeneratedRegex(@"^[\w@+-][\w.@+-]*\z")]
	private static partial Regex UsernameRegex { get; }

	/// <summary>
	/// Loads <c>weblate.json</c> from <see cref="AppContext.BaseDirectory"/>.
	/// A missing file or an invalid value throws.
	/// </summary>
	public static WeblateConfig Load()
	{
		string path = Path.Combine(AppContext.BaseDirectory, FileName);
		WeblateConfig config = JsonSerializer.Deserialize<WeblateConfig>(File.ReadAllText(path), _jsonOptions)
			?? throw new InvalidDataException($"'{path}' does not contain a JSON object.");

		// The token is sent to this address, so it has to be encrypted.
		if (!config.ApiUrl.IsAbsoluteUri
			|| config.ApiUrl.Scheme != Uri.UriSchemeHttps
			|| config.ApiUrl.UserInfo.Length > 0
			|| config.ApiUrl.Query.Length > 0
			|| config.ApiUrl.Fragment.Length > 0)
		{
			throw new InvalidDataException($"'{path}': ApiUrl must be an absolute https URL without user info, query or fragment.");
		}
		if (!SlugRegex.IsMatch(config.Project) || !SlugRegex.IsMatch(config.Component))
			throw new InvalidDataException($"'{path}': Project and Component must be Weblate slugs.");

		if (!config.UsersAllowedToSkip.All(x => x is not null && UsernameRegex.IsMatch(x)))
			throw new InvalidDataException($"'{path}': UsersAllowedToSkip must contain Weblate usernames (letters, digits and @ . + - _).");

		// Without the slash, relative paths would replace the last segment.
		return config.ApiUrl.AbsoluteUri.EndsWith('/')
			? config
			: config with { ApiUrl = new(config.ApiUrl.AbsoluteUri + "/") };
	}
}
