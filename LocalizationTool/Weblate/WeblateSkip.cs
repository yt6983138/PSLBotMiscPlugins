using Microsoft.Extensions.Logging;
using System.Text;

namespace LocalizationTool.Weblate;

/// <summary>A translation held back by a <c>!skip</c> comment.</summary>
/// <param name="Language">The bot's language code.</param>
public sealed record WeblateSkip(string Language, string Key, string WebUrl)
{
	/// <summary>
	/// The non-English translations that an allowed user marked with an unresolved <c>!skip</c> comment.
	/// Throws <see cref="WeblateException"/> on a failed request or a match whose language or key cannot be told.
	/// </summary>
	/// <param name="allowedUsers">Usernames as validated by <see cref="WeblateConfig.Load"/>; they go into the search queries.</param>
	public static async Task<List<WeblateSkip>> LoadAllAsync(
		WeblateClient client,
		IReadOnlyList<string> allowedUsers,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		// in Weblate a "translation" is one language of the component (one file, e.g. UX/zh-CN.json), and a "unit" is
		// one JSON key in one language. A unit only carries the URL of its translation, so we need this to get the bot's language code
		Dictionary<string, WeblateTranslation> translations = (await client.ListTranslationsAsync(cancellationToken))
			.ToDictionary(x => x.Url, StringComparer.Ordinal);

		// GetTranslation looks up the language of a unit. It throws instead of dropping a match, a silently lost skip would
		// ship a string the owner wanted held back. The unit's Context is its JSON key
		WeblateTranslation GetTranslation(WeblateUnit unit)
		{
			if (!translations.TryGetValue(unit.TranslationUrl, out WeblateTranslation? translation))
				throw new WeblateException($"Cannot tell the language of a !skip match: {unit.WebUrl}");

			if (unit.Context.Length == 0)
				throw new WeblateException($"Cannot tell the key of a !skip match: {unit.WebUrl}");

			return translation;
		}

		// English is never skipped
		bool IsEnglish(WeblateTranslation translation)
			=> translation.IsSource || translation.LanguageCode == PSLDiscordBot.Framework.Localization.Language.EnglishUS.Code;

		// Two passes because Weblate has two search fields:
		// "comment" matches a comment on one translation and returns that unit;
		// "source_comment" matches a comment on the source (English) string and returns that key's unit in every language.
		// Both only return unresolved comments, so resolving a comment ends the skip.
		// A !skip by anyone not allowed simply has no effect
		List<WeblateSkip> skipped = [];
		foreach (string field in (string[])["comment", "source_comment"])
		{
			foreach (string allowedUser in allowedUsers)
			{
				List<WeblateUnit> matches = await client.SearchUnitsAsync($"{field}:\"!skip\" AND {field}_author:=\"{allowedUser}\"", cancellationToken);
				logger.LogDebug("{Count} {Field} !skip matches for an allowed user", matches.Count, field);
				foreach (WeblateUnit unit in matches)
				{
					WeblateTranslation translation = GetTranslation(unit);
					if (!IsEnglish(translation)) skipped.Add(new(translation.LanguageCode, unit.Context, unit.WebUrl));
				}
			}
		}

		logger.LogInformation("Weblate !skip: {Skipped} match(es) by allowed users", skipped.Count);
		return skipped;
	}

	/// <summary>Deterministic report section, ordered by language, key, URL.</summary>
	public static string Format(string title, IReadOnlyCollection<WeblateSkip> items)
	{
		StringBuilder sb = new();
		sb.Append($"{title} ({items.Count}):\n");
		foreach (WeblateSkip item in items
			.OrderBy(x => x.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Key, StringComparer.Ordinal)
			.ThenBy(x => x.WebUrl, StringComparer.Ordinal))
		{
			sb.Append($"  [{item.Language}] {item.Key}: {item.WebUrl}\n");
		}
		return sb.ToString();
	}
}
