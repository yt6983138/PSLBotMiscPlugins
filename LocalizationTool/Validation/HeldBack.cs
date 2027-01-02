using System.Text;

namespace LocalizationTool.Validation;

/// <summary>A translation that is not taken over into the upload CSV.</summary>
public sealed record HeldBack(string Language, string Key, string Reason)
{
	/// <summary>One entry per non-English language and key that has an error or is skipped.</summary>
	/// <param name="skips">Non-English translations skipped in Weblate.</param>
	public static List<HeldBack> Collect(IEnumerable<Problem> problems, IEnumerable<WeblateSkip> skips)
		=> problems
			.Where(x => x.Severity == Severity.Error && x.Language != PSLDiscordBot.Framework.Localization.Language.EnglishUS.Code)
			.Select(x => (x.Language, x.Key, Skipped: false, Reason: x.Message))
			.Concat(skips.Select(x => (x.Language, x.Key, Skipped: true, Reason: "skipped in Weblate: " + x.WebUrl)))
			.GroupBy(x => (x.Language, x.Key))
			.Select(x => new HeldBack(x.Key.Language, x.Key.Key,
				string.Join("; ", x
					.OrderBy(item => item.Skipped)
					.ThenBy(item => item.Reason, StringComparer.Ordinal)
					.Select(item => item.Reason)
					.Distinct())))
			.ToList();

	/// <summary>Deterministic report, ordered by language, key, reason.</summary>
	public static string Format(IReadOnlyCollection<HeldBack> heldBack)
	{
		StringBuilder sb = new();
		sb.Append($"Held back ({heldBack.Count}):\n");
		foreach (HeldBack item in heldBack
			.OrderBy(x => x.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Key, StringComparer.Ordinal)
			.ThenBy(x => x.Reason, StringComparer.Ordinal))
		{
			sb.Append($"  [{item.Language}] {item.Key}: {item.Reason}\n");
		}
		if (heldBack.Count > 0)
			sb.Append("These are left blank in the CSV; the import removes their text, so the bot falls back to another language.\n");

		return sb.ToString();
	}
}
