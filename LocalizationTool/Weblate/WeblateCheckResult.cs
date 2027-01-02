using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;

namespace LocalizationTool.Weblate;

/// <summary>A translation with errors, or else copied from English, to be reported on its Weblate string.</summary>
/// <param name="HasError">False when the only problem is a warning for the translator.</param>
/// <param name="Messages">The problem messages, ordinally sorted; only the errors if there are any.</param>
/// <param name="Hash">Identifies the version of the text with these problems; see <see cref="ComputeHash"/>.</param>
public sealed record CheckFinding(string Language, string Key, long UnitId, string WebUrl, bool HasError, IReadOnlyList<string> Messages, string Hash)
{
	/// <summary>Starts the last line of a bot comment; also what the open bot comments are searched by.</summary>
	public const string MarkerName = "validator-id";

	/// <summary>
	/// The first 12 hex characters of SHA-256 over the problem messages and the text, with line breaks unified so that
	/// the result does not depend on the machine.
	/// </summary>
	/// <remarks>
	/// The unit ID identifies the string but not the version of its text, and the bot's comments are its only memory
	/// between runs, so the hash in a comment says what was reported. The messages are included because a change of the
	/// English text can cause a new problem without the translation changing.
	/// </remarks>
	/// <param name="messages">Ordinally sorted.</param>
	public static string ComputeHash(IReadOnlyList<string> messages, string text)
	{
		string data = string.Join('\n', [.. messages, text]).ReplaceLineEndings("\n");
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data)))[..12];
	}

	/// <summary>The comment for this string.</summary>
	public string BuildComment()
	{
		string marker = $"`{MarkerName}: {this.Hash}`";
		// a warning holds nothing back, so this text must not say that the translation is unused
		if (!this.HasError)
		{
			return "**This text is identical to English.** Please translate it, or clear it so that it follows the English text. Do not translate command and option names, only clear them.\n\n"
				+ "Resolve this comment only if the text must stay as it is.\n\n"
				+ marker;
		}

		const string Header = "**Automatic check failed.** This translation will not be used in the bot until it is fixed.\n\n";
		string footer = "\nPlease correct or clear the text. You can then resolve this comment, or leave that to the maintainer.\n\n"
			+ marker;

		// Weblate accepts at most 1000 characters. A string has at most two errors today (length, and either syntax or
		// placeholders), so 300 per message fits. If it ever does not, Weblate rejects the comment and the run lists it as failed
		return Header + string.Concat(this.Messages.Select(x => $"- {WeblateMarkdown.Code(x)}\n")) + footer;
	}
}

/// <summary>A translation to be reported that Weblate does not have (yet).</summary>
/// <param name="Messages">The problem messages, ordinally sorted.</param>
public sealed record MissingString(string Language, string Key, IReadOnlyList<string> Messages);

/// <summary>A string with an open bot comment that passes now.</summary>
public sealed record FixedString(string Language, string Key, string WebUrl);

/// <summary>What a run found, before anything is written to Weblate.</summary>
/// <param name="ToPost">Findings without a comment for their current text, within the limit; those with errors first.</param>
/// <param name="ChangedSincePush">Findings whose text in Weblate is no longer the one in the file.</param>
/// <param name="OwnerOnly">Problems that only the owner is told about.</param>
public sealed record WeblateCheckResult(
	IReadOnlyList<CheckFinding> ToPost,
	IReadOnlyList<CheckFinding> AlreadyReported,
	IReadOnlyList<CheckFinding> OverLimit,
	IReadOnlyList<CheckFinding> ChangedSincePush,
	IReadOnlyList<MissingString> NotInWeblate,
	IReadOnlyList<FixedString> FixedButOpen,
	IReadOnlyList<Problem> OwnerOnly)
{
	// Weblate's limits (weblate/utils/search.py) are 2048 characters for the whole query, 64 clauses and 128 terms.
	// The margin leaves room for the project and component terms that the client adds.
	private const int MaxSearchLength = 1800;
	private const int MaxKeysPerSearch = 50;

	/// <summary>
	/// Validates the pushed files, looks up the strings to report in Weblate and decides what to comment on.
	/// Sends only GET requests; posting is up to the caller.
	/// </summary>
	/// <remarks>Throws on a failed request or unusable data, so that nothing is posted based on partial data.</remarks>
	/// <param name="files">Language code to content, for the files that could be read.</param>
	/// <param name="fileProblems">Why the other files were left out.</param>
	public static async Task<WeblateCheckResult> PrepareAsync(
		WeblateClient client,
		IReadOnlyDictionary<string, FlatLanguageFile> files,
		IReadOnlyList<Problem> fileProblems,
		int maxComments,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		// the files are validated instead of downloading every string; Weblate is only asked about strings to report and
		// open bot comments, for the unit IDs, links and newest text
		// (a "translation" is one language of the component, a "unit" is one key in one language, see WeblateSkip.LoadAllAsync)

		// 1. without English every translation would pass
		string englishCode = Language.EnglishUS.Code;
		if (!files.TryGetValue(englishCode, out FlatLanguageFile? english) || english.Count == 0)
		{
			throw new InvalidDataException(fileProblems.FirstOrDefault(x => x.Language == englishCode)?.Message
				?? $"{englishCode}.json is missing or has no strings.");
		}

		// 2. validate with the same rules as build-csv
		List<Problem> problems = TranslationValidator.ValidateAgainstDefaults(files, logger);

		// 3. split the problems: errors in translations, and warnings marked for the translator, go into a comment,
		// everything else (other warnings, English, unreadable files) only to the owner

		// the check of these keys is incomplete: a translation cannot be compared with English that does not parse
		HashSet<string> brokenEnglish = problems
			.Where(x => x.Severity == Severity.Error && x.Language == englishCode)
			.Select(x => x.Key)
			.ToHashSet(StringComparer.Ordinal);
		// a string with an error is reported for its errors alone, so that a warning changes neither its comment nor its hash
		HashSet<(string Language, string Key)> withError = problems
			.Where(x => x.Severity == Severity.Error)
			.Select(x => (x.Language, x.Key))
			.ToHashSet();
		bool GoesIntoComment(Problem problem)
			=> problem.Language != englishCode
				&& (problem.Severity == Severity.Error || (problem.ForTranslator && !withError.Contains((problem.Language, problem.Key))));

		List<Problem> ownerOnly = problems
			.Where(x => !GoesIntoComment(x))
			.Concat(fileProblems)
			.OrderBy(x => x.Severity)
			.ThenBy(x => x.Language == englishCode ? 0 : 1)
			.ThenBy(x => x.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Key, StringComparer.Ordinal)
			.ThenBy(x => x.Message, StringComparer.Ordinal)
			.ToList();

		// 4. load the component's languages, to map the bot's language codes to Weblate's, and check that en-US is the source
		Dictionary<string, WeblateTranslation> translations = (await client.ListTranslationsAsync(cancellationToken))
			.ToDictionary(x => x.Url, StringComparer.Ordinal);
		if (!translations.Values.Any(x => x.LanguageCode == englishCode)
			|| translations.Values.Any(x => x.IsSource && x.LanguageCode != englishCode))
		{
			throw new WeblateException($"The component has no {englishCode} translation as its source.");
		}
		Dictionary<string, WeblateTranslation> languages = [with(StringComparer.Ordinal)];
		foreach (WeblateTranslation translation in translations.Values)
		{
			if (string.IsNullOrEmpty(translation.LanguageCode))
				throw new WeblateException($"Cannot tell the language of the file of a translation: {translation.Url}");

			if (!languages.TryAdd(translation.LanguageCode, translation))
				throw new WeblateException($"More than one translation has the language code {translation.LanguageCode}.");
		}

		// 5. per language, look up the strings to report; per string, decide: not in Weblate, changed since the
		// push, already reported, or unreported. Then the unreported of all languages share the limit.
		// The marker is "validator-id: <hash>" over messages and text (see CheckFinding.ComputeHash), so changed text
		// or problems give a new comment and the same text with the same problems never gets two
		List<CheckFinding> unreported = [];
		List<CheckFinding> alreadyReported = [];
		List<CheckFinding> changedSincePush = [];
		List<MissingString> notInWeblate = [];
		HashSet<(string Language, string Key)> failing = [];
		foreach (IGrouping<string, Problem> language in problems
			.Where(GoesIntoComment)
			.GroupBy(x => x.Language, StringComparer.Ordinal)
			.OrderBy(x => x.Key, StringComparer.Ordinal))
		{
			List<IGrouping<string, Problem>> keys = language
				.GroupBy(x => x.Key, StringComparer.Ordinal)
				.OrderBy(x => x.Key, StringComparer.Ordinal)
				.ToList();
			Dictionary<string, WeblateUnit> units = languages.TryGetValue(language.Key, out WeblateTranslation? translation)
				? await FindUnitsAsync(client, translation, keys.Select(x => x.Key), cancellationToken)
				: [];

			foreach (IGrouping<string, Problem> group in keys)
			{
				failing.Add((language.Key, group.Key));
				List<string> messages = group.Select(x => x.Message).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
				if (!units.TryGetValue(group.Key, out WeblateUnit? unit))
				{
					notInWeblate.Add(new(language.Key, group.Key, messages));
					continue;
				}

				// The language files have no plurals; validating only the first form would hide the others.
				if (unit.Target.Count > 1)
					throw new WeblateException($"Unexpected plural string: {unit.WebUrl}");

				CheckFinding finding = new(language.Key, group.Key, unit.Id, unit.WebUrl,
					group.Any(x => x.Severity == Severity.Error), messages, CheckFinding.ComputeHash(messages, unit.Text));
				// the problems are those of the file, so a newer text is left to the run of its push
				if (!IsUnchanged(unit, files[language.Key], english))
				{
					changedSincePush.Add(finding);
					continue;
				}

				// listing a unit's comments returns resolved ones too, which is wanted here
				string marker = $"{CheckFinding.MarkerName}: {finding.Hash}";
				List<WeblateComment> comments = await client.ListCommentsAsync(unit.Id, cancellationToken);
				if (comments.Any(x => x.Text.Contains(marker, StringComparison.Ordinal)))
					alreadyReported.Add(finding);
				else
					unreported.Add(finding);
			}
		}

		// errors first, so that warnings never take their place
		unreported = unreported
			.OrderByDescending(x => x.HasError)
			.ThenBy(x => x.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Key, StringComparer.Ordinal)
			.ToList();
		List<CheckFinding> toPost = unreported.Take(maxComments).ToList();
		List<CheckFinding> overLimit = unreported.Skip(maxComments).ToList();

		// 6. find strings that pass now but still have an open bot comment. The search only returns unresolved comments.
		// The API cannot resolve comments, so these are listed for the owner to resolve by hand.
		// Keys whose English is broken are left out, since they were not fully checked
		List<FixedString> fixedButOpen = [];
		foreach (WeblateUnit unit in await client.SearchUnitsAsync($"comment:\"{CheckFinding.MarkerName}\"", cancellationToken))
		{
			if (!translations.TryGetValue(unit.TranslationUrl, out WeblateTranslation? translation))
				throw new WeblateException($"Cannot tell the language of a commented string: {unit.WebUrl}");

			// only strings that were validated, and still have the validated text, can be said to pass
			if (translation.LanguageCode != englishCode
				&& files.TryGetValue(translation.LanguageCode, out FlatLanguageFile? file)
				&& !brokenEnglish.Contains(unit.Context)
				&& !failing.Contains((translation.LanguageCode, unit.Context))
				&& IsUnchanged(unit, file, english))
			{
				fixedButOpen.Add(new(translation.LanguageCode, unit.Context, unit.WebUrl));
			}
		}
		fixedButOpen = fixedButOpen
			.OrderBy(x => x.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Key, StringComparer.Ordinal)
			.ToList();

		// 7. log the totals and return
		logger.LogInformation(
			"Weblate check: {ToPost} to post, {Reported} already reported, {Over} over the limit, {Changed} changed since the push, {Missing} not in Weblate, {Fixed} fixed but open",
			toPost.Count, alreadyReported.Count, overLimit.Count, changedSincePush.Count, notInWeblate.Count, fixedButOpen.Count);
		return new(toPost, alreadyReported, overLimit, changedSincePush, notInWeblate, fixedButOpen, ownerOnly);
	}

	/// <summary>
	/// Whether Weblate still has the text and the English that were validated, ignoring line endings.
	/// A key missing from a file counts as empty text.
	/// </summary>
	private static bool IsUnchanged(WeblateUnit unit, FlatLanguageFile file, FlatLanguageFile english)
	{
		bool Same(string weblateText, FlatLanguageFile validated)
			=> weblateText.ReplaceLineEndings("\n") == (validated.GetValueOrDefault(unit.Context) ?? "").ReplaceLineEndings("\n");

		return Same(unit.Text, file) && Same(unit.SourceText, english);
	}

	/// <summary>The units of these keys in one language, searching for several keys at once.</summary>
	/// <returns>Key to unit; keys that Weblate does not have are absent.</returns>
	private static async Task<Dictionary<string, WeblateUnit>> FindUnitsAsync(
		WeblateClient client,
		WeblateTranslation translation,
		IEnumerable<string> keys,
		CancellationToken cancellationToken)
	{
		static string Quote(string value) => $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";

		HashSet<string> wanted = keys.ToHashSet(StringComparer.Ordinal);
		string prefix = $"language:={Quote(translation.WeblateLanguage.Code)} AND ";

		List<string> queries = [];
		List<string> terms = [];
		int length = 0;
		foreach (string term in wanted.Order(StringComparer.Ordinal).Select(x => "key:=" + Quote(x)))
		{
			if (terms.Count > 0 && (terms.Count == MaxKeysPerSearch || prefix.Length + length + term.Length + 2 > MaxSearchLength))
			{
				queries.Add($"{prefix}({string.Join(" OR ", terms)})");
				terms.Clear();
				length = 0;
			}
			terms.Add(term);
			length += term.Length + " OR ".Length;
		}
		if (terms.Count > 0)
			queries.Add($"{prefix}({string.Join(" OR ", terms)})");

		Dictionary<string, WeblateUnit> units = [with(StringComparer.Ordinal)];
		foreach (string query in queries)
		{
			foreach (WeblateUnit unit in await client.SearchUnitsAsync(query, cancellationToken))
			{
				// the search may ignore case, so anything but the exact language and key is dropped
				if (unit.TranslationUrl != translation.Url || !wanted.Contains(unit.Context)) continue;

				if (!units.TryAdd(unit.Context, unit))
					throw new WeblateException($"The key of a string is not unique: {unit.WebUrl}");
			}
		}
		return units;
	}

	/// <summary>The Markdown summary of the run.</summary>
	/// <param name="post">Whether this run was allowed to write.</param>
	/// <param name="attempted">How many of <see cref="ToPost"/>, from the start, were posted or rejected.</param>
	/// <param name="rejected">Unit ID to the reason Weblate did not take the comment.</param>
	/// <param name="failure">Why posting stopped early, or null.</param>
	public string BuildSummary(
		bool post,
		int attempted,
		IReadOnlyDictionary<long, string> rejected,
		string? failure)
	{
		StringBuilder sb = new();

		static string LinkedKey(string language, string key, string webUrl)
			=> $"{WeblateMarkdown.Code(language)} {WeblateMarkdown.Code(key)} ([open]({WeblateMarkdown.Link(webUrl)}))";

		void AppendFindings(string title, IReadOnlyList<CheckFinding> findings)
			=> AppendSection(title, findings
				.Select(x => $"{LinkedKey(x.Language, x.Key, x.WebUrl)}: "
					+ string.Join("; ", x.Messages.Select(message => WeblateMarkdown.Code(message))))
				.ToList());

		void AppendSection(string title, IReadOnlyList<string> lines)
		{
			sb.Append($"### {title} ({lines.Count})\n\n");
			if (lines.Count == 0)
				sb.Append("None.\n");

			foreach (string line in lines)
			{
				sb.Append($"- {line}\n");
			}
			sb.Append('\n');
		}

		sb.Append("## Weblate check\n\n");
		if (post)
		{
			AppendFindings("Posted", this.ToPost.Take(attempted).Where(x => !rejected.ContainsKey(x.UnitId)).ToList());
			AppendSection("Failed", this.ToPost
				.Where(x => rejected.ContainsKey(x.UnitId))
				.Select(x => $"{LinkedKey(x.Language, x.Key, x.WebUrl)}: "
					+ WeblateMarkdown.Code(rejected[x.UnitId]))
				.ToList());
			if (failure is not null)
			{
				sb.Append($"Posting failed and stopped: {WeblateMarkdown.Code(failure)}\n\n");
				AppendFindings("Not posted", this.ToPost.Skip(attempted).ToList());
			}
		}
		else
		{
			sb.Append("Dry run: nothing was posted.\n\n");
			AppendFindings("Would post", this.ToPost);
		}
		AppendFindings("Already reported", this.AlreadyReported);
		AppendFindings("Over the limit", this.OverLimit);
		AppendFindings("Changed in Weblate since the push", this.ChangedSincePush);
		AppendSection("Not in Weblate yet", this.NotInWeblate
			.Select(x => $"{WeblateMarkdown.Code(x.Language)} {WeblateMarkdown.Code(x.Key)}: "
				+ string.Join("; ", x.Messages.Select(message => WeblateMarkdown.Code(message))))
			.ToList());
		AppendSection("Fixed but still open (resolve these comments)", this.FixedButOpen
			.Select(x => LinkedKey(x.Language, x.Key, x.WebUrl))
			.ToList());
		AppendSection("For the maintainer only", this.OwnerOnly
			.Select(x => $"{x.Severity} {WeblateMarkdown.Code(x.Language)} {WeblateMarkdown.Code(x.Key)}: {WeblateMarkdown.Code(x.Message)}")
			.ToList());
		return sb.ToString();
	}
}
